# One-time setup for iPhone USB reverse tethering on Windows. Run once, as admin, with the iPhone plugged in.
# Everything it changes is listed in README.md and reverted by Uninstall.ps1.
#
#   1. pyusb for the current Python (skipped with -Native: the GUI carries the mode tool itself)
#   2. libusb-win32 1.4.0.2 (downloaded from the GitHub release, SHA-256 verified): filter driver on the
#      iPhone composite device only, libusb0.dll next to the scripts, libusb0.sys into System32\drivers
#   3. usbccgp: CDC enumeration on (EnumeratorClass), safe configuration index, Apple's lower filter detached
#   4. verification: GET_MODE through the filter must answer 3:3:3:0

param([switch]$Native)
$ErrorActionPreference = 'Stop'
$script:Failed = $false
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList ("-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" + $(if ($Native) { ' -Native' } else { '' }))
    exit
}

$Zip    = 'https://github.com/mcuee/libusb-win32/releases/download/release_1.4.0.2/libusb-win32-bin-1.4.0.2.zip'
$ZipSha = '00004c92cdb99be36e17fb2377165eb97e63b48ba895bfc04a642ea9c3e26d94'
$Tools  = Join-Path $PSScriptRoot 'libusb-win32'
$HwId   = 'USB\VID_05AC&PID_12A8'
$Arch   = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'amd64' }

function Step($n) { Write-Host "`n== $n" -ForegroundColor Cyan }
function Ok($m)   { Write-Host "   $m" -ForegroundColor Green }
function Info($m) { Write-Host "   $m" }
# The GUI's built-in mode tool. USBSHARE_EXE is the running GUI, so a dist build verifies
# with itself rather than with a stale copy in the project folder. WinExe again, so the
# output is redirected to a file and the exit code read from the process object.
function Invoke-NativeMode([string[]]$argv) {
    $exe = $null
    foreach ($c in @($env:USBSHARE_EXE, (Join-Path $PSScriptRoot 'USBShare.exe'))) {
        if ($c -and (Test-Path -LiteralPath $c)) { $exe = $c; break }
    }
    if (-not $exe) { throw 'USBShare.exe not found, so -Native has no mode tool. Put it next to Setup.ps1, or run Setup without -Native to use Python.' }
    $tag = [guid]::NewGuid().ToString('N')
    $o = Join-Path $env:TEMP "usbshare-setup-$tag.out"; $e = Join-Path $env:TEMP "usbshare-setup-$tag.err"
    try {
        $dll = Join-Path $PSScriptRoot 'libusb0.dll'
        $p = Start-Process -FilePath $exe -ArgumentList (@('--iphone-mode') + $argv + @("--dll=`"$dll`"")) `
            -Wait -PassThru -NoNewWindow -RedirectStandardOutput $o -RedirectStandardError $e
        $out = @(); foreach ($f in $o, $e) { if (Test-Path $f) { $out += @(Get-Content $f | Where-Object { "$_".Trim() }) } }
        return @{ rc = $p.ExitCode; out = $out }
    } finally { Remove-Item $o, $e -Force -ErrorAction SilentlyContinue }
}

function Test-DeviceRebootRequired([string]$phoneId) {
    # DEVPKEY_Device_IsRebootRequired; see USB-Share.ps1 for the 2026-12-21 real-iPhone
    # story. In short: after a clean driver uninstall Windows can hold the composite
    # device "pending system reboot", the filter then registers and its service runs,
    # but the stack never activates and verification waits the full 25s for nothing.
    try {
        $p = Get-PnpDeviceProperty -InstanceId $phoneId -KeyName 'DEVPKEY_Device_IsRebootRequired' -ErrorAction Stop
        return [bool]$p.Data
    } catch { return $false }
}
function Assert-NoRebootRequired([string]$phoneId) {
    # The token lets the GUI show this in the user's language.
    if (Test-DeviceRebootRequired $phoneId) {
        throw 'Windows is holding the iPhone pending a system reboot, so the new driver stack will not activate and waiting will not help. Restart Windows once, plug the iPhone back in unlocked, then run Setup again. [USBSHARE_REBOOT_REQUIRED]'
    }
}

try {
    if ($Native) {
        Step 'Mode tool (built in, no Python)'
        Ok 'USBShare.exe carries the libusb mode tool; Python and pyusb are not installed'
    } else {
    Step 'Python + pyusb'
    $py = Get-Command python -ErrorAction SilentlyContinue
    if (-not $py) { throw 'python not found on PATH. Install Python 3 (python.org) and tick "Add to PATH".' }
    Info "python: $($py.Source)"
    $null = & python -c 'import usb.core' 2>&1
    if ($LASTEXITCODE -ne 0) { Info 'installing pyusb...'; & python -m pip install --quiet pyusb; if ($LASTEXITCODE -ne 0) { throw 'pip install pyusb failed' } }
    Ok 'pyusb available'
    }

    Step 'libusb-win32 1.4.0.2'
    $exe = Join-Path $Tools "bin\$Arch\install-filter.exe"
    if (-not (Test-Path $exe)) {
        $tmp = Join-Path $env:TEMP 'libusb-win32-bin-1.4.0.2.zip'
        Info "downloading $Zip"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $Zip -OutFile $tmp -UseBasicParsing
        $h = (Get-FileHash $tmp -Algorithm SHA256).Hash.ToLower()
        if ($h -ne $ZipSha) { Remove-Item $tmp -Force; throw "SHA-256 mismatch for libusb-win32 zip: $h" }
        Ok 'SHA-256 verified'
        Expand-Archive -Path $tmp -DestinationPath $env:TEMP -Force
        Move-Item (Join-Path $env:TEMP 'libusb-win32-bin-1.4.0.2') $Tools -Force
        Remove-Item $tmp -Force
    }
    $sig = Get-AuthenticodeSignature (Join-Path $Tools 'bin\libusb0.cat')
    if ($sig.Status -ne 'Valid') { throw "libusb0.cat signature not valid: $($sig.Status)" }
    Info "catalog signer: $($sig.SignerCertificate.Subject.Split(',')[0])"
    Copy-Item (Join-Path $Tools "bin\$Arch\libusb0.dll") (Join-Path $PSScriptRoot 'libusb0.dll') -Force
    Ok 'libusb0.dll placed next to the scripts'

    Step 'iPhone on USB'
    $phone = Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match '^USB\\VID_05AC&PID_12A[0-9A-F]\\[^&]+$' } | Select-Object -First 1
    if (-not $phone) { throw 'No iPhone on USB. Plug it in with a data cable (unlock it once if it has been locked for a while) and run Setup again.' }
    $id = $phone.InstanceId
    Info "phone: $($phone.FriendlyName) [$($phone.Status)] $id"

    # Before touching the driver at all: a device already pending a reboot (typically
    # from a clean uninstall minutes earlier) would take the filter registration and
    # still never answer, and the user would learn that only after the full verification.
    Assert-NoRebootRequired $id

    Step 'libusb-win32 filter driver on the iPhone composite device'
    if (-not (Get-Service libusb0 -ErrorAction SilentlyContinue) -or -not ((Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Enum\$id").UpperFilters -contains 'libusb0')) {
        & $exe install "--device=$HwId" | Out-Null
    }
    # the installer registers the service but does not copy the driver file (skip if already loaded)
    $sysDst = "$env:SystemRoot\System32\drivers\libusb0.sys"
    if (-not (Test-Path $sysDst) -or (Get-Service libusb0 -ErrorAction SilentlyContinue).Status -ne 'Running') {
        Copy-Item (Join-Path $Tools "bin\$Arch\libusb0.sys") $sysDst -Force
        try { Start-Service libusb0 -ErrorAction Stop } catch { }
    }
    Ok "filter installed, service $((Get-Service libusb0).Status)"

    Step 'usbccgp configuration'
    $enumKey = "HKLM:\SYSTEM\CurrentControlSet\Enum\$id"
    $drv = (Get-ItemProperty $enumKey).Driver
    if (-not $drv) { throw 'device has no driver key (usbccgp not bound?)' }
    $swKey = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$drv"
    Set-ItemProperty $swKey EnumeratorClass ([byte[]](0x02, 0x00, 0x00)) -Type Binary
    Info "EnumeratorClass = 02 00 00 on $swKey"
    $lf = (Get-ItemProperty $enumKey).LowerFilters
    if ($lf -contains 'AppleLowerFilter') {
        $rest = @($lf | Where-Object { $_ -ne 'AppleLowerFilter' })
        if ($rest.Count) { Set-ItemProperty $enumKey LowerFilters ([string[]]$rest) -Type MultiString } else { Remove-ItemProperty $enumKey LowerFilters }
        Info 'AppleLowerFilter detached from the iPhone device (it forces USB configuration 1)'
    }
    $hk = "$enumKey\Device Parameters"
    Set-ItemProperty $hk OriginalConfigurationValue 2 -Type DWord
    Set-ItemProperty $hk AltConfigurationValue 0 -Type DWord
    Info 'OriginalConfigurationValue = 2 (safe: PTP + usbmux)'
    pnputil /restart-device "$id" | Out-Null
    $t = 0; while ($t -lt 25 -and (Get-PnpDevice -InstanceId $id).Status -ne 'OK') { Start-Sleep 1; $t++ }
    Ok "device restarted: $((Get-PnpDevice -InstanceId $id).Status)"

    # The restart above can itself leave the device pending a reboot.
    Assert-NoRebootRequired $id

    Step 'verification'
    # Poll, do not take one sample. The composite device reports OK seconds before
    # the libusb filter is enumerable (2026-12-21, real iPhone: one sample 3s after
    # the restart saw 0 devices and called the whole setup failed, while the very
    # next run answered GET_MODE 3:3:3:0). The native helper waits in-process; the
    # Python path loops here.
    if ($Native) { $r = Invoke-NativeMode @('get', '--wait=25'); $out = $r.out; $rc = $r.rc }
    else {
        $deadline = (Get-Date).AddSeconds(25)
        do { $out = & python (Join-Path $PSScriptRoot 'iphone_mode.py') get 2>&1; $rc = $LASTEXITCODE; if ($rc -ne 0) { Start-Sleep -Milliseconds 500 } } while ($rc -ne 0 -and (Get-Date) -lt $deadline)
    }
    Info ($out -join ' | ')
    if ($rc -ne 0) { throw 'the filter is installed and its service is running, but the iPhone still did not answer through it after 25 seconds. Unplug the iPhone, wait 5 seconds, plug it back in (unlock it), then run Setup again - it is safe to repeat. If it still fails, restart Windows once and run Setup again.' }
    Ok 'phone reachable through the filter'
    Write-Host ''
    Write-Host '  Setup complete. Double-click "USB Share.cmd" to start sharing.' -ForegroundColor Green
}
catch {
    Write-Host ''
    $script:Failed = $true
    Write-Host "  SETUP FAILED: $($_.Exception.Message)" -ForegroundColor Red
}
if (-not [Console]::IsInputRedirected) { Write-Host ''; Write-Host 'Press any key to close...'; $null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown') }
# The GUI branches on this. Before, a failed Setup still exited 0.
exit $(if ($script:Failed) { 1 } else { 0 })
