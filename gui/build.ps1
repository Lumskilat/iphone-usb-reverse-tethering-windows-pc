# Build + self-test. Pakai ini tiap selesai mengubah kode.
#   .\build.ps1              build Debug lalu jalankan self-test
#   .\build.ps1 -Run         build, self-test, lalu buka aplikasinya
param([switch]$Run, [string]$Configuration = "Debug")

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Get-ChildItem (Join-Path $root "src") -Recurse -Filter *.csproj | Select-Object -First 1
if (-not $project) { throw "Tidak ada .csproj di src\" }

Write-Host "== Build $($project.Name) ($Configuration)" -ForegroundColor Cyan
dotnet build $project.FullName -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw "Build gagal." }

$exe = Get-ChildItem (Join-Path $project.DirectoryName "bin\$Configuration") -Recurse -Filter *.exe |
       Where-Object { $_.Name -notmatch 'apphost' } | Select-Object -First 1
if (-not $exe) { throw "Build lulus tapi .exe tidak ketemu." }

Write-Host "== Self-test $($exe.Name)" -ForegroundColor Cyan
$log = Join-Path $env:TEMP "usbshare-selftest.log"
# Aplikasi WPF itu WinExe: PowerShell tidak menunggunya dan $LASTEXITCODE
# tidak terisi kalau dipanggil biasa. Start-Process -Wait -PassThru wajib.
$p = Start-Process $exe.FullName -ArgumentList "--selftest", "--log=$log" -Wait -PassThru -NoNewWindow
# Aplikasi sudah mencetak ke console lewat AttachConsole; log cuma
# ditampilkan kalau gagal, supaya hasilnya tidak dobel.
if ($p.ExitCode -ne 0) { if (Test-Path $log) { Get-Content $log }; throw "Self-test gagal (exit $($p.ExitCode))." }

Write-Host "Beres: $($exe.FullName)" -ForegroundColor Green
if ($Run) { Start-Process $exe.FullName }
