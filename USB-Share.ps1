# USB Share - iPhone USB reverse tethering on Windows.
#
#   USB-Share.ps1              plug-and-go (auto) - default
#   USB-Share.ps1 menu         interactive menu
#   USB-Share.ps1 on|off       switch the share
#   USB-Share.ps1 ics          re-apply ICS only to the current iPhone adapter (no mode switch)
#   USB-Share.ps1 status       device / mode / adapter / share / lease
#   USB-Share.ps1 probe        read-only machine state as one "@@JSON@@ {...}" line (for the GUI)
#   USB-Share.ps1 watch        live link counters until Ctrl+C
#   USB-Share.ps1 auto         plug-and-go: wait for phone, share, watchdog, re-arm on unplug
#   USB-Share.ps1 fix          diagnose + repair the libusb0 filter ("libusb0 sees 0 device(s)")
#   USB-Share.ps1 selftest     simulated wait/polling/timing checks; touches no device, ICS or registry
#   add -Verbose for raw tool output
#
# Switches:
#   -GuiEvents   also emit every Log line as: @@EVENT@@ {"type":"log","level":"INFO","message":"...","time":"<ISO>"}
#                No "press any key", no self-elevation (the GUI must already be elevated, otherwise
#                the event stream would be lost in the new process), exit 0 on success / 1 on failure.
#   -Full        probe only: also load libusb0.dll through the native helper (and test pyusb for the
#                pure-CLI path). Without it nativeLoads/pyusb are null and probe stays fast.
#   -NoWait      on only: fail fast when no phone is on USB instead of waiting forever.
#
# Speed notes (1.3.0): every wait in the connect/stop path polls its real condition against a
# deadline - there are no fixed sleeps left there, because a fixed sleep is either too short
# (flaky) or pure waste, and it was usually the second. The mode-switch order itself is
# untouched, and so are the watchdog's sample intervals. With -GuiEvents, on/ics also emit a
# final @@JSON@@ probe from this same process, which saves the GUI a whole new powershell.exe
# (measured ~2.3s, mostly first-call module loads) just to confirm what this process already
# knows. Stage events (@@EVENT@@ {"type":"stage",...}) name what is running while it runs,
# and the log carries one "timing:" line per stage plus the total, so the next slow session
# says exactly where its seconds went instead of leaving us to guess.
#
# Sequence for ON (each step is printed):
#   1. usbccgp index 2, restart device  -> phone back in initial USB mode (GET_MODE 3:3:3:0)
#   2. usbccgp index 4, SET_MODE 3      -> phone re-enumerates with a CDC-NCM function, UsbNcm binds
#   3. ICS uplink -> that adapter       -> DHCP/NAT on 192.168.137.0/24, phone leases an address
# When the adapter is already up, ON skips steps 1-2 and only re-applies ICS if ICS is missing or
# pointing at a stale adapter. OFF removes the share and restores index 2 so a replug never fails
# to start. One-time prerequisites are listed in README.md.
#
# The watchdog (auto) polls the same state probe prints. A drop only counts after several
# consecutive bad samples, the repair matches the cause (full sequence / ICS only / wait for the
# uplink), and the backoff is capped: while the phone stays plugged in, auto never gives up.
# That replaces the old watch loop, which returned on a single failed sample and then cleared
# ICS and waited for a physical unplug - one transient iOS reset meant "disconnected by itself"
# until the cable was pulled.

[CmdletBinding()]
param(
    [Parameter(Position = 0)][ValidateSet('on', 'off', 'ics', 'status', 'probe', 'watch', 'auto', 'menu', 'fix', 'selftest')][string]$Command = 'auto',
    [switch]$GuiEvents,
    [switch]$Full,
    [switch]$NoWait
)
$ErrorActionPreference = 'Stop'
$script:ShowDebug = ($VerbosePreference -eq 'Continue')
$VerbosePreference = 'SilentlyContinue'   # keep module auto-load chatter out of -Verbose output
$script:GuiEvents = [bool]$GuiEvents
$script:ExitCode = 0
try { $Host.UI.RawUI.WindowTitle = 'USB Share' } catch { }   # no console at all when the GUI redirects everything
if ($script:GuiEvents -or $Command -eq 'probe') {
    try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
}

$ModeTool  = Join-Path $PSScriptRoot 'iphone_mode.py'
# The mode tool, in order of preference. USBShare.exe carries the same helper built in
# (--iphone-mode), so the GUI path needs no Python at all; the GUI passes its own path in
# USBSHARE_EXE so a dist build never quietly uses yesterday's copy in the project folder.
# iphone_mode.py stays as the fallback for using this repo purely from the CLI, without the
# GUI. Both print the same lines and return the same exit codes, so nothing below cares
# which one ran, and the mode-switch sequence itself is untouched.
$script:NativeExe = $null
foreach ($candidate in @($env:USBSHARE_EXE, (Join-Path $PSScriptRoot 'USBShare.exe'))) {
    if ($candidate -and (Test-Path -LiteralPath $candidate)) { $script:NativeExe = $candidate; break }
}
$SafeIndex = 2   # config 3 in initial mode: PTP + usbmux
$NcmIndex  = 4   # config 5 after switch:    PTP + usbmux + CDC-NCM (+ Apple aux NCM)
$Subnet    = '192.168.137.'

function Log([string]$level, [string]$msg) {
    if ($level -eq 'DBG' -and -not $script:ShowDebug) { return }
    $ts = Get-Date -Format 'HH:mm:ss.fff'
    $color = switch ($level) { 'OK' { 'Green' } 'WARN' { 'Yellow' } 'ERR' { 'Red' } 'STEP' { 'Cyan' } 'DBG' { 'DarkGray' } default { 'Gray' } }
    Write-Host ("[{0}] {1,-4} {2}" -f $ts, $level, $msg) -ForegroundColor $color
    if ($script:GuiEvents) {
        # Console, not Write-Output: Log is called from functions whose return value matters.
        $ev = [ordered]@{ type = 'log'; level = $level; message = $msg; time = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ss.fffK') }
        [Console]::Out.WriteLine('@@EVENT@@ ' + ($ev | ConvertTo-Json -Compress -Depth 3))
        [Console]::Out.Flush()
    }
}
# Stage timing. The GUI shows the current stage in the user's language while the engine waits
# on Windows or iOS, so "connecting" is never a frozen sentence, and the log gets the seconds
# per stage. A stack, not a single slot, because filter repair nests inside waiting for the
# filter and both numbers matter.
$script:StageStack = @()
$script:StageRecords = @()
function Send-StageEvent([string]$key, [string]$event, $elapsedMs = $null) {
    if (-not $script:GuiEvents) { return }
    $ev = [ordered]@{ type = 'stage'; stage = $key; event = $event; elapsedMs = $elapsedMs; time = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ss.fffK') }
    [Console]::Out.WriteLine('@@EVENT@@ ' + ($ev | ConvertTo-Json -Compress -Depth 3))
    [Console]::Out.Flush()
}
function Begin-Stage([string]$key) {
    $script:StageStack += @{ Key = $key; Sw = [Diagnostics.Stopwatch]::StartNew(); Depth = $script:StageStack.Count }
    Send-StageEvent $key 'start'
}
function End-Stage {
    if (-not $script:StageStack.Count) { return }
    $top = $script:StageStack[-1]
    $script:StageStack = @($script:StageStack | Select-Object -First ($script:StageStack.Count - 1))
    $top.Sw.Stop()
    $script:StageRecords += @{ Key = $top.Key; Seconds = $top.Sw.Elapsed.TotalSeconds; Depth = $top.Depth }
    Send-StageEvent $top.Key 'done' ([int]$top.Sw.Elapsed.TotalMilliseconds)
    Log INFO ("timing: {0} {1:0.00}s" -f $top.Key, $top.Sw.Elapsed.TotalSeconds)
}
function Write-TimingSummary([string]$what, $total) {
    while ($script:StageStack.Count) { End-Stage }   # a Fail mid-stage still leaves a full account
    $parts = @($script:StageRecords | Where-Object { $_.Depth -eq 0 } | ForEach-Object { "{0} {1:0.00}s" -f $_.Key, $_.Seconds })
    Log INFO ("timing: {0} total {1:0.00}s{2}" -f $what, $total.Elapsed.TotalSeconds, $(if ($parts.Count) { ' (' + ($parts -join ' + ') + ')' } else { '' }))
}
function Fail([string]$msg) { throw $msg }
function Wait-KeyPress {
    if ($script:GuiEvents) { return }
    if (-not [Console]::IsInputRedirected) {
        Write-Host 'Press any key to close...'
        try { $null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown') } catch { }
    }
}
function Test-Pyusb {
    # Local Continue matters: in 5.1 a redirected native stderr plus ErrorActionPreference=Stop
    # turns "pyusb is missing" into a terminating NativeCommandError instead of an exit code.
    $ErrorActionPreference = 'Continue'
    $null = & python -c 'import usb.core' 2>$null
    return ($LASTEXITCODE -eq 0)
}

# Fail fast on missing prerequisites - before touching the phone. Probe never hard-fails (it reports
# the setup state instead), and ics/off/watch do not need the mode tool, so a missing one must
# not block the recovery command.
if ($Command -in 'on', 'auto', 'menu', 'fix', 'status') {
    $missing = @()
    if (-not (Test-Path (Join-Path $PSScriptRoot 'libusb0.dll'))) { $missing += "libusb0.dll (must sit next to this script in $PSScriptRoot)" }
    if (-not $script:NativeExe) {
        # Pure-CLI path only. With USBShare.exe present, Python is not a prerequisite.
        if (-not (Test-Path $ModeTool)) { $missing += "iphone_mode.py (or put USBShare.exe next to this script)" }
        if (-not (Get-Command python -ErrorAction SilentlyContinue)) { $missing += 'python (Python 3 on PATH, or use USBShare.exe)' }
        elseif (-not (Test-Pyusb)) { $missing += 'pyusb (pip install pyusb, or use USBShare.exe)' }
    }
    if (-not (Get-Service libusb0 -ErrorAction SilentlyContinue)) { $missing += 'libusb-win32 filter driver (see README, one-time setup)' }
    if ($missing) {
        if ($script:GuiEvents) { $missing | ForEach-Object { Log ERR "missing prerequisite: $_" } }
        else {
            Write-Host ''
            Write-Host '  USB Share cannot run - missing:' -ForegroundColor Red
            $missing | ForEach-Object { Write-Host "    - $_" -ForegroundColor Red }
            Write-Host ''
        }
        Wait-KeyPress
        exit 1
    }
}
if ($Command -notin 'probe', 'selftest' -and -not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($script:GuiEvents) {
        # Self-elevating here would spawn a new process whose stdout the GUI never sees.
        Log ERR 'USB Share must run elevated with -GuiEvents (the GUI has to elevate itself; self-elevation would lose the event stream)'
        exit 1
    }
    $argLine = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" $Command"
    if ($script:ShowDebug) { $argLine += ' -Verbose' }
    if ($NoWait) { $argLine += ' -NoWait' }
    if ($Full) { $argLine += ' -Full' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argLine
    exit 0
}

# ---------------------------------------------------------------------------------------------
# Only one copy may drive the phone at a time (two copies fight over the filter handle and the config index).
# Probe is read-only and takes no mutex at all, so the GUI can poll it while auto is running.
if ($Command -notin 'probe', 'selftest') {
    $created = $false
    $script:Mutex = New-Object System.Threading.Mutex($true, 'Global\USBShare-iPhone', [ref]$created)
    if (-not $created -and $Command -ne 'status') {
        if ($script:GuiEvents) { Log ERR 'another USB Share instance is already running (mutex Global\USBShare-iPhone); stop it first' }
        else {
            Write-Host ''
            Write-Host '  Another USB Share window is already running. Close it first (or use that one).' -ForegroundColor Yellow
            Write-Host ''
        }
        Wait-KeyPress
        exit 1
    }
}

# Get-PnpDevice -InstanceId does not accept wildcards, and an unfiltered -PresentOnly scan walks every
# present device, which is too slow to poll. The composite phone lives in class USB (usbccgp) or
# USBDevice (Apple INF), so look there first. Correctness still wins: until that fast path has found
# the phone once in this process, a miss falls back to the full scan. Probe is therefore slowest when
# no phone is plugged in - poll it every few seconds, not every few hundred milliseconds.
$script:PhoneClassProven = $false
function Get-Phone {
    $pat = '^USB\\VID_05AC&PID_12A[0-9A-F]\\[^&]+$'
    $p = Get-PnpDevice -PresentOnly -Class 'USB', 'USBDevice' -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -match $pat } | Select-Object -First 1
    if ($p) { $script:PhoneClassProven = $true; return $p }
    if ($script:PhoneClassProven) { return $null }
    return (Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match $pat } | Select-Object -First 1)
}
# Patched: ignore ghost adapters (Status 'Not Present') left by earlier runs, and prefer the one that is Up.
function Select-PhoneAdapter($adapters) { $adapters | Where-Object { $_.PnPDeviceID -like 'USB\VID_05AC&PID_12A*' -and $_.Status -ne 'Not Present' } | Sort-Object { $_.Status -eq 'Up' } -Descending | Select-Object -First 1 }
function Get-PhoneAdapter { Select-PhoneAdapter (Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue) }
function Invoke-Pnputil([string[]]$argv) {
    # The exit code is logged, never trusted on its own: every caller verifies the device state after.
    $ErrorActionPreference = 'Continue'
    $out = & pnputil @argv 2>&1
    $rc = $LASTEXITCODE
    $lines = @($out | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
    foreach ($l in $lines) { Log DBG "pnputil: $l" }
    if ($rc -ne 0 -and $rc -ne 3010) {
        # The output itself goes in the warning, not only to DBG: DBG is suppressed
        # unless debug is on, so a bare "exited 50" left nothing to diagnose from
        # (50 = ERROR_NOT_SUPPORTED, typically a restart Windows refuses because
        # the device is already mid-operation or pending a previous one).
        Log WARN "pnputil $($argv -join ' ') exited $rc`: $($lines -join ' | ') (continuing; the state check that follows is what counts)"
    }
    return $rc
}
function Test-DeviceRebootRequired([string]$phoneId) {
    # DEVPKEY_Device_IsRebootRequired. 2026-12-21, real iPhone: after a clean driver
    # uninstall and a fresh install the filter was registered and its service was running,
    # yet libusb0 saw 0 devices, because Windows was still holding the composite device
    # "pending system reboot" from the uninstall and refused restart/disable/enable
    # (pnputil 50, "Device is pending system reboot to complete a previous operation").
    # No amount of waiting or repairing from code activates a driver stack in that state,
    # so this is read BEFORE the long waits, not diagnosed after them. A missing property
    # or a vanished device reads as $false: those have their own checks downstream.
    try {
        $p = Get-PnpDeviceProperty -InstanceId $phoneId -KeyName 'DEVPKEY_Device_IsRebootRequired' -ErrorAction Stop
        return [bool]$p.Data
    } catch { Log DBG "reboot-required check skipped: $($_.Exception.Message)"; return $false }
}
function Assert-NoRebootRequired([string]$phoneId) {
    # The token at the end is stable on purpose: the GUI recognises it and shows the
    # explanation in the user's language instead of this English line, and it stops the
    # watchdog rather than retrying an operation that cannot succeed.
    if (Test-DeviceRebootRequired $phoneId) {
        Fail 'Windows is holding the iPhone pending a system reboot, so the new driver stack will not activate and waiting will not help. Restart Windows once, plug the iPhone back in unlocked, then try again. [USBSHARE_REBOOT_REQUIRED]'
    }
}
# Windows' photo-import (WPD/PTP) driver opens a session on the phone, which makes iOS show
# "Trust This Computer?" and re-enumerate USB after the answer - that resets the mode mid-sequence.
# Nothing here needs PTP, so keep that interface disabled. (Re-enable in Device Manager for photo import.)
function Disable-PhotoInterface {
    Get-PnpDevice -PresentOnly -Class 'WPD' -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_05AC&PID_12A*MI_00\*' -and $_.Status -eq 'OK' } | ForEach-Object {
        $null = Invoke-Pnputil @('/disable-device', $_.InstanceId)
        Log INFO 'photo-import (PTP) interface disabled to prevent the Trust prompt'
    }
}
function Get-PhoneNcmFunctions($phoneId) {
    Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like "$($phoneId.Split('\')[0])\$($phoneId.Split('\')[1])&*CDC_0D*" -or ($_.InstanceId -like 'USB\VID_05AC&PID_12A*&MI_*' -and $_.Class -eq 'Net') }
}
function Get-ConfigIndex($phoneId) { Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Enum\$phoneId\Device Parameters" -ErrorAction SilentlyContinue | Select-Object OriginalConfigurationValue, AltConfigurationValue }
function Set-ConfigIndex($phoneId, $orig, $alt) {
    $hk = "HKLM:\SYSTEM\CurrentControlSet\Enum\$phoneId\Device Parameters"
    Set-ItemProperty $hk OriginalConfigurationValue $orig -Type DWord
    Set-ItemProperty $hk AltConfigurationValue $alt -Type DWord
    Log DBG "usbccgp OriginalConfigurationValue=$orig AltConfigurationValue=$alt"
}
# Restore the safe index for one phone, or - when the phone is already gone - for every iPhone the
# registry knows. An index left at 4 makes the next plug-in fail to start until step 1 repairs it.
function Restore-SafeIndex([string]$phoneId = $null) {
    $ids = @()
    if ($phoneId) { $ids = @($phoneId) }
    else {
        Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Enum\USB' -ErrorAction SilentlyContinue |
            Where-Object { $_.PSChildName -match '^VID_05AC&PID_12A[0-9A-F]$' } | ForEach-Object {
                $vid = $_.PSChildName
                Get-ChildItem $_.PSPath -ErrorAction SilentlyContinue | ForEach-Object { $ids += "USB\$vid\$($_.PSChildName)" }
            }
    }
    $unsafe = @()
    foreach ($id in $ids) {
        if (-not (Test-Path "HKLM:\SYSTEM\CurrentControlSet\Enum\$id\Device Parameters")) { continue }
        # Already safe means no write at all, and a write is only believed after a read-back:
        # "off" must not claim the USB state is safe on the strength of Set-ItemProperty not
        # throwing. The return value lists whatever is still not safe.
        if (Test-SafeIndex (Get-ConfigIndex $id)) { Log DBG "config index already safe for $id"; continue }
        try { Set-ConfigIndex $id $SafeIndex 0 }
        catch { Log WARN "could not restore the safe config index for ${id}: $($_.Exception.Message)"; $unsafe += $id; continue }
        if (-not (Test-SafeIndex (Get-ConfigIndex $id))) { $unsafe += $id }
    }
    return $unsafe
}
function Test-SafeIndex($idx) { [bool]($idx -and $idx.OriginalConfigurationValue -eq $SafeIndex -and $idx.AltConfigurationValue -eq 0) }
function Invoke-NativeModeTool([string[]]$argv) {
    # USBShare.exe is a WinExe, and PowerShell does not reliably wait for one or fill
    # $LASTEXITCODE when it is called with &. Redirecting to files and waiting on the
    # process object is the only way the output and the exit code both arrive, which
    # matters here because the sequence below branches on that code.
    $tag = [guid]::NewGuid().ToString('N')
    $outFile = Join-Path $env:TEMP "usbshare-mode-$tag.out"
    $errFile = Join-Path $env:TEMP "usbshare-mode-$tag.err"
    try {
        $dll = Join-Path $PSScriptRoot 'libusb0.dll'
        $args = @('--iphone-mode') + $argv + @("--dll=`"$dll`"")
        # Not -Wait. PowerShell 5.1 polls a -Wait process once a second, so a helper that
        # answered in 90ms still cost a full second here, and a two-second wait cost three.
        # Measured on this PC, every helper call in the sequence was paying that rounding.
        # WaitForExit on the process object returns when the process actually exits.
        $p = Start-Process -FilePath $script:NativeExe -ArgumentList $args -PassThru -NoNewWindow `
            -RedirectStandardOutput $outFile -RedirectStandardError $errFile
        # Cache the handle BEFORE waiting. Without this, .NET has nothing to query
        # once a fast helper has already exited, and $p.ExitCode comes back $null -
        # and $null -ne 0 is $true, so every successful GET_MODE was read as a
        # failure (proven 2026-12-21 on the first real iPhone: the log showed
        # "GET_MODE 3:3:3:0" followed by "filter not reachable"). Touching .Handle
        # here keeps the process handle open until ExitCode has been read.
        $null = $p.Handle
        $p.WaitForExit()
        $out = @()
        foreach ($f in $outFile, $errFile) { if (Test-Path $f) { $out += @(Get-Content $f | Where-Object { "$_".Trim() }) } }
        $rc = $p.ExitCode
        if ($null -eq $rc) { $rc = 2; $out += 'mode tool exit code could not be read (process handle lost); treating as unreachable' }
        return @{ rc = $rc; out = $out }
    } finally {
        Remove-Item $outFile, $errFile -Force -ErrorAction SilentlyContinue
    }
}
function Invoke-ModeTool([string[]]$argv) {
    $ErrorActionPreference = 'Continue'   # a traceback on stderr must stay an exit code, see Test-Pyusb
    if ($script:NativeExe) {
        $r = Invoke-NativeModeTool $argv; $out = $r.out; $rc = $r.rc
    } else {
        $out = & python $ModeTool @argv 2>&1
        $rc = $LASTEXITCODE
    }
    foreach ($l in $out) { Log DBG "iphone_mode: $l" }
    $mode = ($out | Select-String 'GET_MODE (\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -First 1)
    return @{ rc = $rc; mode = $mode; out = $out }
}
# The libusb filter is enumerable only a little after the composite device reports OK; poll for it.
function Wait-ModeTool([int]$seconds) {
    if ($script:NativeExe) {
        # One helper process that re-enumerates libusb itself every 200ms (usb_find_devices
        # is built for rescanning; it diffs the old and new device lists). The old loop paid
        # a full .NET process start plus a fixed 1s sleep per sample, so a filter that came
        # back after 300ms was still only noticed seconds later.
        # In five-second chunks, each a fresh helper. In-process rescanning is what
        # libusb's own source does, but it has not met a real iPhone yet, and a helper now
        # costs about 90ms to start - cheap insurance against a stale device list turning
        # a one-second wait into a fifteen-second timeout and a needless filter repair.
        $deadline = (Get-Date).AddSeconds($seconds)
        do {
            $left = [math]::Max(0.2, ($deadline - (Get-Date)).TotalSeconds)
            $m = Invoke-ModeTool @('get', "--wait=$([math]::Round([math]::Min(5, $left), 2))")
        } while ($m.rc -ne 0 -and (Get-Date) -lt $deadline)
    } else {
        $script:LastModeTool = $null
        $m = Wait-ForValue { $r = Invoke-ModeTool @('get'); $script:LastModeTool = $r; if ($r.rc -eq 0) { $r } } $seconds 'filter reachable' 250
        if (-not $m) { $m = $script:LastModeTool }
    }
    if ($m.rc -ne 0) { foreach ($l in $m.out) { Log WARN "iphone_mode: $l" } }
    return $m
}
# An interrupted disable/enable cycle can leave the composite device disabled; Windows persists that.
function Enable-IfDisabled($dev) {
    if ($dev -and $dev.Problem -eq 'CM_PROB_DISABLED') {
        Log WARN 'phone composite device was left disabled; enabling'
        $null = Invoke-Pnputil @('/enable-device', $dev.InstanceId)
        Wait-Until { (Get-PnpDevice -InstanceId $dev.InstanceId -ErrorAction SilentlyContinue).Status -eq 'OK' } 20 'composite device OK' | Out-Null
        return $true
    }
    return $false
}
# "libusb0 sees 0 device(s)" = the libusb0.sys driver is not loaded, or the filter is not attached to the iPhone.
# Check each link of that chain, repair what is broken, and say exactly what is wrong.
function Repair-Filter($phoneId) {
    $arch   = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'amd64' }
    $sysDst = "$env:SystemRoot\System32\drivers\libusb0.sys"
    $sysSrc = Join-Path $PSScriptRoot "libusb-win32\bin\$arch\libusb0.sys"
    $ok = $true

    # 1. driver file
    if (-not (Test-Path $sysDst)) {
        if (Test-Path $sysSrc) { Copy-Item $sysSrc $sysDst -Force; Log WARN 'libusb0.sys was missing from System32\drivers; copied' }
        else { Log ERR "libusb0.sys missing and $sysSrc not found - run Setup.ps1"; return $false }
    }
    # 2. service running
    $svc = Get-Service libusb0 -ErrorAction SilentlyContinue
    if ($svc.Status -ne 'Running') {
        try { Start-Service libusb0 -ErrorAction Stop; Log OK 'libusb0 service started' }
        catch {
            $ok = $false
            Log ERR "libusb0 service cannot start: $($_.Exception.Message)"
            $hv = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity' -ErrorAction SilentlyContinue).Enabled
            if ($hv -eq 1) { Log ERR 'Memory Integrity (HVCI) is ON and probably blocks libusb0.sys: Windows Security > Device security > Core isolation > Memory integrity = Off, reboot, run again' }
            try {
                Get-WinEvent -LogName 'Microsoft-Windows-CodeIntegrity/Operational' -MaxEvents 40 -ErrorAction Stop |
                    Where-Object { $_.Message -match 'libusb0' } | Select-Object -First 2 | ForEach-Object { Log WARN "CodeIntegrity: $(($_.Message -split "`n")[0])" }
            } catch { Log DBG "CodeIntegrity log not readable: $($_.Exception.Message)" }
        }
    }
    else { Log DBG 'libusb0 service running' }
    # 3. filter attached to the iPhone device node
    $enumKey = "HKLM:\SYSTEM\CurrentControlSet\Enum\$phoneId"
    $uf = @((Get-ItemProperty $enumKey -ErrorAction SilentlyContinue).UpperFilters)
    if ($uf -notcontains 'libusb0') {
        Log WARN "libusb0 is not in UpperFilters of the iPhone device (found: $($uf -join ',')); re-attaching"
        Set-ItemProperty $enumKey UpperFilters ([string[]](@($uf | Where-Object { $_ }) + 'libusb0')) -Type MultiString
    }
    # 4. Apple's lower filter forces configuration 1 and may have come back with a driver update
    $lf = @((Get-ItemProperty $enumKey -ErrorAction SilentlyContinue).LowerFilters)
    if ($lf -contains 'AppleLowerFilter') {
        $rest = @($lf | Where-Object { $_ -and $_ -ne 'AppleLowerFilter' })
        if ($rest.Count) { Set-ItemProperty $enumKey LowerFilters ([string[]]$rest) -Type MultiString } else { Remove-ItemProperty $enumKey LowerFilters }
        Log WARN 'AppleLowerFilter had come back; detached again'
    }
    # 5. usbccgp CDC enumeration: without it the phone's NCM function is split into two nodes and never starts
    $drv = (Get-ItemProperty $enumKey -ErrorAction SilentlyContinue).Driver
    if ($drv) {
        $swKey = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$drv"
        $ec = (Get-ItemProperty $swKey -ErrorAction SilentlyContinue).EnumeratorClass
        if (-not $ec -or (($ec -join ',') -ne '2,0,0')) {
            Set-ItemProperty $swKey EnumeratorClass ([byte[]](0x02, 0x00, 0x00)) -Type Binary
            Log WARN 'usbccgp EnumeratorClass was not set; set to 02 00 00 (Setup.ps1 had not applied it)'
        }
    }
    # restart the node so the filter is (re)loaded
    $null = Invoke-Pnputil @('/restart-device', $phoneId)
    Wait-Until { (Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue).Status -eq 'OK' } 25 'composite device OK' | Out-Null
    # No fixed settle sleep: every caller goes straight into Wait-ModeTool, which polls the
    # filter itself and returns the moment it answers.
    return $ok
}
function Wait-Phone {
    $p = Get-Phone
    if ($p) { $null = Enable-IfDisabled $p; $q = Get-Phone; if ($q) { return $q }; return $p }
    Log INFO 'waiting for an iPhone on USB (data cable; tap Trust if asked)...'
    while (-not $p) { Start-Sleep 1; $p = Get-Phone }
    Log OK "phone detected: $($p.FriendlyName)"
    # let enumeration settle: wait until the device is OK or has a definite error (not mid-start)
    Wait-Until { $d = Get-Phone; $d -and $d.Status -in 'OK', 'Error' } 15 'device settled' | Out-Null
    # The settled check above is the condition the old fixed 2s sleep was guessing at.
    $null = Enable-IfDisabled (Get-Phone)
    $q = Get-Phone
    if ($q) { return $q }
    return $p
}
function Get-Ics {
    $ics = New-Object -ComObject HNetCfg.HNetShare
    $map = @{}
    foreach ($c in @($ics.EnumEveryConnection)) {
        try { $map[$ics.NetConnectionProps($c).Name] = $ics.INetSharingConfigurationForINetConnection($c) }
        catch { Log DBG "ICS connection skipped: $($_.Exception.Message)" }
    }
    return $map
}
# Which connection ICS thinks is public (type 0) and which is private (type 1). The names can be
# stale - pointing at an adapter that no longer exists is exactly the failure this has to surface.
# A ghost connection can throw on these properties; that is logged at DBG so probe stays one line.
function Get-IcsSummary($map, $preferPrivate = $null) {
    $pubs = @(); $privs = @()
    foreach ($k in @($map.Keys)) {
        try {
            if ($map[$k].SharingEnabled) {
                $t = $map[$k].SharingConnectionType
                if ($t -eq 0) { $pubs += $k } elseif ($t -eq 1) { $privs += $k }
            }
        } catch { Log DBG "ICS state of $k not readable: $($_.Exception.Message)" }
    }
    $priv = $null; $pub = $null
    if ($privs.Count) { $priv = $(if ($preferPrivate -and $privs -contains $preferPrivate) { $preferPrivate } else { @($privs | Sort-Object)[0] }) }
    if ($pubs.Count) { $pub = @($pubs | Sort-Object)[0] }
    return @{ Public = $pub; Private = $priv; PublicAll = $pubs; PrivateAll = $privs }
}
function Clear-IcsSharing($map) {
    $cleared = @()
    foreach ($k in @($map.Keys)) {
        try {
            if ($map[$k].SharingEnabled) { $null = $map[$k].DisableSharing(); $cleared += $k }
        } catch { Log WARN "could not clear ICS on ${k}: $($_.Exception.Message)" }
    }
    return $cleared
}
function Get-WifiName($adapters = $null) {
    # The uplink: connection with the default route, other than the iPhone or a virtual adapter.
    # Effective cost is RouteMetric + InterfaceMetric; sorting on RouteMetric alone can pick the
    # wrong adapter when LAN and Wi-Fi are both up.
    # Routes come from MSFT_NetRoute directly: Get-NetRoute is a generated wrapper over that
    # same CIM class, but its first call in a fresh powershell.exe loads the whole NetTCPIP
    # module (measured ~630ms here, against ~150ms for the CIM query with identical values).
    # Every probe is a fresh process, so that module load was paid every few seconds.
    # Adapters can be handed in by a caller that already listed them; Get-NetAdapter stays,
    # because the CIM adapter class hides hidden adapters and the iPhone needs -IncludeHidden.
    if (-not $adapters) { $adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue) }
    $byIndex = @{}
    foreach ($a in $adapters) { $byIndex[[int]$a.ifIndex] = $a }
    $a = Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetRoute -Filter "DestinationPrefix='0.0.0.0/0'" -ErrorAction SilentlyContinue |
        Sort-Object { $_.RouteMetric + $_.InterfaceMetric } |
        ForEach-Object { $byIndex[[int]$_.InterfaceIndex] } |
        Where-Object { $_ -and $_.Status -eq 'Up' -and $_.PnPDeviceID -notlike 'USB\VID_05AC*' -and $_.InterfaceDescription -notmatch 'Virtual' } |
        Select-Object -First 1
    if ($a) { return $a.Name }
    return $null
}
function Get-Lease($alias) {
    # Neighbor cache, not the DHCP server's lease table, so it can lag both ways. Stale is kept on
    # purpose: an idle iPhone sits in Stale most of the time, and treating that as "no lease" would
    # make the watchdog bounce a working link. Incomplete/Unreachable really do mean no phone.
    # MSFT_NetNeighbor for the same reason as the routes: same class Get-NetNeighbor wraps,
    # without the NetTCPIP module load in every probe and every DHCP poll. State arrives as a
    # byte here, so it is mapped back to the cmdlet's names before anything judges it.
    $aliasEscaped = $alias.Replace("'", "''")
    Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetNeighbor -Filter "AddressFamily=2 AND InterfaceAlias='$aliasEscaped'" -ErrorAction SilentlyContinue |
        ForEach-Object { [pscustomobject]@{ IPAddress = [string]$_.IPAddress; LinkLayerAddress = $_.LinkLayerAddress; State = (Convert-NeighborState $_.State) } } |
        Where-Object { $_.IPAddress -like "$Subnet*" -and $_.IPAddress -ne "${Subnet}255" -and $_.IPAddress -ne "${Subnet}1" -and $_.LinkLayerAddress -and $_.LinkLayerAddress -ne '00-00-00-00-00-00' -and $_.State -notin 'Incomplete', 'Unreachable' } |
        Sort-Object { $_.State -eq 'Reachable' } -Descending |
        Select-Object -First 1
}
# Verified against the cmdlet's own enum on this PC: 0 Unreachable, 1 Incomplete, 2 Probe,
# 3 Delay, 4 Stale, 5 Reachable, 6 Permanent.
function Convert-NeighborState($state) {
    $names = @('Unreachable', 'Incomplete', 'Probe', 'Delay', 'Stale', 'Reachable', 'Permanent')
    $n = [int]$state
    if ($n -ge 0 -and $n -lt $names.Count) { return $names[$n] }
    return [string]$state
}
# The one waiting primitive. It checks first, then polls tightly against a real deadline.
# The loop it replaces counted iterations and slept a full second between them, which was
# wrong in both directions: a condition that turned true just after a check waited almost a
# second to be noticed, and a slow check (a PnP scan, say) stretched a "30s" timeout well
# past thirty seconds because the check's own time never counted. Returning the probed value
# also lets callers use the adapter they just found instead of querying for it again.
function Wait-ForValue([scriptblock]$probe, [double]$seconds, [string]$what, [int]$PollMs = 200) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $v = & $probe
        if ($v) { Log DBG ("{0} after {1:0.00}s" -f $what, $sw.Elapsed.TotalSeconds); return $v }
        $left = $seconds - $sw.Elapsed.TotalSeconds
        if ($left -le 0) { break }
        Start-Sleep -Milliseconds ([int][math]::Min($PollMs, [math]::Max(1, [math]::Ceiling($left * 1000))))
    }
    Log WARN ("timeout after {0:0.##}s waiting for {1}" -f $seconds, $what)
    return $null
}
function Wait-Until([scriptblock]$cond, [double]$seconds, [string]$what, [int]$PollMs = 200) {
    return [bool](Wait-ForValue $cond $seconds $what $PollMs)
}
# Wait for the DHCP lease while re-finding the adapter every second. Trusting the pre-bounce name is
# how the old code timed out on a lease that existed, then printed ON anyway.
function Wait-Lease([double]$seconds) {
    $found = Wait-ForValue {
        $a = Get-PhoneAdapter
        if ($a -and $a.Status -eq 'Up') {
            $l = Get-Lease $a.Name
            if ($l) { @{ Adapter = $a; Lease = $l } }
        }
    } $seconds 'DHCP lease' 300
    if ($found) { return $found }
    return @{ Adapter = (Get-PhoneAdapter); Lease = $null }
}
function Stop-MobileHotspotIfOn {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType = WindowsRuntime] | Out-Null
    [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager, Windows.Networking.NetworkOperators, ContentType = WindowsRuntime] | Out-Null
    $profile = [Windows.Networking.Connectivity.NetworkInformation]::GetInternetConnectionProfile()
    if (-not $profile) { Fail 'this PC has no internet connection to share (no internet profile).' }
    try {
        $mgr = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]::CreateFromConnectionProfile($profile)
        if ($mgr.TetheringOperationalState -eq 'On') {
            $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
            $t = $asTask.MakeGenericMethod([Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult]).Invoke($null, @($mgr.StopTetheringAsync())); $t.Wait(-1) | Out-Null
            $script:HotspotWasOn = $true
            Log WARN 'Mobile Hotspot was on; stopped it (it shares the same service as ICS)'
        }
    }
    catch {
        # A LAN/Ethernet profile cannot tether, so there is no hotspot to stop.
        Log DBG "tethering check skipped: $($_.Exception.Message)"
    }
    return $profile.ProfileName
}

# ---------------------------------------------------------------------------------------------
function Get-State($knownPhone = $null) {
    $phone = if ($knownPhone) { $knownPhone } else { Get-Phone }
    $adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue)
    $adapter = Select-PhoneAdapter $adapters
    $ics = Get-Ics
    $sum = Get-IcsSummary $ics $(if ($adapter) { $adapter.Name } else { $null })
    [pscustomobject]@{
        Phone      = $phone
        Adapter    = $adapter
        Ics        = $ics
        IcsPublic  = $sum.Public
        IcsPrivate = $sum.Private
        Uplink     = (Get-WifiName $adapters)
        # Strict on purpose. The old test only asked whether the private side had SharingEnabled,
        # so a Down adapter, a missing public side or ICS left on a previous adapter name all
        # reported "already ON".
        ShareOn    = [bool]($adapter -and $adapter.Status -eq 'Up' -and $sum.Private -eq $adapter.Name -and $sum.Public)
        Lease      = $(if ($adapter -and $adapter.Status -eq 'Up') { Get-Lease $adapter.Name } else { $null })
    }
}

# The probe payload, shared by the probe command and the watchdog so both judge the same facts.
# Read-only: no mode switch, no registry writes, no ICS changes, and every section is guarded so
# a broken COM or a missing driver degrades to nulls instead of an exception.
function Get-ProbeData([switch]$Full) {
    $phone = $null; $adapter = $null; $map = @{}; $uplink = $null; $lease = $null; $cfg = $null
    try { $phone = Get-Phone } catch { Log DBG "probe phone: $($_.Exception.Message)" }
    $adapters = @()
    try { $adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue); $adapter = Select-PhoneAdapter $adapters } catch { Log DBG "probe adapter: $($_.Exception.Message)" }
    try { $map = Get-Ics } catch { Log DBG "probe ICS: $($_.Exception.Message)" }
    try { $uplink = Get-WifiName $adapters } catch { Log DBG "probe uplink: $($_.Exception.Message)" }
    $sum = Get-IcsSummary $map $(if ($adapter) { $adapter.Name } else { $null })
    if ($adapter -and $adapter.Status -eq 'Up') {
        try { $lease = Get-Lease $adapter.Name } catch { Log DBG "probe lease: $($_.Exception.Message)" }
    }
    if ($phone) {
        try {
            $idx = Get-ConfigIndex $phone.InstanceId
            if ($idx -and $null -ne $idx.OriginalConfigurationValue) { $cfg = "$($idx.OriginalConfigurationValue)/$($idx.AltConfigurationValue)" }
        } catch { Log DBG "probe config index: $($_.Exception.Message)" }
    }
    $svc = Get-Service libusb0 -ErrorAction SilentlyContinue
    $python = [bool](Get-Command python -ErrorAction SilentlyContinue)
    $pyusb = $null
    $nativeTool = [bool]($script:NativeExe -and (Test-Path (Join-Path $PSScriptRoot 'libusb0.dll')))
    $nativeLoads = $null
    if ($Full) {
        $pyusb = [bool]($python -and (Test-Pyusb))
        # "devices" exits 0 as soon as libusb0.dll loads and enumerates, phone or not.
        if ($nativeTool) { try { $nativeLoads = ((Invoke-NativeModeTool @('devices')).rc -eq 0) } catch { $nativeLoads = $false } }
        else { $nativeLoads = $false }
    }

    $phoneJson = [ordered]@{ present = $false; name = $null; id = $null; status = $null; problem = $null }
    if ($phone) {
        $phoneJson = [ordered]@{
            present = $true
            name    = $phone.FriendlyName
            id      = $phone.InstanceId
            status  = [string]$phone.Status
            problem = [string]$phone.Problem
        }
    }
    $adapterJson = [ordered]@{ present = $false; name = $null; guid = $null; status = $null; mac = $null; pnpId = $null; ifIndex = $null }
    if ($adapter) {
        $guid = [string]$adapter.InterfaceGuid
        if ($guid -and $guid -notlike '{*') { $guid = "{$guid}" }
        $adapterJson = [ordered]@{
            present = $true
            name    = $adapter.Name
            guid    = $guid
            status  = [string]$adapter.Status
            mac     = $adapter.MacAddress
            pnpId   = $adapter.PnPDeviceID
            ifIndex = [int]$adapter.ifIndex
        }
    }
    $leaseJson = $null
    if ($lease) { $leaseJson = [ordered]@{ ip = [string]$lease.IPAddress; mac = $lease.LinkLayerAddress; state = [string]$lease.State } }

    return [ordered]@{
        timestamp   = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ss.fffK')
        phone       = $phoneJson
        adapter     = $adapterJson
        ics         = [ordered]@{
            privateOn   = [bool]($adapter -and $sum.Private -eq $adapter.Name)
            privateName = $sum.Private
            publicName  = $sum.Public
        }
        uplink      = $uplink
        lease       = $leaseJson
        configIndex = $cfg
        setup       = [ordered]@{
            libusbService = [bool]$svc
            libusbRunning = [bool]($svc -and $svc.Status -eq 'Running')
            nativeTool    = $nativeTool
            nativeLoads   = $nativeLoads
            python        = $python
            pyusb         = $pyusb
            files         = [bool]((Test-Path (Join-Path $PSScriptRoot 'libusb0.dll')) -and ($nativeTool -or (Test-Path (Join-Path $PSScriptRoot 'iphone_mode.py'))))
        }
    }
}

function Show-Status {
    $s = Get-State
    Write-Host ''
    Write-Host '  USB Share status' -ForegroundColor White
    Write-Host '  ----------------'
    if (-not $s.Phone) {
        Write-Host '  Phone    : not connected' -ForegroundColor Red
        if ($s.IcsPrivate -or $s.IcsPublic) { Write-Host "  Share    : STALE ICS left behind (private=$($s.IcsPrivate) public=$($s.IcsPublic)) - run: off" -ForegroundColor Yellow }
        Write-Host ''
        return $s
    }
    $idx = Get-ConfigIndex $s.Phone.InstanceId
    Write-Host "  Phone    : $($s.Phone.FriendlyName) [$($s.Phone.Status)]  usbccgp index=$($idx.OriginalConfigurationValue)/$($idx.AltConfigurationValue)"
    $m = Wait-ModeTool 3
    $modeText = switch ($m.mode) { '3:3:3:0' { 'initial (no NCM)' } '5:3:3:0' { 'switched (CDC-NCM exposed)' } default { "unknown ($($m.mode))" } }
    Write-Host "  USB mode : $(if ($m.rc -eq 0) { $modeText } else { 'unreachable through libusb filter' })"
    $ncm = Get-PhoneNcmFunctions $s.Phone.InstanceId
    foreach ($f in $ncm) { Write-Host "  NCM func : $($f.InstanceId.Split('\')[1]) [$($f.Status)$(if ($f.Problem -ne 'CM_PROB_NONE') { ' ' + $f.Problem })]" }
    if ($s.Adapter) {
        $st = Get-NetAdapterStatistics -Name $s.Adapter.Name -ErrorAction SilentlyContinue
        Write-Host "  Adapter  : $($s.Adapter.Name) [$($s.Adapter.Status)] mac=$($s.Adapter.MacAddress) rx=$($st.ReceivedBytes) tx=$($st.SentBytes)"
    } else { Write-Host '  Adapter  : none' }
    Write-Host "  Uplink   : $(if ($s.Uplink) { $s.Uplink } else { 'none (no default route)' })"
    if ($s.ShareOn) {
        Write-Host "  Share    : ON  ($($s.IcsPublic) -> $($s.Adapter.Name), this PC ${Subnet}1)" -ForegroundColor Green
        if ($s.Uplink -and $s.IcsPublic -ne $s.Uplink) { Write-Host "             but the uplink is now $($s.Uplink); run: ics" -ForegroundColor Yellow }
    }
    elseif ($s.IcsPrivate -or $s.IcsPublic) {
        Write-Host "  Share    : PARTIAL/STALE (ICS private=$($s.IcsPrivate) public=$($s.IcsPublic); adapter=$(if ($s.Adapter) { $s.Adapter.Name + ' [' + $s.Adapter.Status + ']' } else { 'none' })) - run: ics" -ForegroundColor Yellow
    }
    else { Write-Host '  Share    : OFF' -ForegroundColor Yellow }
    Write-Host "  Lease    : $(if ($s.Lease) { $s.Lease.IPAddress + ' (' + $s.Lease.LinkLayerAddress + ', ' + $s.Lease.State + ')' } else { 'none' })"
    Write-Host ''
    return $s
}

# Step 3, and also the whole "ics" command: one implementation, so the recovery path cannot drift
# away from the setup path. Everything is re-found here - adapter, uplink, lease - because the
# usual reason to be here is that one of those identities changed under a share that was working.
function Enable-ShareIcs([string]$StepPrefix = '', [string]$KnownUplink = $null, [string]$KnownUplinkLabel = $null) {
    # The full sequence already checked the hotspot and found the uplink seconds ago; asking
    # WinRT and the routing table again here only repeats work. The standalone "ics" command
    # passes nothing and finds everything itself, exactly as before.
    $label = $KnownUplinkLabel; $uplink = $null; $adapter = $null
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        Begin-Stage 'ics'
        $adapter = Get-PhoneAdapter
        if (-not $adapter) { Fail 'no iPhone USB Ethernet adapter is present, so ICS cannot be applied - run: on (full sequence)' }
        if ($adapter.Status -ne 'Up') { Fail "iPhone adapter $($adapter.Name) is $($adapter.Status), not Up, so ICS cannot be applied - run: on (full sequence)" }
        if (-not $label) { $label = Stop-MobileHotspotIfOn }
        $uplink = if ($KnownUplink) { $KnownUplink } else { Get-WifiName }
        if (-not $uplink) { Fail 'no connected uplink adapter to share (nothing has a default route)' }
        if ($attempt -eq 1) { Log STEP "${StepPrefix}share $uplink -> $($adapter.Name)" }
        else { Log STEP "${StepPrefix}share $uplink -> $($adapter.Name) (again: the adapter identity changed)" }

        # The ICS COM enumeration can lag a few seconds behind a new adapter. Polling it
        # tightly is what replaced the fixed 3s sleep that used to sit before this function:
        # the sleep guessed, this asks.
        $script:IcsPollAdapter = $adapter
        $ics = Wait-ForValue {
            $map = Get-Ics
            if ($map.ContainsKey($uplink) -and $map.ContainsKey($script:IcsPollAdapter.Name)) { return $map }
            $again = Get-PhoneAdapter
            if ($again) { $script:IcsPollAdapter = $again }
        } 10 'ICS listing the new adapter' 250
        $adapter = $script:IcsPollAdapter
        if (-not $ics) { $ics = Get-Ics }
        if (-not $ics.ContainsKey($uplink)) { Fail "ICS does not list $uplink" }
        if (-not $ics.ContainsKey($adapter.Name)) { Fail "ICS does not list $($adapter.Name) yet - wait a few seconds and retry" }
        foreach ($k in @(Clear-IcsSharing $ics)) { Log DBG "cleared old ICS on $k" }
        try {
            $null = $ics[$uplink].EnableSharing(0);       Log DBG "ICS public: $uplink"
            $null = $ics[$adapter.Name].EnableSharing(1); Log DBG "ICS private: $($adapter.Name)"
        } catch { Fail "ICS EnableSharing failed for $uplink -> $($adapter.Name): $($_.Exception.Message)" }
        $sum = Get-IcsSummary (Get-Ics) $adapter.Name
        if ($sum.Private -ne $adapter.Name -or $sum.Public -ne $uplink) {
            Log WARN "ICS read-back after EnableSharing: private=$($sum.Private) public=$($sum.Public) (expected $($adapter.Name) / $uplink)"
        }

        End-Stage
        Begin-Stage 'bounce'
        Log INFO 'bouncing link so the phone re-runs DHCP'
        try { Restart-NetAdapter -Name $adapter.Name -Confirm:$false -ErrorAction Stop }
        catch {
            if (-not (Get-PhoneAdapter)) { Fail 'phone re-enumerated during ICS setup (Trust prompt answered?) - retrying the full sequence is the safe move' }
            Log WARN "link bounce failed: $($_.Exception.Message)"
        }
        $now = Wait-ForValue { $a = Get-PhoneAdapter; if ($a -and $a.Status -eq 'Up') { $a } } 30 'NCM adapter back up after the bounce'
        if (-not $now) {
            Fail 'iPhone adapter did not come back up after the link bounce - run: on (full sequence)'
        }
        $sum = Get-IcsSummary (Get-Ics) $now.Name
        if ($sum.Private -eq $now.Name -and $sum.Public -eq $uplink) { $adapter = $now; End-Stage; break }
        # iOS reset during the bounce, or Windows renamed the adapter: ICS now points at a ghost.
        Log WARN "after the bounce ICS points at private=$($sum.Private) public=$($sum.Public), but the adapter is now $($now.Name); re-applying"
        $adapter = $now
        End-Stage
        if ($attempt -eq 2) { Fail 'ICS would not stick to the current iPhone adapter after two attempts - run: on (full sequence)' }
    }
    Begin-Stage 'dhcp'
    # The lease is confirmation, not the share itself: adapter up plus ICS verified above is
    # already a working path, and the neighbor cache can lag the actual DHCP exchange by a
    # lot. The GUI's watchdog keeps watching for the lease for 90s and repairs if it never
    # comes, so holding "connecting" hostage for the old 30 iterations (which ran well past
    # 30 real seconds) bought nothing there. The CLI has no watchdog in "on", so it still
    # waits the full, now honest, 30 seconds.
    $w = Wait-Lease $(if ($script:GuiEvents) { 12 } else { 30 })
    End-Stage
    if (-not $w.Adapter -or $w.Adapter.Status -ne 'Up') { Fail 'the iPhone adapter disappeared while waiting for DHCP - the phone reset its USB connection' }
    return @{ Adapter = $w.Adapter; Lease = $w.Lease; Uplink = $uplink; UplinkLabel = $label }
}

function Show-OnSummary($r) {
    Write-Host ''
    Log OK 'USB SHARE ON'
    Log INFO "internet : $($r.Uplink) ($($r.UplinkLabel))"
    Log INFO "phone    : $($r.Adapter.Name), this PC ${Subnet}1"
    if ($r.Lease) { Log OK "lease    : $($r.Lease.IPAddress) ($($r.Lease.LinkLayerAddress), $($r.Lease.State))" }
    else { Log WARN 'lease    : not seen yet - check Settings > Ethernet on the phone, or run: status (the watchdog will re-apply ICS if it stays missing)' }
    Log INFO 'nothing wireless is emitted by this PC for this link'
}

function Start-Share([switch]$SkipWait) {
    Begin-Stage 'prepare'
    $knownPhone = $null
    if ($SkipWait) {
        $p = Get-Phone
        if (-not $p) { Fail 'no iPhone on USB and -NoWait was given, so not waiting for one' }
        # Hand the phone we just found to Get-State unless enabling it changed its state;
        # a PnP class scan is not free and this used to pay for two in a row.
        if (-not (Enable-IfDisabled $p)) { $knownPhone = $p }
    }
    else { $null = Wait-Phone }
    $s = Get-State $knownPhone
    if (-not $s.Phone) { Fail 'the phone disappeared from USB before the sequence could start' }
    if ($s.ShareOn -and $s.Uplink -and $s.IcsPublic -eq $s.Uplink) {
        Log OK "share already ON: $($s.IcsPublic) -> $($s.Adapter.Name) (adapter up, ICS private and public both correct)"
        if ($s.Lease) { Log OK "lease    : $($s.Lease.IPAddress) ($($s.Lease.LinkLayerAddress), $($s.Lease.State))" }
        else { Log WARN 'no DHCP lease is visible though - if the phone has no internet, run: ics' }
        End-Stage
        return
    }
    $phoneId = $s.Phone.InstanceId
    $script:LastPhoneId = $phoneId
    Log INFO "phone: $($s.Phone.FriendlyName) [$($s.Phone.Status)$(if ($s.Phone.Problem -ne 'CM_PROB_NONE') { ' ' + $s.Phone.Problem })] $phoneId"
    Disable-PhotoInterface
    $script:HotspotWasOn = $false
    $uplink = Stop-MobileHotspotIfOn
    # Get-State found the uplink a moment ago. Only a hotspot we actually stopped can have
    # moved the default route since then, so only that case earns a fresh routing query.
    $wifi = if ($script:HotspotWasOn -or -not $s.Uplink) { Get-WifiName } else { $s.Uplink }
    if (-not $wifi) { Fail 'no connected uplink adapter to share (nothing has a default route).' }
    Log INFO "uplink: $wifi ($uplink)"

    $adapter = $s.Adapter
    if ($adapter -and $adapter.Status -eq 'Up') {
        # The phone is still in NCM mode, so this is not a USB problem. Re-applying ICS is seconds
        # of work; the full sequence would reset a phone that was fine.
        Log WARN "adapter $($adapter.Name) is up but ICS is not correctly applied (private=$($s.IcsPrivate) public=$($s.IcsPublic) uplink=$wifi); re-applying ICS only, no mode switch"
        End-Stage
        Show-OnSummary (Enable-ShareIcs '' $wifi $uplink)
        return
    }

    # Only the full sequence needs this: an adapter that is already Up proved the driver
    # stack is live, reboot flag or not, and the ICS-only path above already returned.
    Assert-NoRebootRequired $phoneId
    End-Stage
    Begin-Stage 'reset-usb'
    Log STEP '1/3 reset phone to initial USB mode'
    Set-ConfigIndex $phoneId $SafeIndex 0
    $null = Invoke-Pnputil @('/restart-device', $phoneId)
    if (-not (Wait-Until { (Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue).Status -eq 'OK' } 20 'composite device OK')) {
        $d = Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue
        Log WARN "device still $($d.Status) ($($d.Problem)); disable/enable cycle"
        $null = Invoke-Pnputil @('/disable-device', $phoneId)
        # Wait for the disabled state itself, capped at the old fixed sleep, then enable.
        Wait-Until { $d = Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue; -not $d -or $d.Problem -eq 'CM_PROB_DISABLED' } 3 'composite device disabled' | Out-Null
        $null = Invoke-Pnputil @('/enable-device', $phoneId)
        if (-not (Wait-Until { (Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue).Status -eq 'OK' } 25 'composite device OK')) {
            $d = Get-PnpDevice -InstanceId $phoneId -ErrorAction SilentlyContinue
            Fail "phone composite device did not start ($($d.Status) $($d.Problem)) - unplug, wait 5s, replug"
        }
    }
    # children (incl. the PTP interface) appear a few seconds after the composite reports OK
    Wait-Until { Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_05AC&PID_12A*MI_00\*' } } 10 'PTP child present' | Out-Null
    Disable-PhotoInterface
    End-Stage
    Begin-Stage 'wait-filter'
    $m = Wait-ModeTool 15
    if ($m.rc -ne 0) {
        # The restart above can itself leave the device pending a reboot. Repairing a
        # healthy filter for another 15 seconds was exactly the 2026-12-21 dead end.
        Assert-NoRebootRequired $phoneId
        Log WARN 'filter not reachable yet; checking driver / filter and repairing'
        Begin-Stage 'repair-filter'
        $null = Repair-Filter $phoneId
        Disable-PhotoInterface
        End-Stage
        $m = Wait-ModeTool 15
    }
    if ($m.rc -ne 0) { Fail 'cannot reach the phone through the libusb filter - see the messages above; if libusb0 service could not start, turn off Memory Integrity and reboot; otherwise run Setup.ps1 again' }
    Log INFO "GET_MODE $($m.mode)"
    if ($m.mode -ne '3:3:3:0') { Log WARN "unexpected mode $($m.mode); trying the switch anyway" }

    End-Stage
    Begin-Stage 'mode-switch'
    Log STEP '2/3 switch phone to CDC-NCM (SET_MODE 3)'
    Set-ConfigIndex $phoneId $NcmIndex $SafeIndex
    $m = Invoke-ModeTool @('set', '3')
    if ($m.rc -ne 0) { Set-ConfigIndex $phoneId $SafeIndex 0; Fail 'phone rejected the mode switch - unplug, replug, run again' }
    Log OK 'switch accepted, phone is re-enumerating'
    End-Stage
    Begin-Stage 'wait-adapter'
    # A previous interrupted run can leave the NCM function disabled; Windows persists that per instance.
    if (-not (Wait-Until { (Get-PhoneNcmFunctions $phoneId | Where-Object { $_.InstanceId -like '*CDC_0D&MI_02*' }) } 15 'NCM function present')) {
        Log WARN 'iPhone device nodes right now:'
        Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_05AC&PID_12A*' } | ForEach-Object { Log WARN "  $($_.InstanceId) [$($_.Class)] $($_.Status) $($_.Problem)" }
        $ix = Get-ConfigIndex $phoneId
        $drv = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Enum\$phoneId" -ErrorAction SilentlyContinue).Driver
        $ec = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$drv" -ErrorAction SilentlyContinue).EnumeratorClass
        Log WARN "usbccgp index=$($ix.OriginalConfigurationValue)/$($ix.AltConfigurationValue) EnumeratorClass=$($ec -join ',') (expected 2,0,0)"
        Log WARN 'if the phone shows a Trust prompt, tap Trust, then run again'
    }
    Get-PhoneNcmFunctions $phoneId | Where-Object { $_.Problem -eq 'CM_PROB_DISABLED' } | ForEach-Object {
        Log WARN "NCM function $($_.InstanceId.Split('\')[1]) was disabled; enabling"
        $null = Invoke-Pnputil @('/enable-device', $_.InstanceId)
    }
    $adapter = Wait-ForValue { $a = Get-PhoneAdapter; if ($a -and $a.Status -eq 'Up') { $a } } 30 'NCM adapter up'
    if (-not $adapter) {
        $ncm = Get-PhoneNcmFunctions $phoneId
        foreach ($f in $ncm) { Log WARN "NCM function $($f.InstanceId.Split('\')[1]): $($f.Status) $($f.Problem)" }
        Set-ConfigIndex $phoneId $SafeIndex 0
        Fail 'USB Ethernet adapter did not come up - unplug, replug, run again'
    }
    Log OK "adapter $($adapter.Name) up, mac $($adapter.MacAddress)"
    Disable-PhotoInterface   # PTP interface has a new instance id in the NCM configuration
    End-Stage
    # No settle sleep here any more. What actually has to catch up is the ICS COM enumeration,
    # and Enable-ShareIcs polls exactly that, so a fast machine no longer pays three seconds
    # for a slow one's sake.
    Show-OnSummary (Enable-ShareIcs '3/3 ' $wifi $uplink)
}

function Stop-Share {
    # Deliberately not Get-State: stopping needs the phone and the ICS map, and nothing else.
    # The full state also listed every adapter, queried the routing table and read the DHCP
    # neighbor cache, all in a fresh process where first calls load modules - seconds spent
    # answering questions "off" never asks.
    Begin-Stage 'stop-ics'
    $phone = Get-Phone
    $ics = Get-Ics
    # Any ICS sharing at all gets cleared, not only a share that still looks healthy: a stale
    # private side on a ghost adapter is exactly what "off" has to be able to remove.
    $cleared = @(Clear-IcsSharing $ics)
    if ($cleared.Count) {
        # Believe the read-back, not DisableSharing returning quietly. One retry covers the
        # ICS service being mid-transition; anything still shared after that is a failure the
        # GUI must show, not a stop it may claim.
        $sum = Get-IcsSummary (Get-Ics)
        if ($sum.PublicAll.Count -or $sum.PrivateAll.Count) {
            Log WARN "ICS still shows sharing after the first clear (private=$($sum.PrivateAll -join ', ') public=$($sum.PublicAll -join ', ')); clearing again"
            $null = @(Clear-IcsSharing (Get-Ics))
            $sum = Get-IcsSummary (Get-Ics)
            if ($sum.PublicAll.Count -or $sum.PrivateAll.Count) {
                Fail "ICS sharing would not turn off (private=$($sum.PrivateAll -join ', ') public=$($sum.PublicAll -join ', ')) - turn it off in Windows Settings, or run: off again"
            }
        }
        Log OK "USB SHARE OFF (ICS cleared on: $($cleared -join ', '), verified off)"
    }
    else { Log INFO 'share already OFF (no ICS sharing was enabled anywhere)' }
    End-Stage
    Begin-Stage 'stop-index'
    if ($phone) {
        $unsafe = @(Restore-SafeIndex $phone.InstanceId)
        if ($unsafe.Count) { Fail "the usbccgp config index could not be restored to the safe value for $($unsafe -join ', ') - a replug may fail to start until this is repaired" }
        Log INFO 'usbccgp index at the safe value, verified by read-back (replug-proof)'
    }
    else {
        $unsafe = @(Restore-SafeIndex)
        if ($unsafe.Count) { Fail "the safe usbccgp index could not be restored for $($unsafe -join ', ') - a replug may fail to start until this is repaired" }
        Log INFO 'phone not present; safe usbccgp index verified in the registry for known iPhones'
    }
    End-Stage
    Log INFO 'phone stays in NCM mode until unplugged; harmless'
}

# ---------------------------------------------------------------------------------------------
# Watchdog. One classifier, fed by the probe payload, decides what is wrong; the repair follows
# from that, because "run the full sequence again" is the wrong answer to most of these.
function Get-LinkState($p) {
    if (-not $p.phone.present) { return 'NoPhone' }
    if (-not $p.adapter.present) { return 'NoAdapter' }
    if ($p.adapter.status -ne 'Up') { return 'AdapterDown' }
    if (-not $p.uplink) { return 'NoUplink' }
    if (-not $p.ics.privateOn -or -not $p.ics.publicName) { return 'IcsBroken' }
    if ($p.ics.publicName -ne $p.uplink) { return 'IcsBroken' }   # uplink moved, e.g. Wi-Fi to LAN
    if (-not $p.lease) { return 'NoLease' }
    return 'Healthy'
}
function Get-StateCause($state, $p) {
    switch ($state) {
        'NoPhone'     { return 'the iPhone is no longer on USB' }
        'NoAdapter'   { return "phone still on USB ($($p.phone.id), index $($p.configIndex)) but the NCM adapter is gone - iOS reset its USB connection or the mode was lost" }
        'AdapterDown' { return "adapter $($p.adapter.name) is $($p.adapter.status) while the phone is still on USB" }
        'NoUplink'    { return "no default route on this PC, so there is nothing to share (adapter $($p.adapter.name) is up, ICS private=$($p.ics.privateName) public=$($p.ics.publicName))" }
        'UplinkBack'  { return "uplink $($p.uplink) is back; ICS does not reliably resume by itself" }
        'NoLease'     { return "adapter $($p.adapter.name) up and ICS correct, but no DHCP lease and no real traffic" }
        'IcsBroken'   {
            if ($p.ics.privateName -and $p.ics.privateName -ne $p.adapter.name) {
                return "ICS private side points at '$($p.ics.privateName)' but the iPhone adapter is now '$($p.adapter.name)' - the adapter changed identity under the share"
            }
            if ($p.ics.publicName -and $p.uplink -and $p.ics.publicName -ne $p.uplink) {
                return "ICS public side is '$($p.ics.publicName)' but the uplink is now '$($p.uplink)'"
            }
            return "ICS is off or half-applied (private=$($p.ics.privateName) public=$($p.ics.publicName), adapter $($p.adapter.name) up, uplink $($p.uplink))"
        }
        default       { return $state }
    }
}
# Consecutive samples needed before a state is believed. A sample is the probe plus a 2s pause,
# so roughly 3-5s: three samples ride out a USB re-enumeration, ten give DHCP a fair chance.
function Get-Debounce($state) {
    switch ($state) { 'NoLease' { return 10 } 'UplinkBack' { return 2 } default { return 3 } }
}

$script:CtrPrev = $null; $script:CtrName = $null; $script:CtrTime = $null
function Reset-Counters { $script:CtrPrev = $null; $script:CtrName = $null; $script:CtrTime = $null }
# Prints one counter line and reports whether real data moved. Rates use the measured interval,
# and a counter that went backwards (adapter restarted) restarts from zero instead of printing
# a negative rate.
function Show-Counters($p) {
    $cur = Get-NetAdapterStatistics -Name $p.adapter.name -ErrorAction SilentlyContinue
    if (-not $cur) { return $false }
    $now = Get-Date; $rx = 0; $tx = 0; $moved = $false
    if ($script:CtrPrev -and $script:CtrName -eq $p.adapter.name) {
        $dt = ($now - $script:CtrTime).TotalSeconds
        if ($dt -le 0) { $dt = 1 }
        $drx = [double]$cur.ReceivedBytes - [double]$script:CtrPrev.ReceivedBytes
        $dtx = [double]$cur.SentBytes - [double]$script:CtrPrev.SentBytes
        if ($drx -lt 0 -or $dtx -lt 0) { Log DBG 'adapter counters reset; rates restart from zero'; $drx = 0; $dtx = 0 }
        # Well above DHCP/mDNS chatter, so this really means the phone is passing data.
        $moved = (($drx + $dtx) -gt 50KB)
        $rx = [math]::Round($drx / $dt / 1KB, 1)
        $tx = [math]::Round($dtx / $dt / 1KB, 1)
    }
    $script:CtrPrev = $cur; $script:CtrName = $p.adapter.name; $script:CtrTime = $now
    Write-Host ('[{0}] {1,-10} rx {2,8} KB/s  tx {3,8} KB/s  total rx {4} MB tx {5} MB  phone {6}' -f @(
        (Get-Date -Format 'HH:mm:ss'), $p.adapter.status, $rx, $tx,
        [math]::Round($cur.ReceivedBytes / 1MB, 1), [math]::Round($cur.SentBytes / 1MB, 1),
        $(if ($p.lease) { $p.lease.ip } else { '-' })))
    return $moved
}
# Backoff that still notices an unplug: sleep in chunks and bail out to the probing loop early.
function Wait-Backoff([int]$seconds) {
    $left = $seconds
    while ($left -gt 0) {
        $chunk = [math]::Min(5, $left)
        Start-Sleep $chunk
        $left -= $chunk
        if (-not (Get-Phone)) { return }
    }
}

# Standalone watch: counters plus state changes, and one bad sample never ends it. Only a real
# unplug, confirmed five times, does.
function Watch-Share {
    $p = Get-ProbeData
    if (-not $p.adapter.present) { Fail 'no phone adapter to watch - run: on first' }
    Log INFO "watching $($p.adapter.name) - Ctrl+C to stop (a drop needs 3 samples before it counts, an unplug needs 5)"
    Reset-Counters
    $badState = $null; $badCount = 0
    while ($true) {
        Start-Sleep 2
        $p = Get-ProbeData
        $state = Get-LinkState $p
        if ($p.adapter.present -and $p.adapter.status -eq 'Up') { $null = Show-Counters $p }
        if ($state -eq 'Healthy') {
            if ($badState) { Log OK "healthy again (the $badState scare lasted $badCount sample(s))" }
            $badState = $null; $badCount = 0
            continue
        }
        if ($state -eq $badState) { $badCount++ }
        else { $badState = $state; $badCount = 1; Log WARN "suspect: $(Get-StateCause $state $p) (sample 1)" }
        if ($state -eq 'NoPhone' -and $badCount -ge 5) { Log WARN 'phone unplugged (confirmed 5 samples); watch ends'; return }
        if ($state -ne 'NoPhone' -and $badCount -eq (Get-Debounce $state)) {
            Log ERR "confirmed: $(Get-StateCause $state $p)"
            Log INFO 'watch does not repair anything - auto does, or run: ics / on'
        }
    }
}

# Plug-and-go: wait for phone -> share on -> watchdog -> on a confirmed unplug, clean up and wait
# again. While the phone is plugged in there is no give-up path: failed repairs back off
# 5/10/20/40/80s and then every 120s, and each attempt starts by re-probing, so a repair that
# stopped fitting the fault gets replaced by the one that does.
function Start-Auto {
    Log INFO 'auto mode - Ctrl+C to stop (watchdog on: 3 samples before a drop counts, 10 for a missing lease, capped backoff, no giving up while the phone is plugged in)'
    while ($true) {
        $null = Wait-Phone
        $failures = 0; $leaseRepairs = 0
        $pending = 'Full'; $reason = 'phone connected'
        $badState = $null; $badCount = 0; $uplinkLost = $false; $unplugged = $false
        Reset-Counters

        while (-not $unplugged) {
            if ($pending) {
                $action = $pending; $pending = $null; $badState = $null; $badCount = 0
                try {
                    if ($action -eq 'Ics') { Log INFO "repairing, ICS only: $reason"; Show-OnSummary (Enable-ShareIcs) }
                    else { Log INFO "repairing, full sequence: $reason"; Start-Share -SkipWait }
                    if ($failures -gt 0) { Log OK "recovered after $failures failed attempt(s)" }
                    # Both repairs need a live uplink and leave ICS freshly applied, so a remembered
                    # uplink loss must not trigger a second, pointless ICS repair right after.
                    $failures = 0; $uplinkLost = $false
                    Reset-Counters
                }
                catch {
                    $failures++
                    Log ERR "repair failed (attempt $failures, $action): $($_.Exception.Message)"
                    if (-not (Get-Phone)) { Log WARN 'and the phone is not on USB right now; probing before deciding it was unplugged' }
                    else {
                        $delay = [int][math]::Min(120, 5 * [math]::Pow(2, $failures - 1))
                        Log WARN "phone still connected; next attempt in ${delay}s (backoff is capped at 120s, auto does not give up)"
                        Wait-Backoff $delay
                    }
                    # No pending action is carried over on purpose: the probes below pick the repair
                    # that fits the state as it is now, not as it was before the failure.
                    continue
                }
            }

            Start-Sleep 2
            $p = Get-ProbeData
            $state = Get-LinkState $p
            $moved = $false
            if ($p.adapter.present -and $p.adapter.status -eq 'Up') { $moved = Show-Counters $p }
            if ($state -eq 'NoLease' -and $moved) { $state = 'Healthy' }   # data is flowing; the neighbor cache is just being odd
            if ($uplinkLost -and $p.uplink -and $p.adapter.present -and $p.adapter.status -eq 'Up' -and $state -ne 'NoAdapter') { $state = 'UplinkBack' }

            if ($state -eq 'Healthy') {
                if ($badState) { Log OK "healthy again before the debounce confirmed anything ($badState lasted $badCount sample(s)) - no repair needed" }
                $badState = $null; $badCount = 0; $leaseRepairs = 0; $failures = 0
                continue
            }
            if ($state -eq $badState) { $badCount++ }
            else {
                $badState = $state; $badCount = 1
                if ($state -eq 'UplinkBack') { Log INFO "$(Get-StateCause $state $p) (sample 1/$(Get-Debounce $state))" }
                else { Log WARN "suspect drop: $(Get-StateCause $state $p) (sample 1/$(Get-Debounce $state))" }
            }
            if ($badCount -lt (Get-Debounce $state)) { continue }

            $cause = Get-StateCause $state $p
            switch ($state) {
                'NoPhone' {
                    Log WARN "phone unplugged, confirmed $badCount samples: $cause"
                    $unplugged = $true
                }
                'NoUplink' {
                    if (-not $uplinkLost) {
                        Log WARN "uplink lost, confirmed $badCount samples: $cause"
                        Log INFO 'waiting for the uplink instead of repairing blind; ICS gets re-applied the moment it is back'
                        $uplinkLost = $true
                    }
                }
                'UplinkBack' { Log WARN "uplink is back: $cause"; $uplinkLost = $false; $pending = 'Ics'; $reason = $cause }
                'NoAdapter'  { Log ERR "drop confirmed ($badCount samples): $cause"; $pending = 'Full'; $reason = $cause }
                'AdapterDown' { Log ERR "drop confirmed ($badCount samples): $cause"; $pending = 'Full'; $reason = $cause }
                'IcsBroken'  { Log ERR "drop confirmed ($badCount samples): $cause"; $pending = 'Ics'; $reason = $cause }
                'NoLease' {
                    $leaseRepairs++
                    Log ERR "no lease, confirmed $badCount samples (repair $leaseRepairs): $cause"
                    if ($leaseRepairs -le 2) { $pending = 'Ics'; $reason = $cause }
                    elseif ($leaseRepairs -eq 3) { $pending = 'Full'; $reason = "$cause; ICS alone did not fix it twice" }
                    else {
                        # Bouncing a link every minute forever helps nobody. Pause properly, then
                        # start the ladder again - still no permanent give-up.
                        Log WARN 'still no lease after ICS twice and a full sequence. The phone may want an unlock, or the cable is marginal. Pausing 120s, then trying again.'
                        Wait-Backoff 120
                        $leaseRepairs = 0; $badState = $null; $badCount = 0
                    }
                }
            }
        }

        # A confirmed unplug is the only thing that clears the share.
        try {
            $cleared = @(Clear-IcsSharing (Get-Ics))
            if ($cleared.Count) { Log INFO "ICS cleared on: $($cleared -join ', ')" }
        } catch { Log WARN "could not clear ICS after the unplug: $($_.Exception.Message)" }
        if ($script:LastPhoneId) { $null = @(Restore-SafeIndex $script:LastPhoneId) } else { $null = @(Restore-SafeIndex) }
        Log INFO 'share cleared, safe config restored; waiting for the phone to come back'
    }
}

function Show-Menu {
    while ($true) {
        $s = Show-Status
        Write-Host '  [1] turn ON    [2] turn OFF    [3] watch traffic    [4] auto (plug-and-go)    [5] re-apply ICS only    [r] refresh    [q] quit'
        $k = Read-Host '  >'
        try {
            switch ($k.Trim().ToLower()) {
                '1' { Start-Share }
                '2' { Stop-Share }
                '3' { Watch-Share }
                '4' { Start-Auto }
                '5' { Show-OnSummary (Enable-ShareIcs) }
                'r' { }
                'q' { return }
                default { }
            }
        }
        catch { Log ERR $_.Exception.Message }
        Write-Host ''
    }
}

# The confirmation probe, from the process that just did the work. Modules are loaded and the
# phone's PnP class is proven here, so this costs a few hundred milliseconds; the GUI asking
# again would mean a new powershell.exe and roughly two seconds of module loads to learn the
# same facts. CLI runs skip it - nobody is parsing JSON there.
function Send-FinalProbe {
    if (-not $script:GuiEvents) { return }
    Begin-Stage 'confirm'
    $d = Get-ProbeData
    [Console]::Out.WriteLine('@@JSON@@ ' + ($d | ConvertTo-Json -Compress -Depth 5))
    [Console]::Out.Flush()
    End-Stage
}

# Simulated checks for the waiting logic. No device, no ICS, no registry: conditions are
# scriptblocks with clocks in them, which is the only honest way to prove a deadline is a
# deadline and a poll is tight, short of borrowing the user's iPhone.
function Invoke-EngineSelfTest {
    $failures = 0
    function Check([string]$name, [bool]$ok, [string]$detail = '') {
        Write-Host ("{0}  {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if ($detail) { "  ($detail)" } else { '' }))
        if (-not $ok) { $script:SelfTestFailures++ }
    }
    $script:SelfTestFailures = 0

    $script:TCalls = 0
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $v = Wait-ForValue { $script:TCalls++; 'now' } 5 'immediate' 200
    Check 'condition already true returns at once, no sleep' ($v -eq 'now' -and $script:TCalls -eq 1 -and $sw.Elapsed.TotalMilliseconds -lt 100) "$([int]$sw.Elapsed.TotalMilliseconds)ms, $script:TCalls call(s)"

    $clock = [Diagnostics.Stopwatch]::StartNew()
    $v = Wait-ForValue { if ($clock.Elapsed.TotalMilliseconds -ge 300) { 'ready' } } 5 'ready at 300ms' 50
    Check 'a condition that turns true at 300ms is noticed within a poll, not a second' ($v -eq 'ready' -and $clock.Elapsed.TotalMilliseconds -ge 300 -and $clock.Elapsed.TotalMilliseconds -lt 550) "$([int]$clock.Elapsed.TotalMilliseconds)ms"

    $script:TCalls = 0
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $v = Wait-ForValue { $script:TCalls++; Start-Sleep -Milliseconds 120; $null } 0.5 'slow check that never passes' 50
    $elapsed = $sw.Elapsed.TotalMilliseconds
    Check 'timeout is a deadline even when the check itself is slow (old loop counted iterations)' ($null -eq $v -and $elapsed -ge 500 -and $elapsed -lt 800) "$([int]$elapsed)ms for a 500ms deadline, $script:TCalls call(s)"

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ok = Wait-Until { $false } 0.4 'never' 50
    Check 'Wait-Until reports a timeout on time' (-not $ok -and $sw.Elapsed.TotalMilliseconds -ge 400 -and $sw.Elapsed.TotalMilliseconds -lt 650) "$([int]$sw.Elapsed.TotalMilliseconds)ms"

    # DHCP polling with a fake adapter: the lease appears on the fourth look, and the adapter
    # is re-found every time, because trusting a pre-bounce name is the bug this loop exists for.
    $script:TAdapterCalls = 0; $script:TLeaseCalls = 0
    function script:Get-PhoneAdapter { $script:TAdapterCalls++; [pscustomobject]@{ Name = 'Fake NCM'; Status = 'Up' } }
    function script:Get-Lease($alias) { $script:TLeaseCalls++; if ($script:TLeaseCalls -ge 4) { [pscustomobject]@{ IPAddress = '192.168.137.5'; LinkLayerAddress = '02-00-00-00-00-01'; State = 'Reachable' } } }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $w = Wait-Lease 5
    Check 'DHCP poll re-finds the adapter each time and returns the lease it found' ($w.Lease.IPAddress -eq '192.168.137.5' -and $script:TAdapterCalls -ge 4 -and $sw.Elapsed.TotalMilliseconds -lt 1500) "$([int]$sw.Elapsed.TotalMilliseconds)ms, $script:TAdapterCalls adapter look(s)"
    $script:TLeaseCalls = 0
    function script:Get-Lease($alias) { $script:TLeaseCalls++; $null }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $w = Wait-Lease 0.6
    Check 'a lease that never comes ends at the deadline with the adapter still reported' ($null -eq $w.Lease -and $w.Adapter.Status -eq 'Up' -and $sw.Elapsed.TotalMilliseconds -lt 900) "$([int]$sw.Elapsed.TotalMilliseconds)ms"

    Check 'neighbor states map back to the cmdlet names' ((Convert-NeighborState 0) -eq 'Unreachable' -and (Convert-NeighborState 1) -eq 'Incomplete' -and (Convert-NeighborState 4) -eq 'Stale' -and (Convert-NeighborState 5) -eq 'Reachable' -and (Convert-NeighborState 6) -eq 'Permanent')
    Check 'safe index means exactly 2/0' ((Test-SafeIndex ([pscustomobject]@{ OriginalConfigurationValue = 2; AltConfigurationValue = 0 })) -and -not (Test-SafeIndex ([pscustomobject]@{ OriginalConfigurationValue = 4; AltConfigurationValue = 2 })) -and -not (Test-SafeIndex $null))

    $script:StageStack = @(); $script:StageRecords = @()
    Begin-Stage 'outer'; Start-Sleep -Milliseconds 60
    Begin-Stage 'inner'; Start-Sleep -Milliseconds 40; End-Stage
    End-Stage
    $outer = $script:StageRecords | Where-Object { $_.Key -eq 'outer' }
    $inner = $script:StageRecords | Where-Object { $_.Key -eq 'inner' }
    Check 'stage timing nests, and the outer stage contains the inner one' ($inner.Depth -eq 1 -and $outer.Depth -eq 0 -and $outer.Seconds -ge $inner.Seconds -and $outer.Seconds -ge 0.09) ("outer {0:0.00}s inner {1:0.00}s" -f $outer.Seconds, $inner.Seconds)
    Begin-Stage 'left-open'
    Write-TimingSummary 'selftest' ([Diagnostics.Stopwatch]::StartNew())
    Check 'a stage left open by a failure is still accounted for' ($script:StageStack.Count -eq 0 -and [bool]($script:StageRecords | Where-Object { $_.Key -eq 'left-open' }))

    # Regression, 2026-12-21 real iPhone: Start-Process -PassThru + WaitForExit()
    # without caching .Handle made ExitCode $null, and $null -ne 0 is $true, so a
    # successful GET_MODE was treated as failure. "devices" exits 0 whether or not
    # a phone is plugged in, which makes it the right probe for this.
    if ($script:NativeExe) {
        $r = Invoke-NativeModeTool @('devices')
        Check 'native mode tool exit code is read back, not lost as $null' ($null -ne $r.rc -and $r.rc -eq 0) "rc=[$($r.rc)] $($r.out -join ' ')"
    } else { Write-Host 'SKIP  native mode tool exit code (no USBShare.exe next to the engine)' }

    Check 'reboot-required check on a device that does not exist reads as no, not an exception' (-not (Test-DeviceRebootRequired 'USB\VID_0000&PID_0000\USBShareSelfTest'))

    Write-Host $(if ($script:SelfTestFailures) { "ENGINE SELFTEST GAGAL ($script:SelfTestFailures)" } else { 'ENGINE SELFTEST LULUS' })
    return $script:SelfTestFailures
}

# ---------------------------------------------------------------------------------------------
Log DBG "---- USB Share start: command=$Command guiEvents=$script:GuiEvents full=$Full noWait=$NoWait"
$script:OpTimer = $null
$script:OpName = $null
if ($Command -in 'on', 'off', 'ics') {
    $script:OpTimer = [Diagnostics.Stopwatch]::StartNew()
    $script:OpName = switch ($Command) { 'on' { 'connecting' } 'off' { 'stopping' } default { 'ics-only' } }
}
try {
    switch ($Command) {
        'on'     { Start-Share -SkipWait:$NoWait; Send-FinalProbe }
        'off'    { Stop-Share }
        'ics'    { Show-OnSummary (Enable-ShareIcs); Send-FinalProbe }
        'selftest' { if (Invoke-EngineSelfTest) { $script:ExitCode = 1 } }
        'probe'  {
            $d = Get-ProbeData -Full:$Full
            [Console]::Out.WriteLine('@@JSON@@ ' + ($d | ConvertTo-Json -Compress -Depth 5))
            [Console]::Out.Flush()
        }
        'status' { Show-Status | Out-Null }
        'watch'  { Watch-Share }
        'auto'   { Start-Auto }
        'menu'   { Show-Menu }
        'fix'    {
            $p = Wait-Phone
            if (-not $p) { Fail 'the phone disappeared from USB before the repair could start' }
            $null = Repair-Filter $p.InstanceId
            $m = Wait-ModeTool 20
            if ($m.rc -eq 0) { Log OK "filter works: GET_MODE $($m.mode) - now run USB Share.cmd" }
            else { Log ERR 'still unreachable - unplug/replug the phone once and run "fix" again; if the service error above persists, see README'; $script:ExitCode = 1 }
        }
    }
}
catch {
    Log ERR $_.Exception.Message
    if ($script:OpTimer) { Write-TimingSummary "$script:OpName (failed)" $script:OpTimer; $script:OpTimer = $null }
    if ($script:ShowDebug) { Write-Host $_.ScriptStackTrace -ForegroundColor DarkGray }
    $script:ExitCode = 1
}
if ($script:OpTimer) { Write-TimingSummary $script:OpName $script:OpTimer }
if ($Command -notin 'menu', 'status', 'probe', 'selftest' -and -not $script:GuiEvents) { Write-Host ''; Wait-KeyPress }
exit $script:ExitCode
