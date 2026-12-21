# Render jendela utama jadi PNG dalam mode demo, tanpa membukanya dan tanpa
# menyentuh engine. Keadaan "awal" wajib ikut: itu keadaan aplikasi baru
# dibuka, dengan nama perangkat sungguhan yang panjang dan separuh baris
# masih kosong. Demo terhubung saja pernah membuat bug tata letak lolos
# sampai ke layar user, karena nama contohnya pendek.
#
# Ingat batasnya: wallpaper di gambar itu buatan. Di layar sungguhan yang
# diburamkan Windows adalah wallpaper user sendiri.
#
#   .\screenshot.ps1
#   .\screenshot.ps1 -Lebar 880 -Tinggi 620     cek ukuran minimum juga
param([int]$Lebar = 1120, [int]$Tinggi = 780)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$exe = Get-ChildItem (Join-Path $root "src") -Recurse -Filter USBShare.exe |
       Where-Object { $_.FullName -match 'bin\\Debug' } | Select-Object -First 1
if (-not $exe) { throw "Belum ada build Debug. Jalankan .\build.ps1 dulu." }

$daftar = @(
    @{ Nama = "id-gelap";        Bahasa = "id"; Tema = "gelap";  Keadaan = "terhubung" },
    @{ Nama = "en-terang-awal";  Bahasa = "en"; Tema = "terang"; Keadaan = "awal" },
    @{ Nama = "id-terang-awal";  Bahasa = "id"; Tema = "terang"; Keadaan = "awal" },
    @{ Nama = "en-gelap";        Bahasa = "en"; Tema = "gelap";  Keadaan = "terhubung" }
)
foreach ($item in $daftar) {
    $tujuan = Join-Path $root "screenshot-$($item.Nama).png"
    # Path project bisa punya spasi, jadi argumennya WAJIB dibungkus tanda
    # kutip. Tanpa itu aplikasi menerima separuh path saja dan diam-diam
    # menulis file di tempat yang salah (kejadian beneran saat kit diuji).
    $p = Start-Process $exe.FullName -Wait -PassThru -NoNewWindow -ArgumentList @(
        "--demo", "--lang=$($item.Bahasa)", "--theme=$($item.Tema)",
        "--state=$($item.Keadaan)",
        ('--screenshot="' + $tujuan + '"'), "--width=$Lebar", "--height=$Tinggi")
    if ($p.ExitCode -ne 0) {
        if (Test-Path "$tujuan.error.txt") { Get-Content "$tujuan.error.txt" }
        throw "Screenshot $($item.Nama) gagal (exit $($p.ExitCode))."
    }
    Write-Host ("Screenshot {0}: {1}  {2} KB" -f $item.Nama, $tujuan,
        [math]::Round((Get-Item $tujuan).Length/1KB)) -ForegroundColor Green
}
