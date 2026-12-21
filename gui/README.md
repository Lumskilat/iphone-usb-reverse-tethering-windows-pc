# USB Share — GUI

Aplikasi Windows 11 tema glass untuk reverse tethering iPhone lewat USB.
Dia menjaga sesi tetap hidup, menunjukkan lalu lintasnya, dan mencatat
semuanya. Urutan mode switch, registry usbccgp, dan ICS tetap dikerjakan
`USB-Share.ps1` di folder induknya; GUI ini tidak menulis ulang satu langkah
pun dari sana.

GUI ini bagian dari fork Lumskilat, dan inti teknik yang dia jaga bukan
karyanya. Mode switch CDC-NCM, pengaturan usbccgp, ICS, dan urutan langkahnya
adalah kerja penulis proyek aslinya, yang sekarang memakai nama
[0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows)
dan dulu menerbitkannya sebagai Baksa (0xbaksa). Fork-nya sendiri ada di
[Lumskilat/iphone-usb-reverse-tethering-windows-pc](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc).
Di bawah keduanya ada riset
[Synacktiv](https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack)
yang membongkar mode switch-nya, dan driver filter
[libusb-win32](https://github.com/mcuee/libusb-win32). Baris kaki jendelanya
menyebut kedua penulisnya, dan tombol Tentang membuka kredit lengkapnya di
kedua bahasa; `Core/Credits.cs` sumber tunggal tautan dan baris lisensinya.

Alasan GUI ini ada: versi konsol lama menyatakan putus pada satu pemeriksaan
gagal, lalu mematikan ICS dan menunggu kabel dicabut sungguhan. Satu probe
yang kebetulan lambat sudah cukup untuk mematikan sesi yang sebenarnya sehat.

## Menjalankannya

Taruh `USBShare.exe` di folder project, di samping `USB-Share.ps1`, atau
paling jauh lima folder di bawahnya. Buka, setujui permintaan Windows sekali,
tekan **Mulai**, lalu colok iPhone-nya. Permintaan administrator hanya muncul
sekali per buka aplikasi, termasuk untuk sambung ulang berikutnya, karena
engine mewarisi token GUI.

Setup sekali jalan tetap perlu kalau belum pernah: tombol **Jalankan Setup**
membuka `Setup.ps1` di jendela PowerShell administrator yang terlihat, karena
memasang driver adalah hal yang layak dibaca sendiri, bukan disembunyikan di
belakang log.

## Bagaimana sesi dijaga

Watchdog memeriksa keadaan tiap tiga detik dan menuntut bukti berulang
sebelum mengakui putus: tiga pemeriksaan buruk berturut-turut **dan**
sekurang-kurangnya delapan detik sejak yang pertama. Satu pemeriksaan sehat
membatalkan semuanya, dan gangguan sesaat itu hanya jadi satu baris log.

Sebab menentukan obatnya, jadi sebabnya dibedakan:

| Sebab | Yang dilakukan |
|---|---|
| iPhone dicabut | menunggu kabel kembali, ICS dibiarkan |
| Adapter hilang, iPhone masih ada (reset iOS) | urutan penuh engine |
| Adapter muncul lagi dengan GUID atau nama baru | ICS dipasang ulang saja |
| Adapter ada tapi tidak aktif | urutan penuh |
| Hanya ICS yang lepas | ICS saja |
| PC kehilangan internetnya | diam menunggu, lalu ICS ulang saat kembali |
| iPhone lama tidak dapat DHCP (90 detik) | ICS ulang |

Kegagalan membuat jeda, bukan penyerahan: 5, 10, 20, 40, lalu 60 detik dan
berhenti naik di situ. Selama iPhone tercolok, aplikasi tetap mencoba.
Sambung ulang otomatis bisa dimatikan di pengaturan; kalau mati, putusnya
hanya dilaporkan.

## Isinya

- Keadaan besar yang terbaca dari seberang meja, dengan sebab dan tahapnya.
- Unduh dan unggah iPhone sekarang, grafik dua menit terakhir, total sesi,
  puncak, dan hitungan sambung ulang. Counter dibaca GUI sendiri tiap detik;
  adapter yang lahir ulang atau berganti GUID tidak membuat lonjakan palsu.
- Daftar setup dari probe, rincian sambungan, dan pengaturan: bahasa
  Indonesia atau Inggris yang berganti saat aplikasi jalan, tema kaca gelap
  atau terang, sambung ulang otomatis, dan mulai saat aplikasi dibuka.
- Log live berwarna per tingkat dengan gulir otomatis yang bisa dijeda, salin,
  ekspor, dan bersihkan. File log per hari ada di
  `%LOCALAPPDATA%\UsbShare\logs`, disimpan 14 hari.
- Tombol **Diagnostik** menjalankan probe penuh, dan **Salin laporan**
  menyalin versi, probe terakhir, dan 100 baris log terakhir supaya gampang
  dikirim balik.

Bahasa awalnya Indonesia. Baris log teknis dari engine tetap apa adanya,
supaya laporan diagnostik bisa dicocokkan dengan yang dilihat orang lain.

## Membangun

```powershell
.\build.ps1                  # build Debug, lalu self-test
.\screenshot.ps1             # demo: ID gelap, EN gelap, ID terang
.\publish.ps1                # satu .exe mandiri di dist\
.\publish.ps1 -Mode Keduanya # mandiri dan kecil, dibandingkan
```

Tidak ada paket NuGet sama sekali. Grafiknya digambar sendiri, dan aplikasi
ini tidak menyimpan data, jadi SQLite dari kit glass tidak ikut.

Mode baris perintah:

```powershell
USBShare.exe --demo                                    # data contoh, tanpa engine
USBShare.exe --selftest                                # simulasi watchdog dan sisanya
USBShare.exe --demo --lang=en --theme=gelap --screenshot=keluar.png
```

Self-test juga menjaga kreditnya: baris hak cipta asli persis seperti aslinya, tautan dialog menunjuk repo yang benar, LICENSE dan notices yang tertanam memuat kedua penulisnya, dan baris kaki kredit tidak membuat ukuran normal bergulir. Selain itu dia memainkan gangguan sesaat, reset iOS, cabutan, adapter berganti
GUID, ICS lepas, Wi-Fi hilang, lease yang tak kunjung datang, dan backoff
sampai mentok, ditambah parser engine, statistik, kelengkapan bahasa, kontras
tema, dan tata letak XAML. Dia tidak membuktikan engine sungguhan, driver,
atau blur akriliknya; itu perlu iPhone dan layar.

## Tata letak

```
src\UsbShare\
  Core\WatchdogMachine.cs   keputusan sesi, murni dan bisa disimulasikan
  Core\StatsTracker.cs      counter jadi kecepatan, total, dan grafik
  Core\EngineClient.cs      satu-satunya tempat GUI menyentuh PowerShell
  Core\EngineProtocol.cs    parser baris EVENT dan JSON
  Core\Loc.cs               kamus Indonesia dan Inggris
  Controls\TrafficGraph.cs  grafik dua arah yang digambar sendiri
  ViewModels\               orkestrasi: jam probe, operasi, log, demo
  GlassBackdrop.cs          akrilik DWM dari kit glass
```
