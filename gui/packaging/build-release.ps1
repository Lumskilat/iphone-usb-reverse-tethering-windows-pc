# Build the USB Share release pieces: the portable exe, and the payload the
# installer carries.
#
#   .\build-release.ps1                    portable + payload zip (default)
#   .\build-release.ps1 -Portable          only the portable exe
#   .\build-release.ps1 -Payload           only the installer payload
#   .\build-release.ps1 -Payload -PayloadDir 'D:\somewhere\payload'
#   .\build-release.ps1 -Setup             portable + payload + glass WPF setup
#   .\build-release.ps1 -Inno              old 1.3.0 path: portable + Inno setup
#
# The default changed in 1.4.0. The setup is a glass WPF installer of its own
# (gui\installer\, built by build-installer.ps1), because Inno cannot do real
# acrylic. Without switches this script produces the two things every installer
# needs from the app side; -Setup also runs the installer build:
#
#   USBShare-Portable.exe        compressed single file, in <project>\dist
#   USBShare-<version>-payload.zip
#                                uncompressed self-contained exe plus LICENSE,
#                                THIRD_PARTY_NOTICES.md and README.md, with a
#                                payload.json beside the zip naming the version,
#                                every file, its size and its SHA-256
#
# The payload exe is deliberately not compressed inside itself. Whatever packs
# it does a better job on uncompressed input, and the installed app then starts
# without decompressing itself first. The zip is what keeps a 135 MB exe from
# sitting in the project: compressed it is around 55 MB, and it lives in
# packaging\payload\, which is git-ignored and holds one version at a time.
#
# Read packaging\INSTALLER-NOTES.md before building an installer from this. It
# names the files to install, every path the app creates, and the uninstall
# behaviour the old Inno script proved, so nobody has to guess any of it.
param(
    [string]$OutputDir,
    [string]$PayloadDir,
    [string]$InnoDir,
    [switch]$Portable,
    [switch]$Payload,
    [switch]$Inno,
    [switch]$Setup,
    [switch]$KeepStaging
)

$ErrorActionPreference = 'Stop'
$packaging = $PSScriptRoot
$gui = Split-Path $packaging -Parent
$projectRoot = Split-Path $gui -Parent
$csproj = Join-Path $gui 'src\UsbShare\UsbShare.csproj'
[xml]$xml = Get-Content $csproj
$version = ($xml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
# Defaults stay inside the project: finished files in <project>\dist, a
# portable Inno Setup in <project>\tools\inno-setup-6.7.4. Pass -OutputDir
# or -InnoDir to point either somewhere else.
if (-not $OutputDir) { $OutputDir = Join-Path $projectRoot 'dist' }
if (-not $InnoDir) { $InnoDir = Join-Path $projectRoot 'tools\inno-setup-6.7.4' }
if (-not $PayloadDir) { $PayloadDir = Join-Path $packaging 'payload' }

# No switch means both pieces. -Inno is the whole old run, setup included.
if (-not $Portable -and -not $Payload -and -not $Inno -and -not $Setup) { $Portable = $true; $Payload = $true }
if ($Inno) { $Portable = $true; $Payload = $true }
if ($Setup) { $Portable = $true; $Payload = $true }

$staging = Join-Path $env:TEMP 'usbshare-release'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $staging | Out-Null

function Publish([string]$label, [string]$dir, [bool]$compressed) {
    Write-Host "== Publish $label" -ForegroundColor Cyan
    $a = @('publish', $csproj, '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:UsbShareBundleEngine=true',
        '-p:DebugType=none', '-p:DebugSymbols=false',
        '--nologo', '-o', $dir)
    if ($compressed) { $a += '-p:EnableCompressionInSingleFile=true' }
    & dotnet @a | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish $label failed." }
    $extra = Get-ChildItem $dir | Where-Object { $_.Name -ne 'USBShare.exe' }
    if ($extra) { throw "Publish $label left files beside the exe: $($extra.Name -join ', ')" }
    return Join-Path $dir 'USBShare.exe'
}

function SelfTest([string]$exe, [string]$label) {
    $log = Join-Path $env:TEMP "usbshare-release-$label.log"
    # WinExe: PowerShell does not wait for it on a plain call.
    $p = Start-Process $exe -ArgumentList '--selftest', "--log=$log" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) { Get-Content $log; throw "Self-test $label failed (exit $($p.ExitCode))." }
    $passes = (Select-String -Path $log -Pattern '^PASS').Count
    Write-Host "   self-test $label : $passes checks passed" -ForegroundColor Green
    return $passes
}

function Report([string]$path) {
    $i = Get-Item $path
    Write-Host ("{0}  {1:N2} MB  {2} bytes  sha256 {3}" -f $i.Name, ($i.Length / 1MB), $i.Length,
        (Get-FileHash $i.FullName -Algorithm SHA256).Hash.ToLower()) -ForegroundColor Green
}

try {
    if ($Portable) {
        $portableExe = Publish 'portable (compressed single file)' (Join-Path $staging 'portable') $true
        New-Item -ItemType Directory -Force $OutputDir | Out-Null
        Copy-Item $portableExe (Join-Path $OutputDir 'USBShare-Portable.exe') -Force
        Copy-Item (Join-Path $packaging 'README-PAKET.md') (Join-Path $OutputDir 'README.md') -Force
        # Run it from where it will live, not from staging.
        SelfTest (Join-Path $OutputDir 'USBShare-Portable.exe') 'portable' | Out-Null
        Report (Join-Path $OutputDir 'USBShare-Portable.exe')
    }

    if ($Payload) {
        $payloadStage = Join-Path $staging 'payload'
        $payloadExe = Publish 'installer payload (uncompressed)' $payloadStage $false

        # What the installer carries beside the exe. The app never looks at
        # these; they are there for people, and for the license page. LICENSE
        # and the notices are also embedded in the exe, so an installed copy
        # keeps them even if somebody deletes the loose files.
        Copy-Item (Join-Path $projectRoot 'LICENSE') $payloadStage
        Copy-Item (Join-Path $projectRoot 'THIRD_PARTY_NOTICES.md') $payloadStage
        Copy-Item (Join-Path $packaging 'README-PAKET.md') (Join-Path $payloadStage 'README.md')

        # Prove the payload exe before it is zipped, while it is still a file
        # that can be run. A zip of an untested exe is just a smaller guess.
        $checks = SelfTest $payloadExe 'payload'

        # One version at a time. Old payload zips are 55 MB each and nothing
        # will ever install from them again.
        New-Item -ItemType Directory -Force $PayloadDir | Out-Null
        Get-ChildItem $PayloadDir -Filter 'USBShare-*-payload.zip' |
            Where-Object { $_.Name -ne "USBShare-$version-payload.zip" } |
            ForEach-Object { Write-Host "   removing old payload $($_.Name)"; Remove-Item $_.FullName -Force }

        $files = Get-ChildItem $payloadStage -File | Sort-Object Name | ForEach-Object {
            [ordered]@{
                name   = $_.Name
                bytes  = $_.Length
                sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
            }
        }
        $zip = Join-Path $PayloadDir "USBShare-$version-payload.zip"
        if (Test-Path $zip) { Remove-Item $zip -Force }
        Write-Host '== Compressing payload' -ForegroundColor Cyan
        Compress-Archive -Path "$payloadStage\*" -DestinationPath $zip -CompressionLevel Optimal

        # The installer build reads this instead of trusting file names. The
        # uncompressed size matters for its disk-space check, and the hashes
        # let it prove it embedded the exe this script tested.
        $manifest = [ordered]@{
            product          = 'USB Share'
            version          = $version
            architecture     = 'win-x64'
            built            = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
            publisher        = 'Lumskilat'
            supportUrl       = 'https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc'
            originalUrl      = 'https://github.com/0xaander/iphone-usb-reverse-tethering-windows'
            exe              = 'USBShare.exe'
            selfContained    = $true
            singleFile       = $true
            compressedInExe  = $false
            engineEmbedded   = $true
            selfTestChecks   = $checks
            uncompressedBytes = [long](($files | ForEach-Object { $_.bytes } | Measure-Object -Sum).Sum)
            zip              = Split-Path $zip -Leaf
            zipBytes         = (Get-Item $zip).Length
            zipSha256        = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
            files            = @($files)
        }
        $manifestPath = Join-Path $PayloadDir 'payload.json'
        $manifest | ConvertTo-Json -Depth 4 | Out-File $manifestPath -Encoding utf8
        Report $zip
        Write-Host "   payload.json: $manifestPath" -ForegroundColor Green
        Write-Host ("   uncompressed: {0:N2} MB in {1} files" -f
            ($manifest.uncompressedBytes / 1MB), $files.Count) -ForegroundColor Green
    }

    if ($Inno) {
        # The 1.3.0 installer, kept runnable so its behaviour stays checkable
        # while the glass one is built. USBShare.iss still carries the old
        # credit strings; INSTALLER-NOTES.md lists what has to change there if
        # anyone ships this path again.
        $iscc = Join-Path $InnoDir 'ISCC.exe'
        if (-not (Test-Path $iscc)) { throw "ISCC.exe not found in $InnoDir." }
        Write-Host '== Inno Setup (old path)' -ForegroundColor Cyan
        $out = Join-Path $staging 'out'
        & $iscc "/DVersion=$version" "/DSourceDir=$payloadStage" "/DOutputDir=$out" (Join-Path $packaging 'USBShare.iss') | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compile failed.' }
        Copy-Item (Join-Path $out 'USBShare-Setup.exe') (Join-Path $OutputDir 'USBShare-Setup.exe') -Force
        Report (Join-Path $OutputDir 'USBShare-Setup.exe')
    }

    if ($Setup) {
        # The glass installer. It reads payload.json, so it runs after the
        # payload above and proves its own reassembly before copying anything.
        & (Join-Path $packaging 'build-installer.ps1') -OutputDir $OutputDir -PayloadDir $PayloadDir
    }

    Write-Host "Done: USB Share $version" -ForegroundColor Green
}
finally {
    if (-not $KeepStaging -and (Test-Path $staging)) { Remove-Item $staging -Recurse -Force }
}
