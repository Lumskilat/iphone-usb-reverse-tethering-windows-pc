# Catatan untuk installer glass (tahap 2)

Ditulis 2026-12-21 saat 1.4.0, sesudah kreditnya dibetulkan dan payload-nya
disiapkan. Tujuannya sederhana: yang membangun installer tidak perlu menebak
satu path pun. Semua yang di bawah ini dibaca dari kode aplikasi dan dari
`USBShare.iss`, bukan diingat-ingat, dan yang mana yang sudah dibuktikan uji
disebut apa adanya.

## Payload-nya di mana

```
gui\packaging\payload\USBShare-1.4.0-payload.zip
gui\packaging\payload\payload.json
```

`payload.json` menyebut versi, tiap file beserta ukuran dan SHA-256-nya, ukuran
total tak terkompresi untuk cek ruang disk, dan berapa cek self-test yang lulus
pada exe persis itu sebelum dia di-zip. Baca file itu, jangan percaya nama file.

Isi zip-nya empat file, dan itu saja yang dipasang installer:

| File | Apa itu |
|---|---|
| `USBShare.exe` | Aplikasi mandiri win-x64 satu file, **tidak** dikompresi di dalam dirinya. .NET, WPF, engine PowerShell, paket driver amd64, source libusb-win32, LICENSE, dan notices semuanya sudah di dalamnya |
| `LICENSE` | MIT, dua baris hak cipta. Ini juga halaman lisensi installer |
| `THIRD_PARTY_NOTICES.md` | Siapa membuat apa, plus lisensi libusb-win32 |
| `README.md` | Salinan `README-PAKET.md`, Bahasa Indonesia |

Aplikasi tidak pernah melirik tiga file terakhir; mereka ada untuk manusia.
Jadi installer boleh memasangnya di folder aplikasi seperti Inno dulu, dan
kalau orang menghapusnya aplikasi tetap membawa lisensinya sendiri.

Exe payload sengaja tidak dikompresi di dalam dirinya, beda dengan portable.
Apa pun yang mengepaknya bekerja lebih baik pada masukan tak terkompresi, dan
aplikasi terpasang lalu mulai tanpa mendekompresi dirinya dulu. Zip-nya yang
menjaga exe 135 MB tidak tinggal di project; folder `payload\` di-gitignore dan
hanya memuat satu versi, karena script-nya menghapus payload lama.

Membangun ulang kapan saja:

```powershell
.\build-release.ps1              # portable + payload
.\build-release.ps1 -Payload     # payload saja
.\build-release.ps1 -Portable    # portable saja
.\build-release.ps1 -Inno        # jalur lama 1.3.0, setup Inno termasuk
```

Script itu menjalankan self-test pada exe payload sebelum meng-zip-nya, dan
menolak kalau publish meninggalkan file di samping exe. Staging-nya di Temp dan
dihapus, jadi project tidak menumpuk salinan dirinya.

## Identitas, kredit, dan string yang harus dipakai

Publisher tetap **Lumskilat**, karena ini fork-nya. Tapi installer tidak boleh
terbaca seolah-olah Lumskilat yang menemukan tekniknya.

```
Produk            USB Share
Versi             1.4.0  (baca dari payload.json, jangan ketik ulang)
Publisher         Lumskilat
URL info/support  https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc
Repo asli         https://github.com/0xaander/iphone-usb-reverse-tethering-windows
Copyright         MIT License. Copyright (c) 2026 Baksa (0xbaksa). Copyright (c) 2026 Lumskilat (modifications)
Ikon              gui\src\UsbShare\Assets\app.ico
```

Nuansa yang tidak boleh hilang: penulis aslinya sekarang memakai nama
**0xaander**, tapi baris hak cipta di LICENSE tetap `Copyright (c) 2026 Baksa
(0xbaksa)` persis seperti repo aslinya. Jangan "perbaiki" baris itu. Di teks
yang dibaca manusia, sebut kedua namanya.

Baris kredit pendek, sama persis dengan kaki jendela aplikasi, cocok untuk kaki
jendela installer:

- ID: `Proyek asli 0xaander (dulu Baksa) · versi PC ini fork Lumskilat · MIT`
- EN: `Original project by 0xaander (formerly Baksa) · this PC version is Lumskilat's fork · MIT`

Kalau installer punya halaman atau dialog Tentang sendiri, ambil teksnya dari
`gui\src\UsbShare\Core\Loc.cs` (kunci `About*`) dan tautannya dari
`Core\Credits.cs`, jangan tulis versi kedua. Kredit Synacktiv (Florian Le
Minoux, riset 2024) dan libusb-win32 1.4.0.2 harus ikut utuh; halaman lisensi
yang hanya menampilkan MIT tidak menyebut keduanya, karena MIT itu lisensi USB
Share saja.

### Yang basi di USBShare.iss

File itu tidak diubah di tahap 1, sesuai pembagian kerjanya. Kalau jalur Inno
pernah dikirim lagi, ini yang salah di sana:

| Baris | Sekarang | Harusnya |
|---|---|---|
| 15 | `#define Version "1.3.0"` | `1.4.0` (hanya cadangan; script mengirimkan `/DVersion=`) |
| 30–31 | `AppPublisherURL` dan `AppSupportURL` = `https://github.com/Lumskilat` | Repo fork di atas |
| 32 | `AppCopyright=MIT License, Copyright (c) 2026 Baksa (0xbaksa)` | Kedua baris, seperti string Copyright di atas |

Tidak ada string kredit lain di `.iss`: halaman lisensinya membaca `LICENSE`
dari payload, jadi dia ikut benar sendiri, dan teks halaman akhirnya tidak
menyebut penulis sama sekali. Itu justru celahnya — installer Inno tidak pernah
mengatakan proyek ini karya siapa kecuali di halaman lisensi.

## Yang dipasang installer lama

Dari `USBShare.iss`, dan installer baru sebaiknya tidak menyimpang tanpa alasan
yang disebut:

- **Per-mesin, administrator.** `PrivilegesRequired=admin`, folder bawaan
  `{autopf}\USB Share` alias `C:\Program Files\USB Share`, hanya x64
  (`ArchitecturesAllowed=x64compatible`, terpasang dalam mode 64-bit), Windows
  10 build 17763 ke atas.
- Empat file payload ke folder aplikasi, `ignoreversion`.
- Shortcut Start Menu `{group}\USB Share` — karena admin, itu Start Menu bersama,
  `%ProgramData%\Microsoft\Windows\Start Menu\Programs\USB Share\USB Share.lnk`.
- Shortcut desktop **opsional dan tidak tercentang**, di `{autodesktop}`, yang
  untuk pemasangan admin berarti desktop bersama `C:\Users\Public\Desktop\USB
  Share.lnk`. Perhatikan itu saat uninstall: shortcut-nya bukan di desktop user
  yang sedang mencopot.
- Halaman lisensi dari `LICENSE`, wizard Bahasa Indonesia dan Inggris mengikuti
  bahasa UI, tanpa halaman grup program.
- Halaman akhir menawarkan membuka aplikasi untuk memasang driver, dan tawaran
  itu dilewati saat senyap. Teks akhirnya menjelaskan kenapa driver belum
  dipasang; teks itu ada di `[Messages]` dan layak dibawa apa adanya.
- **Installer tidak memasang driver, dan itu disengaja.** Filter libusb menuntut
  iPhone tercolok, jadi installer yang gagal karena iPhone tidak ada adalah
  installer buruk. Tombol Install driver di dalam aplikasi yang mengerjakannya,
  sekali per PC, tanpa internet. Jangan ubah ini.
- Aplikasi mengelevasi dirinya sendiri sekali per buka, jadi shortcut-nya
  shortcut biasa. Inno menjalankan entri postinstall sebagai user asli, lalu
  aplikasi meminta UAC-nya sendiri; pertahankan urutan itu supaya orang melihat
  satu permintaan yang dia mengerti.

### Entri registry dan soal upgrade

Inno menulis entri uninstall-nya sendiri dari `AppId`
`{{69B17B49-07C0-460D-8081-0FDF085875EA}`, yaitu
`HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\{69B17B49-07C0-460D-8081-0FDF085875EA}_is1`
di tampilan 64-bit. Ini keputusan terpenting installer baru, dan gampang
terlewat: **pakai kunci yang sama persis**, atau deteksi dan copot entri lama
secara eksplisit. Kunci baru berarti PC yang pernah memasang 1.2.0 atau 1.3.0
menampilkan dua "USB Share" di daftar aplikasi, dan uninstaller lama masih
menunjuk folder yang isinya sudah diganti installer baru.

Nilai yang perlu ditulis, meniru yang Inno tulis: `DisplayName` (`USB Share`),
`DisplayVersion`, `Publisher`, `URLInfoAbout` dan `HelpLink` (repo fork),
`InstallLocation`, `UninstallString`, `QuietUninstallString`, `DisplayIcon`
(`<app>\USBShare.exe`), `EstimatedSize` (KB, dari `uncompressedBytes` di
payload.json), `InstallDate`, dan `NoModify`/`NoRepair` = 1 kalau memang tidak
ada mode ubah atau perbaiki. `QuietUninstallString` penting: itu yang dipakai
alat manajemen, dan dia harus benar-benar senyap.

Upgrade di atas versi lama tidak boleh menghapus data user. Engine versi lama
tinggal di `engine\1.3.0\` dan seterusnya sampai uninstall; aplikasi hanya
memakai folder versinya sendiri, jadi membiarkannya tidak berbahaya, sementara
menghapus pengaturan dan log saat update itu kehilangan yang nyata.

## Semua path yang aplikasi buat

Diperiksa dari `AppPaths.cs`, `EngineBundle.cs`, `LogService.cs`, `Settings.cs`,
dan ketiga script engine. Aplikasi **tidak menulis registry dan tidak menyentuh
Roaming**, jadi tidak ada yang perlu diburu di sana.

Per profil user, di `%LOCALAPPDATA%`:

```
UsbShare\settings.json                 bahasa, tema, ukuran jendela, saklar
UsbShare\logs\usbshare-<tanggal>.log   per hari, disimpan 14 hari
UsbShare\engine\<versi>\              engine hasil ekstraksi, satu folder per versi
    USB-Share.ps1  Setup.ps1  Uninstall.ps1  libusb0.dll
    LICENSE  THIRD_PARTY_NOTICES.md
    libusb-win32\...                   paket driver amd64, lisensi, source zip
Temp\.net\USBShare\                    ekstraksi native .NET satu file
Temp\.net\USBShare-Portable\           sama, untuk salinan portable
Temp\usbshare-mode-*                   keluaran helper mode iPhone (engine)
Temp\usbshare-setup-*                  keluaran Setup.ps1
Temp\usbshare-selftest.log             mode self-test
Temp\usbshare.png
Temp\usbshare-driver-uninstall.log     ditulis uninstaller sendiri
Temp\libusb-win32-bin-1.4.0.2.zip      hanya jalur unduhan Setup.ps1
Temp\libusb-win32-bin-1.4.0.2\         sama, hasil ekstraknya
```

Dua hal yang menentukan bentuk uninstall-nya. Pertama, nama folder datanya
`UsbShare` tanpa spasi, sementara folder aplikasinya `USB Share` dengan spasi;
itu bukan salah ketik di salah satu tempat. Kedua, pemasangannya per-mesin jadi
datanya bisa ada di profil siapa pun yang pernah membukanya, termasuk
administrator lain yang menyetujui UAC. Membersihkan profil yang sedang
uninstall saja akan meninggalkan sisanya.

Ekstraksi engine-nya sendiri aman diulang: tiap file dibandingkan hash-nya dan
yang hilang atau rusak ditulis ulang, di bawah mutex
`Local\UsbShare-Engine-<versi>`. Installer tidak perlu mengekstrak apa pun saat
memasang. `USBShare.exe --extract-engine` ada untuk uninstaller, di bawah.

Mutex lain yang mungkin berguna: aplikasi memegang `Local\UsbShare-Gui` selama
jendelanya hidup (mode self-test, screenshot, dan helper tidak membuatnya), dan
engine memegang `Global\USBShare-iPhone` selama sesi. Inno tidak memakai
`AppMutex`; dia menutup berdasarkan path, dan itu lebih benar, karena mutex GUI
juga dipegang salinan portable yang bukan urusan uninstaller ini.

## Perilaku uninstall yang harus ditiru

Syarat user-nya jelas sejak 1.2.0: uninstall bersih tanpa meninggalkan jejak
file. Perilaku di bawah ini dibuktikan uji pada 1.2.0 dan 1.3.0 — pasang ke
lokasi uji, jalankan sampai engine, log, dan pengaturan ada, biarkan aplikasinya
jalan, lalu uninstall lewat jalur registry, dan periksa semua profil di
`C:\Users`. Installer baru harus lulus uji yang sama sebelum disebut jadi.

Urutannya penting, jadi ini urutannya:

1. **Tanya soal driver dulu**, sebelum apa pun ditutup atau dihapus. Driver
   terdeteksi dari `HKLM\SYSTEM\CurrentControlSet\Services\libusb0`. Kalau tidak
   ada, tidak ada pertanyaan.
2. **Tutup aplikasi terpasang**, hanya proses yang path exe-nya persis
   `<app>\USBShare.exe`. Salinan portable atau build dev di tempat lain bukan
   urusan uninstaller ini, dan `taskkill /IM` akan membunuh ketiganya tanpa
   membedakan. Inno mencari lewat WMI `Win32_Process`, lalu `taskkill /PID`
   (WM_CLOSE, sopan), tunggu 1,5 detik, baru `/F /PID` kalau masih ada.
   `CloseApplications` Restart Manager mencoba lebih dulu; kode path itu jaring
   pengamannya, dan installer baru sebaiknya punya keduanya atau setidaknya
   yang kedua. Langkah yang sama jalan sebelum memasang, supaya upgrade tidak
   menabrak exe terkunci.
3. **Copot driver kalau diminta**, sebelum file apa pun hilang, karena
   script-nya keluar dari exe yang sebentar lagi tidak ada. Jalankan
   `<app>\USBShare.exe --extract-engine` dulu — aplikasinya mungkin belum pernah
   dibuka di PC ini — lalu
   `%LOCALAPPDATA%\UsbShare\engine\<versi>\Uninstall.ps1`. Perhatikan kopling
   versinya: uninstaller harus tahu versi dirinya, karena foldernya berversi.
   Script-nya dijalankan lewat `cmd /C powershell -NoProfile -ExecutionPolicy
   Bypass -File "<script>" <NUL >"<tmp>\usbshare-driver-uninstall.log" 2>&1`.
   `<NUL` itu wajib: `Uninstall.ps1` mengakhiri dirinya dengan "press any key"
   kalau stdin bukan alihan, dan konsol tersembunyi yang menunggu tombol akan
   menggantung selamanya. Kalau script-nya hilang atau keluar bukan nol,
   uninstaller mengatakannya, lalu tetap menghapus USB Share bersih.
4. **Hapus data semua profil**: profil yang sedang jalan, lalu tiap folder di
   `C:\Users\*`, masing-masing `AppData\Local\UsbShare` utuh plus pola Temp di
   daftar atas. Yang disentuh hanya folder `UsbShare` persis dan pola milik
   aplikasi ini; jangan melebarkan polanya.
5. **Sapu folder aplikasi dan grup Start Menu utuh**, termasuk file buatan
   sendiri di dalamnya, supaya "bersih" tidak bergantung pada kesopanan masa
   lalu. Shortcut desktop bersama ikut hilang di sini juga — Inno menghapusnya
   karena dia yang membuatnya, jadi installer baru harus menghapusnya sendiri
   dan tidak boleh mengandaikan langkah ini menutupinya.
6. Entri registry-nya hilang, jadi namanya hilang dari daftar aplikasi.

### Senyap, dan driver

Interaktif menanyakan driver dengan akibatnya disebut singkat — teks ID dan EN-nya
ada di `[CustomMessages]` `.iss`, dan itu teks yang sudah dipikirkan, pakai lagi.
**Senyap tidak mencopot driver kecuali diberi `/REMOVEDRIVER=1`.** Uninstall
senyap yang diam-diam mengubah driver sistem adalah kejutan, dan kejutan bukan
fitur. Pertahankan nama flag itu persis, karena README paket sudah menjanjikannya
kepada pembaca, dan sediakan padanan senyap Inno (`/VERYSILENT` atau `/SILENT`,
plus `/SUPPRESSMSGBOXES`) supaya `QuietUninstallString` dan kebiasaan orang
tetap jalan. Dalam mode senyap tidak ada kotak pesan sama sekali, termasuk untuk
driver yang gagal dicopot; log-nya yang bicara.

### Jebakan uninstaller yang menghapus dirinya

Inno menyalin uninstaller-nya ke Temp lalu menjalankannya dari sana, dan itu
bukan detail kecil. Uninstaller custom yang jalan dari folder aplikasi tidak bisa
menghapus exe-nya sendiri yang sedang jalan, jadi langkah 5 akan meninggalkan
persis satu file dan satu folder — kegagalan yang terlihat sepele dan melanggar
syarat utama user. Salin diri ke Temp, jalankan ulang dari sana dengan argumen
yang menyebut folder aplikasi dan versinya, lalu jadwalkan penghapusan salinan
Temp itu sendiri (proses anak yang menunggu, atau `MoveFileEx` tunda-sampai-
restart sebagai jaring terakhir, bukan sebagai cara utama).

### Yang tidak boleh disentuh

Perubahan sistem dari `Setup.ps1` adalah milik driver, dan hanya
`Uninstall.ps1` yang membalikkannya: layanan `libusb0` dan
`System32\drivers\libusb0.sys`, `UpperFilters` pada kunci perangkat iPhone,
`EnumeratorClass` usbccgp, `OriginalConfigurationValue` dan
`AltConfigurationValue`, `AppleLowerFilter` yang dilepas, dan interface impor
foto PTP/WPD yang dimatikan. Uninstaller tidak boleh mengutak-atik satu pun dari
itu sendiri. Kalau user menjawab tidak pada pertanyaan driver, semuanya tetap
di sana dan USB Share tetap terhapus bersih.

Satu akibat yang layak dikatakan di UI atau setidaknya tidak disembunyikan:
folder data dipakai bersama portable dan versi terpasang, jadi uninstall setup
juga menghapus log dan pengaturan portable. Itu benar sejak 1.2.0 dan sudah
diterima, tapi jangan sampai jadi kejutan baru.

## Argumen exe yang berguna untuk installer dan ujinya

```
USBShare.exe --extract-engine          keluarkan engine, tanpa jendela, tanpa UAC
USBShare.exe --selftest --log=<file>   seluruh self-test, exit 0 atau 1
USBShare.exe --demo --lang=id --theme=gelap --state=awal
USBShare.exe --demo --about            demo dengan dialog Tentang terbuka
```

Mode demo, self-test, dan ekstraksi tidak meminta UAC, karena elevasinya ada di
`App.xaml.cs` dan bukan di manifest. Itu yang membuat uji otomatis mungkin;
jangan pasang manifest `requireAdministrator` pada apa pun di sini.

## Batas uji

Jangan pasang atau copot driver sungguhan, jangan tethering, jangan ubah
registry atau ICS PC ini di luar entri uninstall yang sedang diuji, dan jangan
install software sistem. Uji yang membuktikan: pasang ke lokasi uji, jalankan
aplikasinya sampai datanya ada, biarkan jalan, uninstall lewat jalur registry,
lalu periksa folder aplikasi, kedua shortcut, entri registry, data semua profil,
dan Temp. Di PC ini layanan libusb-nya tidak ada, jadi pertanyaan driver tidak
akan muncul sendiri; jalur itu perlu diuji dengan deteksi yang disimulasikan,
bukan dengan memasang driver.

File-nya tidak bertanda tangan. SmartScreen akan memperingatkan di PC lain, dan
README paket sudah menjelaskan More info lalu Run anyway. Nama publisher di
metadata bukan tanda tangan, jadi jangan klaim sebaliknya di UI installer.
