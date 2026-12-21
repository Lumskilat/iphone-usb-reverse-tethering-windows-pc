# Build the glass WPF installer, USBShare-Setup.exe.
#
#   .\build-installer.ps1                 payload in .\payload, setup to <project>\dist
#   .\build-installer.ps1 -OutputDir 'D:\somewhere'
#
# Run build-release.ps1 -Payload first if payload\ is empty. This script reads
# payload.json rather than trusting file names, and it refuses a payload whose
# hashes do not match.
#
# Why two publishes. The app and the setup are both self-contained WPF single
# files from the same runtime, so almost every file inside USBShare.exe is
# already inside the setup, byte for byte. Carrying the whole payload would
# ship that runtime twice and land around 120 MB. Instead the first publish
# (setup without a payload) runs --make-payload, which compares its own bundle
# with the app's and writes a delta: the app's apphost, its own dll and bundle
# manifest, the three companion files, and a recipe naming the runtime entries
# to take from the setup itself at install time. The second publish embeds that
# delta. Nothing about this is taken on trust - --verify-payload then reassembles
# the app from the finished setup and checks every SHA-256 against payload.json,
# so a runtime that ever drifts fails the build here instead of failing on
# somebody else's PC.
param(
    [string]$OutputDir,
    [string]$PayloadDir,
    [switch]$KeepStaging
)

$ErrorActionPreference = 'Stop'
$packaging = $PSScriptRoot
$gui = Split-Path $packaging -Parent
$csproj = Join-Path $gui 'installer\UsbShareSetup\UsbShareSetup.csproj'
# Default output is <project>\dist; pass -OutputDir to send the finished
# files somewhere else (the author's own folder, a release staging dir...).
if (-not $OutputDir) { $OutputDir = Join-Path (Split-Path $gui -Parent) 'dist' }
if (-not $PayloadDir) { $PayloadDir = Join-Path $packaging 'payload' }

$manifestPath = Join-Path $PayloadDir 'payload.json'
if (-not (Test-Path $manifestPath)) {
    throw "No payload.json in $PayloadDir. Run .\build-release.ps1 -Payload first."
}
$manifest = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json
$version = $manifest.version
$payloadZip = Join-Path $PayloadDir $manifest.zip
if (-not (Test-Path $payloadZip)) { throw "Payload zip missing: $payloadZip" }
Write-Host "USB Share $version installer, payload $($manifest.zip) ($($manifest.selfTestChecks) app self-test checks)" -ForegroundColor Cyan

$staging = Join-Path $env:TEMP 'usbshare-installer'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $staging | Out-Null

function Publish([string]$label, [string]$dir, [string]$delta) {
    Write-Host "== Publish $label" -ForegroundColor Cyan
    $a = @('publish', $csproj, '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        "-p:SetupVersion=$version",
        '-p:DebugType=none', '-p:DebugSymbols=false',
        '--nologo', '-o', $dir)
    if ($delta) { $a += "-p:UsbSharePayload=$delta" }
    & dotnet @a | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish $label failed." }
    $extra = Get-ChildItem $dir | Where-Object { $_.Name -ne 'USBShare-Setup.exe' }
    if ($extra) { throw "Publish $label left files beside the exe: $($extra.Name -join ', ')" }
    return Join-Path $dir 'USBShare-Setup.exe'
}

function RunSetup([string]$exe, [string[]]$setupArgs, [string]$label, [string]$log) {
    # WinExe: PowerShell does not wait for it on a plain call, and paths with
    # spaces need their quotes inside the argument string.
    $p = Start-Process $exe -ArgumentList $setupArgs -Wait -PassThru -NoNewWindow
    if (Test-Path $log) { Get-Content $log | ForEach-Object { Write-Host "   $_" } }
    if ($p.ExitCode -ne 0) { throw "$label failed (exit $($p.ExitCode))." }
}

try {
    $bare = Publish 'setup without payload (to measure its own runtime)' (Join-Path $staging 'bare') $null

    $delta = Join-Path $staging 'payload-delta.zip'
    $deltaLog = Join-Path $staging 'make-payload.log'
    Write-Host '== Payload delta' -ForegroundColor Cyan
    RunSetup $bare @('--make-payload',
        ('--payload-zip="' + $payloadZip + '"'),
        ('--payload-json="' + $manifestPath + '"'),
        ('--out="' + $delta + '"'),
        ('/LOG="' + $deltaLog + '"')) 'make-payload' $deltaLog

    $final = Publish 'setup with payload' (Join-Path $staging 'final') $delta

    # Prove the finished exe, not the project: its self-test, then a full
    # reassembly of the app with every hash checked.
    Write-Host '== Self-test and payload verification' -ForegroundColor Cyan
    $selfLog = Join-Path $staging 'selftest.log'
    $p = Start-Process $final -ArgumentList '--selftest', ('/LOG="' + $selfLog + '"') -Wait -PassThru -NoNewWindow
    $passes = (Select-String -Path $selfLog -Pattern '^PASS').Count
    if ($p.ExitCode -ne 0) { Get-Content $selfLog; throw "Installer self-test failed." }
    Write-Host "   installer self-test: $passes checks passed" -ForegroundColor Green

    $verifyLog = Join-Path $staging 'verify.log'
    RunSetup $final @('--verify-payload', ('/LOG="' + $verifyLog + '"')) 'verify-payload' $verifyLog

    New-Item -ItemType Directory -Force $OutputDir | Out-Null
    $destination = Join-Path $OutputDir 'USBShare-Setup.exe'
    Copy-Item $final $destination -Force
    $i = Get-Item $destination
    Write-Host ("{0}  {1:N2} MB  {2} bytes  sha256 {3}" -f $i.Name, ($i.Length / 1MB), $i.Length,
        (Get-FileHash $i.FullName -Algorithm SHA256).Hash.ToLower()) -ForegroundColor Green
    Write-Host "Done: USB Share $version setup in $OutputDir" -ForegroundColor Green
}
finally {
    if (-not $KeepStaging -and (Test-Path $staging)) { Remove-Item $staging -Recurse -Force }
}
