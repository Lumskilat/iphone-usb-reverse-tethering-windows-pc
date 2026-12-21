# USB Share 1.5.0

Internet PC ini, dibagi ke iPhone lewat kabel USB. Ini reverse tethering:
kebalikan dari hotspot iPhone yang biasanya. PC yang punya internet, iPhone
yang menumpang.

## Yang berubah di 1.5.0

Jendelanya sekarang bergerak, dan hanya saat kamu menyuruhnya. Next dan Back
di setup serta uninstaller bergeser 270 ms dengan arah yang benar, ganti
bahasa 260 ms dengan teks diganti saat tidak terlihat, jendela menutup
170 ms, minimize 180 ms dan kembali 220 ms, dan hover, tombol yang ditekan,
serta bilah kemajuan semuanya halus. Aplikasi utamanya dan dialog Tentang
memakai file gerakan yang sama persis, jadi tidak ada dua rasa yang berbeda.
Tidak ada animasi dekoratif yang jalan sendiri: jendela yang diam tetap
benar-benar diam, dan klik cepat beruntun menyelesaikan transisi lama
seketika, bukan menumpuknya.

Pengaturan Windows tetap menang. Animasi mati, transparansi mati, atau high
contrast menyala berarti semuanya seketika tanpa keadaan tengah, dan aplikasi
ini tidak mengubah pengaturan PC siapa pun untuk itu. Pengaman tutupnya juga
diperkuat di tempat yang sama: selama instalasi berjalan, tombol tutup,
Alt+F4, dan klik kanan taskbar sama-sama ditolak, jadi animasi tutup bukan
jalan memotong pemasangan.

Engine-nya tidak disentuh. Urutan mode switch, ICS, watchdog, dan driver-nya
persis 1.4.0, jadi kalau 1.4.0 jalan di PC-mu, yang ini menyambung dengan cara
yang sama; bedanya hanya bagaimana jendelanya bergerak.

## Yang berubah di 1.4.0

Kreditnya dibetulkan, dan sekarang kelihatan. Penulis proyek aslinya sudah
ganti nama jadi 0xaander, sementara paket ini masih menyebut nama lamanya saja
dan jendela aplikasinya tidak menyebut siapa pun. Sekarang baris kaki jendela
menyebut kedua penulisnya, tombol **Tentang** membuka kredit lengkapnya dalam
Bahasa Indonesia atau Inggris dengan tautan yang bisa diklik, dan README serta
notices-nya mengatakan hal yang sama. Baris hak cipta asli di `LICENSE` tetap
persis seperti aslinya, dengan baris modifikasi fork ini di bawahnya.

Tidak ada yang berubah di engine-nya. Urutan mode switch, ICS, watchdog, dan
driver-nya persis 1.3.0, jadi kalau 1.3.0 jalan di PC-mu, yang ini berperilaku
sama; bedanya hanya siapa yang disebut dan di mana.

Setup-nya juga baru di 1.4.0. Installer Inno sampai 1.3.0 tidak bisa akrilik
asli, jadi wizard-nya selalu terlihat seperti tamu di PC yang sama dengan
aplikasinya. Sekarang `USBShare-Setup.exe` adalah installer WPF buatan sendiri
dari kit glass yang sama persis: blur DWM sungguhan, gelap atau terang
mengikuti Windows, Bahasa Indonesia dan Inggris yang bisa diganti di halaman
mana pun, dan halaman lisensi yang menyebut siapa membuat apa dalam bahasa
manusia — proyek asli 0xaander, versi PC ini fork Lumskilat, lengkap dengan
tautan kedua repo — sebelum teks MIT penuhnya. Uninstaller-nya exe yang sama
dengan mode `--uninstall`, jadi wajah dan bahasanya ikut. Harganya ukuran:
setup mandiri WPF itu sekitar 67 MB dan folder terpasang sekitar 202 MB,
karena uninstaller-nya juga aplikasi mandiri. Perilaku bersihnya tidak
berubah, dan dia dibuktikan ulang dengan uji pasang-upgrade-copot penuh,
bukan diwarisi dari bukti Inno.

## Yang berubah di 1.3.0

Menyambung dan berhenti sekarang lebih cepat, tanpa mengubah urutan mode
switch atau watchdog-nya. Helper mode iPhone tidak lagi dibulatkan ke satu
detik oleh cara lama menunggu prosesnya (terukur 1.015 ms menjadi sekitar
90 ms per panggilan), probe awal turun dari 2.241 ms menjadi 1.658 ms, dan
tidur tetap di tengah urutan diganti menunggu kondisinya benar-benar
terpenuhi, jadi PC yang cepat tidak lagi membayar jeda yang dibuat untuk PC
yang lambat. Probe konfirmasinya juga datang dari proses yang sama, bukan
proses baru.

Selama menyambung, jendelanya menyebut tahap yang sedang berjalan dalam
Bahasa Indonesia atau Inggris, mengikuti bahasa yang kamu pilih. Log-nya
mencatat waktu tiap tahap plus totalnya, jadi kalau suatu hari sambunganmu
terasa lambat, log itu menyebut tahap mana yang memakan waktunya, bukan
sekadar "lambat". Angka di atas diukur di PC pembuatnya tanpa iPhone
tercolok; waktu sambungan sungguhan tetap bergantung pada iPhone, kabel,
dan berbagi internet Windows.

Ada dua file, dan keduanya aplikasi yang sama persis.

| | USBShare-Portable.exe | USBShare-Setup.exe |
|---|---|---|
| Cara pakai | Klik, langsung jalan. Tidak memasang apa pun | Pasang sekali ke Program Files, lalu buka dari Start Menu |
| Shortcut | Tidak ada | Start Menu, desktop kalau kamu centang |
| Uninstall | Hapus file-nya, plus folder data di bawah | Dari Settings atau Control Panel, dan bersih |
| Cocok untuk | Coba dulu, flashdisk, PC orang | PC sendiri yang dipakai terus |

Keduanya mandiri. .NET, WPF, engine PowerShell, dan file driver iPhone
semuanya sudah ada di dalam .exe-nya, jadi PC tujuan tidak perlu .NET, tidak
perlu Python, dan tidak perlu internet untuk memasang driver-nya. Yang tetap
dibutuhkan: Windows 10 atau 11 64-bit, hak administrator, dan iPhone dengan
kabel data.

## PC baru, langkahnya

1. Colok iPhone-nya dengan kabel data. Buka kunci sekali kalau sudah lama
   terkunci.
2. Buka USB Share. Windows akan meminta persetujuan administrator, sekali per
   buka aplikasi. Itu perlu karena mode USB iPhone dan berbagi internet
   sama-sama mengubah driver dan pengaturan jaringan.
3. Panel kanan akan bilang PC ini belum siap. Tekan **Install driver**, baca
   konfirmasinya, lalu setujui. Driver filter libusb dipasang untuk iPhone ini
   saja, plus dua pengaturan usbccgp, lalu iPhone diverifikasi bisa dijangkau.
   Kemajuannya tampil di log. Ini sekali saja per PC, dan tidak ada yang
   diunduh.
4. Tekan Mulai. Kalau iPhone-nya reset USB di tengah jalan, watchdog-nya
   menyambung ulang sendiri tanpa kamu mencabut kabel.

Installer sengaja tidak memasang driver. Filter-nya menuntut iPhone tercolok,
jadi installer yang gagal karena iPhone tidak ada adalah installer buruk.
Halaman terakhirnya menawarkan membuka aplikasinya, dan tombol di dalam
aplikasi yang mengerjakan driver-nya.

Satu hal yang layak diketahui sebelum memasang driver: impor foto lewat kabel
berhenti berfungsi selama filter libusb terpasang, karena filter Apple-nya
dilepas. Tombol Uninstall driver di aplikasi mengembalikannya.

## SmartScreen akan memperingatkan

File ini diterbitkan oleh Lumskilat
(https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc), tapi
tidak punya tanda tangan digital, jadi di PC lain Windows mungkin
menampilkan "Windows protected your PC". Nama penerbit di metadata tidak
sama dengan tanda tangan, dan SmartScreen hanya memercayai yang kedua.
Itu bukan berarti aplikasinya berbahaya; Windows hanya belum mengenal
penerbitnya. Tekan **More info**, lalu
**Run anyway**. Jangan mematikan SmartScreen atau antivirus untuk ini, tidak
perlu.

## Uninstall, dan apa saja yang hilang

Uninstall dari Settings atau Control Panel menghapus semuanya, bukan hanya
yang installer pasang:

- Folder aplikasi di Program Files, termasuk file apa pun yang tertinggal di
  dalamnya
- Shortcut Start Menu, dan shortcut desktop kalau dulu dibuat
- Entri uninstall di registry, jadi namanya hilang dari daftar aplikasi
- Data yang aplikasi buat sendiri selama dipakai: engine yang dikeluarkan,
  log, dan pengaturan di `%LOCALAPPDATA%\UsbShare`, untuk semua profil yang
  pernah membukanya
- Sisa kerja di Temp, termasuk ekstraksi .NET dan file mode sementara

Kalau aplikasinya sedang jalan, uninstaller menutupnya dulu, sopan dulu lalu
paksa kalau dia tidak mau pergi. Aplikasi ini tidak pernah menulis registry
atau folder Roaming, jadi tidak ada yang perlu diburu di sana.

Driver adalah satu-satunya yang ditanyakan, bukan diputuskan diam-diam.
Uninstall biasa akan bertanya apakah driver filter libusb sekalian dicopot,
dengan akibatnya disebut singkat. Kalau ya, `Uninstall.ps1` dijalankan:
berbagi internet dimatikan, filter libusb dicabut, filter Apple dikembalikan,
lalu layanan dan file driver dibuang. Kalau tidak, USB Share tetap terhapus
bersih, tapi driver-nya tertinggal. Uninstall senyap tidak mencopot driver
kecuali diberi `/REMOVEDRIVER=1`.

Versi portable tidak punya uninstaller. Hapus .exe-nya, lalu hapus
`%LOCALAPPDATA%\UsbShare` kalau mau bersih sampai ke datanya. Driver-nya
dicopot dari tombol Uninstall driver di dalam aplikasi, jadi lakukan itu
sebelum .exe-nya dibuang.

## Pasang dan copot lewat script

Setup dan uninstaller menerima flag senyap gaya Inno, supaya script lama
tidak patah. Yang didukung persis:

```powershell
# Pasang senyap; /DIR dan shortcut-nya opsional
USBShare-Setup.exe /VERYSILENT /DIR="C:\Program Files\USB Share" /TASKS=desktopicon /LANG=id /LOG="C:\Temp\setup.log"

# Copot senyap, persis seperti QuietUninstallString di registry
"C:\Program Files\USB Share\USBShare-Uninstall.exe" --uninstall /VERYSILENT /SUPPRESSMSGBOXES
```

- `/S`, `/SILENT`, dan `/VERYSILENT` sama-sama senyap penuh: tanpa jendela,
  tanpa kotak pesan, termasuk kalau driver gagal dicopot. Log-nya yang bicara.
- `/DIR="..."` memilih folder, `/TASKS=desktopicon` menyalakan shortcut
  desktop bersama, `/STARTMENU=0` mematikan Start Menu, `/NOICONS`
  mematikan keduanya, `/LANG=id|en` dan `/LOG="..."` sesuai namanya.
- Uninstall senyap tidak menyentuh driver kecuali diberi `/REMOVEDRIVER=1`
  persis. Nilai lain, termasuk `true`, tidak terbaca sebagai persetujuan.
- Kode keluarnya 0 berhasil, 1 gagal, 2 dibatalkan atau permintaan
  administrator ditolak. Satu catatan jujur: perintah uninstall kembali
  sebelum kerjanya selesai, karena uninstaller harus menyalin dirinya ke
  Temp dan pergi dari folder yang akan dihapus — persis seperti Inno dulu.
  Baris terakhir log-nya yang menandai selesai.
- Upgrade di atas instalasi lama, termasuk 1.2.0/1.3.0 dari Inno, memakai
  kunci registry yang sama, jadi daftar aplikasi tidak pernah menampilkan
  dua "USB Share". Pengaturan dan log tetap di tempatnya.

## Yang belum teruji

Jujur saja, karena ini penting. Paket 1.5.0 ini dibangun dan diuji tanpa
iPhone tercolok. Yang sudah dibuktikan: portable-nya jalan mandiri dari
data kosong dan memakai engine bawaannya sendiri, engine yang rusak ditulis
ulang, kredit dan lisensi yang tertanam benar, dan seluruh self-test lulus.
Installer glass 1.5.0 dibuktikan dengan uji penuh di PC pembuatnya: pasang
senyap ke folder uji di Program Files dengan shortcut desktop, hash tiap file
cocok dengan payload, aplikasi dijalankan sampai data dan engine-nya ada,
file buatan sendiri diselipkan ke folder aplikasi, lalu uninstall dari
`QuietUninstallString` registry yang menghapus folder
aplikasi, kedua shortcut, registry 64 dan 32 bit, data semua profil, sisa
Temp, dan salinan Temp uninstaller itu sendiri. Layanan dan file driver
sama sebelum dan sesudah, karena uji itu memang tidak boleh menyentuhnya. Yang belum dibuktikan di paket ini adalah bagian yang butuh
perangkat sungguhan: GET_MODE lewat filter, pemasangan driver dari bundel di
PC baru, pencopotan driver oleh uninstaller, dan sesi tethering dari .exe
portable. Urutan mode switch, ICS, dan watchdog-nya sendiri tidak
berubah dari versi yang sudah jalan di perangkat sungguhan; yang berubah
di 1.3.0 adalah cara menunggu di sela-sela urutan itu, dan 1.4.0 serta 1.5.0 tidak
menyentuh engine sama sekali. Itu tetap bukan
sama dengan sudah dicoba di perangkat. Di PC tempat paket ini diuji,
layanan libusb-nya bahkan tidak ada, jadi di PC seperti itu tombol
**Install driver** mungkin perlu ditekan dulu sebelum sambungan pertama,
persis seperti PC baru.

Kalau sesuatu gagal di PC baru, tombol Salin laporan di aplikasi menyalin
status probe dan log terakhir. Itu yang paling berguna untuk dikirim.

## Kredit dan lisensi

USB Share bukan karya satu orang.

**Proyek asli — 0xaander.**
[0xaander/iphone-usb-reverse-tethering-windows](https://github.com/0xaander/iphone-usb-reverse-tethering-windows),
karya penulis yang sekarang memakai nama 0xaander dan dulu menerbitkannya
sebagai Baksa (0xbaksa). Inti tekniknya kerja dia: mode switch CDC-NCM yang
membuat iPhone tampil sebagai adapter USB Ethernet, pengaturan usbccgp yang
membawa fungsi NCM itu ke driver Windows, ICS, dan urutan langkah yang benar.
Tanpa itu tidak ada yang bisa dibungkus jendela.

**Versi PC ini — fork Lumskilat.**
[Lumskilat/iphone-usb-reverse-tethering-windows-pc](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc).
Tambahannya: internet dari LAN dan adapter Wi-Fi USB, bukan hanya Wi-Fi bawaan
laptop; GUI glass ini dengan watchdog yang menyambung ulang sendiri, statistik,
dan log; helper mode iPhone native, jadi Python tidak perlu lagi; dan paket
portable serta setup yang mandiri. Paket ini diterbitkan oleh Lumskilat, dan
repo fork itu tempat info dan dukungannya.

**Synacktiv, Florian Le Minoux** —
[*iOS: a journey in the USB networking stack*](https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack)
(2024), riset yang membongkar mode switch, konfigurasi CDC-NCM, dan perilaku
dua interface di iOS 16/17. Proyek asli dan fork ini sama-sama berdiri di atas
artikel itu.

USB Share berlisensi MIT, dan `LICENSE` memuat kedua barisnya:

```
Copyright (c) 2026 Baksa (0xbaksa)
Copyright (c) 2026 Lumskilat (modifications)
```

Baris pertama tetap persis seperti aslinya. Penulisnya ganti nama jadi 0xaander,
dan fork tidak berhak menulis ulang baris hak cipta orang lain gara-gara itu;
di tempat manusia membaca, seperti halaman ini dan dialog Tentang di aplikasi,
kedua namanya disebut supaya proyek aslinya bisa ditemukan.

libusb-win32 1.4.0.2 (Stephan Meyer, Travis Robinson, Peter Dons Tychsen,
dan kawan-kawan) dibawa tanpa diubah: library dan installer-nya LGPL v3,
driver kernel-nya GPL v3. Teks lisensi, daftar penulis, dan source resmi
untuk rilis persis itu ikut di dalam aplikasi, di samping engine yang
dikeluarkan ke `%LOCALAPPDATA%\UsbShare\engine\1.5.0\libusb-win32\`.
Rinciannya di `THIRD_PARTY_NOTICES.md`.

Installer sampai 1.3.0 dibuat Inno Setup 6.7.4, dengan teks wizard Bahasa
Indonesia terjemahan MozaikTM dari repositori resmi jrsoftware/issrc, dan
`USBShare.iss` masih disimpan supaya perilaku bersihnya tetap bisa diperiksa.
Installer sejak 1.4.0 adalah WPF buatan sendiri di `gui\installer\`, tanpa paket
NuGet: tema glass, akrilik DWM, kredit, dan kamus bahasanya ditautkan dari
project aplikasi, bukan disalin. Dia tidak membawa runtime .NET dua kali —
380 file runtime di dalam aplikasi identik dengan yang sudah ada di setup,
jadi payload-nya hanya bagian yang benar-benar milik aplikasi plus resep
rakitannya, dan SHA-256 hasil rakitan dicocokkan dengan payload yang diuji
sebelum apa pun disebut terpasang.
