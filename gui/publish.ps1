# Bikin .exe yang bisa dikirim ke orang lain.
# Build dari script ini tidak membawa engine, jadi USBShare.exe-nya harus
# tinggal di folder project atau di bawahnya. Versi portable dan setup yang
# mandiri dibuat packaging\build-release.ps1, bukan dari sini.
#   .\publish.ps1                    satu file .exe mandiri (default, paling aman dikirim)
#   .\publish.ps1 -Mode Kecil        .exe kecil, tapi PC tujuan wajib punya .NET Desktop Runtime
#   .\publish.ps1 -Mode Keduanya     dua-duanya, sekalian dibandingkan ukurannya
#   .\publish.ps1 -Zip               tambahkan zip siap kirim
param(
    [ValidateSet("Mandiri", "Kecil", "Keduanya")] [string]$Mode = "Mandiri",
    [switch]$Zip,
    [switch]$Kompresi
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Get-ChildItem (Join-Path $root "src") -Recurse -Filter *.csproj | Select-Object -First 1
if (-not $project) { throw "Tidak ada .csproj di src\" }
# AssemblyName di csproj USBShare, jadi exe-nya bukan nama file project.
$nama = "USBShare"
[xml]$csproj = Get-Content $project.FullName
$versi = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if (-not $versi) { $versi = "0.1.0" }

function Terbitkan([string]$label, [string]$folder, [bool]$mandiri) {
    $tujuan = Join-Path $root "dist\$folder"
    if (Test-Path $tujuan) { Remove-Item $tujuan -Recurse -Force }
    Write-Host "== Publish $label -> dist\$folder" -ForegroundColor Cyan
    $sw = [Diagnostics.Stopwatch]::StartNew()

    $argumen = @(
        "publish", $project.FullName, "-c", "Release", "-r", "win-x64",
        "--self-contained", $mandiri.ToString().ToLower(),
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:DebugType=none", "-p:DebugSymbols=false",
        "--nologo", "-o", $tujuan
    )
    if ($Kompresi -and $mandiri) { $argumen += "-p:EnableCompressionInSingleFile=true" }

    # Out-Host wajib: di PowerShell semua output fungsi ikut jadi nilai
    # baliknya, jadi tanpa ini log dotnet mencemari path yang dikembalikan.
    & dotnet @argumen | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish $label gagal." }
    $sw.Stop()

    $exe = Join-Path $tujuan "$nama.exe"
    if (-not (Test-Path $exe)) { throw "Publish selesai tapi $exe tidak ada." }
    $sisa = Get-ChildItem $tujuan | Where-Object { $_.Name -ne "$nama.exe" }
    if ($sisa) { Write-Host "   Catatan, file lain di folder: $($sisa.Name -join ', ')" -ForegroundColor Yellow }

    # Bukti, bukan harapan: jalankan .exe hasil publish dalam mode self-test.
    $log = Join-Path $env:TEMP "usbshare-publish-selftest.log"
    $p = Start-Process $exe -ArgumentList "--selftest", "--log=$log" -Wait -PassThru -NoNewWindow
    $ukuran = [math]::Round((Get-Item $exe).Length / 1MB, 2)
    if ($p.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log }
        throw "Self-test $label gagal (exit $($p.ExitCode))."
    }
    Write-Host ("   {0}  {1} MB  {2} detik  self-test LULUS" -f $exe, $ukuran, [math]::Round($sw.Elapsed.TotalSeconds, 1)) -ForegroundColor Green
    return $tujuan
}

$hasil = @()
if ($Mode -in "Mandiri", "Keduanya") { $hasil += Terbitkan "mandiri (self-contained)" "$nama-$versi-win-x64" $true }
if ($Mode -in "Kecil", "Keduanya")   { $hasil += Terbitkan "kecil (framework-dependent)" "$nama-$versi-win-x64-kecil" $false }

if ($Zip) {
    foreach ($folder in $hasil) {
        $zipPath = "$folder.zip"
        if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
        Compress-Archive -Path "$folder\*" -DestinationPath $zipPath
        Write-Host ("Zip: {0}  {1} MB" -f $zipPath, [math]::Round((Get-Item $zipPath).Length / 1MB, 2)) -ForegroundColor Green
    }
}
