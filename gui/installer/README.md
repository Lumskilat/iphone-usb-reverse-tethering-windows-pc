# Installer glass USB Share

`UsbShareSetup` adalah `USBShare-Setup.exe` sekaligus uninstaller-nya
(`USBShare-Uninstall.exe`, exe yang sama dengan mode `--uninstall`). Dia
menggantikan Inno Setup sejak 1.4.0 karena Inno tidak bisa akrilik asli,
sementara perilaku bersih yang Inno buktikan tetap jadi patokannya — baca
`..\packaging\INSTALLER-NOTES.md` sebelum mengubah urutan apa pun di sini.

## Bentuknya

- Tema glass, akrilik DWM, kredit, dan kamus bahasa **ditautkan** dari
  project aplikasi, bukan disalin. Perbaikan chrome atau teks kredit di
  aplikasi karena itu tidak bisa ketinggalan di sini.
- Payload-nya bukan zip penuh. Aplikasi dan setup sama-sama WPF mandiri dari
  runtime yang sama, jadi 380 dari 383 file di dalam aplikasi sudah ada di
  setup. Yang dibawa hanya apphost aplikasi, `USBShare.dll`, manifest
  bundle-nya, tiga file pendamping, dan resep rakitannya. Saat memasang,
  aplikasi dirakit di folder staging lalu SHA-256-nya dicocokkan dengan
  `payload.json`; kalau meleset satu byte, pemasangan dibatalkan sebelum
  folder tujuan disentuh.
- Tukaran foldernya ganti nama, yang lama disimpan sampai shortcut dan
  registry beres, dan kegagalan di tengah mengembalikan yang lama apa adanya.
  Kunci registry-nya sama persis dengan Inno, jadi upgrade dari 1.2.0/1.3.0
  tidak menampilkan dua "USB Share".
- Uninstaller menyalin dirinya ke Temp, menunggu proses aslinya pergi, lalu
  menghapus folder aplikasi, kedua shortcut, registry, data semua profil,
  dan sisa Temp — termasuk dirinya sendiri dan ekstraksi .NET-nya. Driver
  ditanyakan sebelum apa pun ditutup, dan mode senyap tidak menyentuhnya
  kecuali `/REMOVEDRIVER=1` persis.

## Membangun

```powershell
..\packaging\build-release.ps1 -Setup   # portable + payload + setup
..\packaging\build-installer.ps1        # setup saja, payload sudah ada
```

Script-nya publish dua kali: yang pertama tanpa payload untuk mengukur
runtime-nya sendiri (`--make-payload`), yang kedua dengan delta-nya
tertanam. Sesudah itu self-test dan `--verify-payload` jalan pada exe final.

Mode lain: `--selftest`, dan `--demo --page=welcome|license|location|progress|finish|uninstall --lang=id|en --theme=gelap|terang`
untuk tangkapan jendela sungguhan tanpa memasang apa pun. Demo uninstall
menampilkan panel driver dengan deteksi simulasi.

Flag senyapnya didokumentasikan di `Options.cs` dan di README paket.

## Gerakan

Seluruh animasinya ada di `..\src\UsbShare\Motion.cs`, yang ditautkan ke sini
persis seperti kaca dan gayanya, jadi setup dan aplikasi tidak punya durasi
atau easing masing-masing. Halaman berganti dalam 270 ms dengan arah yang
mengikuti Lanjut/Kembali, bahasa diganti saat teksnya tidak terlihat
sementara pil-nya bergeser, dan jendelanya memudar ke akriliknya sebelum
minimize atau tutup. Klik berikutnya tidak pernah menunggu animasi: yang
sedang jalan diselesaikan seketika, jadi klik cepat beruntun selalu berakhir
di tepat satu halaman. Animasi Windows yang mati, transparansi yang mati,
atau high contrast membuat semuanya seketika.

Dua hal yang jangan diubah tanpa menguji ulang. Yang digerakkan saat jendela
pergi adalah isinya, bukan jendelanya, karena alpha jendela utuh diabaikan
DWM pada backdrop akrilik (diuji 2026-12-21, tangkapan pada alpha 255/150/70
identik byte demi byte) dan frame DWM dari bawah karena itu tetap utuh.
Dan `OnClosing` memeriksa kesibukan mesin lebih dulu, baru bertanya soal
animasi; Alt+F4 serta tutup dari taskbar masuk lewat jalan yang sama,
yang sebelumnya tidak dijaga sama sekali.

`--demo --motion=next@0.4` (juga `back`, `lang`, `close`, `minimize`,
`restore`) menjalankan transisi sungguhannya pada jendela asli lalu
membekukannya di satu nilai t, untuk tangkapan frame tengah yang bisa
diulang. Dia tidak memasang, menghapus, atau benar-benar menutup apa pun.
