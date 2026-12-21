using System.Globalization;

namespace UsbShareSetup;

/// <summary>
/// Teks wizard-nya sendiri, dua bahasa. Teks kredit dan lisensinya sengaja
/// tidak ada di sini: itu datang dari kamus aplikasi (Core\Loc.cs, kunci
/// About*) dan Core\Credits.cs, supaya siapa-membuat-apa hanya punya satu
/// sumber. Pertanyaan driver dan teks halaman akhir dibawa dari
/// USBShare.iss, karena kalimat itu sudah dipikirkan sekali dan tidak perlu
/// dipikirkan ulang hanya karena wizard-nya ganti.
/// </summary>
public static class Strings
{
    public static string Language { get; private set; } = "id";
    public static bool IsIndonesian => Language == "id";

    public static void SetLanguage(string? language) =>
        Language = Options.NormalizeLanguage(language) ?? Language;

    public static string T(string key) =>
        (IsIndonesian ? Indonesian : English).TryGetValue(key, out var text) ? text : key;

    public static string F(string key, params object[] args)
    {
        try { return string.Format(new CultureInfo(IsIndonesian ? "id-ID" : "en-US"), T(key), args); }
        catch (FormatException) { return T(key); }
    }

    public static readonly IReadOnlyDictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        ["SetupTitle"] = "Pemasangan USB Share",
        ["UninstallTitle"] = "Copot USB Share",
        ["WelcomeHeading"] = "Internet PC ini, dibagi ke iPhone lewat kabel",
        ["WelcomeBody"] = "USB Share membuat iPhone tampil sebagai adapter USB Ethernet, lalu membagikan internet PC ini ke sana. Kabel data dan hak administrator saja yang dibutuhkan; .NET, Python, dan internet untuk memasang driver tidak perlu, karena semuanya sudah ada di dalam aplikasinya.",
        ["WelcomeWhatTitle"] = "Yang akan dikerjakan pemasangan ini",
        ["WelcomeWhat1"] = "Memasang USB Share untuk semua pengguna PC ini, lengkap dengan uninstaller yang menghapusnya bersih nanti.",
        ["WelcomeWhat2"] = "Membuat shortcut Start Menu. Shortcut desktop hanya kalau kamu centang.",
        ["WelcomeWhat3"] = "Driver iPhone tidak dipasang sekarang, dan itu disengaja: filter-nya menuntut iPhone tercolok. Tombol Install driver di dalam aplikasi yang mengerjakannya, sekali per PC.",
        ["WelcomeUpgrade"] = "USB Share {0} sudah terpasang di {1}. Versi ini menggantikan file aplikasinya saja; pengaturan dan log-mu tetap di tempatnya.",
        ["VersionLine"] = "Versi {0}  ·  Windows 10/11 64-bit  ·  MIT",
        ["LicenseHeading"] = "Siapa membuat apa, lalu lisensinya",
        ["LicenseIntro"] = "Ini fork, jadi bagian ini penting dibaca sebentar. Ringkasannya dulu dalam bahasa manusia, teks MIT penuhnya di bawah.",
        ["LicenseMitTitle"] = "Lisensi MIT, teks penuh",
        ["LicenseAgree"] = "Saya sudah membaca kredit di atas dan setuju dengan lisensi MIT-nya",
        ["LocationHeading"] = "Di mana USB Share dipasang",
        ["LocationBody"] = "Pemasangannya untuk semua pengguna PC ini, jadi folder bawaannya Program Files. Boleh dipindah, asal drive-nya cukup.",
        ["LocationFolder"] = "Folder pemasangan",
        ["Browse"] = "Pilih…",
        ["SpaceNeeded"] = "Butuh",
        ["SpaceFree"] = "Kosong di drive ini",
        ["SpaceNotEnough"] = "Ruang di drive ini tidak cukup. Kosongkan sedikit, atau pilih drive lain.",
        ["PathInvalid"] = "Folder itu tidak bisa dipakai. Pilih folder lengkap di sebuah drive, bukan akar drive atau folder Windows.",
        ["ShortcutsTitle"] = "Shortcut",
        ["ShortcutStartMenu"] = "Start Menu, untuk semua pengguna",
        ["ShortcutDesktop"] = "Desktop bersama, untuk semua pengguna",
        ["ProgressHeading"] = "Memasang USB Share",
        ["UninstallProgressHeading"] = "Mencopot USB Share",
        ["StagePrepare"] = "Menyiapkan folder staging…",
        ["StageCloseApp"] = "Menutup USB Share yang sedang jalan dari folder itu…",
        ["StageExtract"] = "Merakit aplikasi dan memeriksa hash tiap file…",
        ["StageSwap"] = "Memindahkan hasil rakitan ke tempatnya…",
        ["StageShortcuts"] = "Membuat shortcut…",
        ["StageRegistry"] = "Mendaftarkan uninstaller ke Windows…",
        ["StageDriver"] = "Mencopot driver lewat Uninstall.ps1…",
        ["StageData"] = "Menghapus data aplikasi dari semua profil…",
        ["StageFiles"] = "Menghapus folder aplikasi dan shortcut…",
        ["StageDone"] = "Selesai.",
        ["FinishHeading"] = "USB Share sudah terpasang",
        ["FinishBody"] = "Driver iPhone belum dipasang oleh installer ini, dan itu disengaja: filter-nya menuntut iPhone tercolok. File driver-nya sudah ada di dalam aplikasi, jadi tidak perlu internet. Colok iPhone dengan kabel data, buka USB Share, setujui permintaan administrator, lalu tekan Install driver. Sekali saja per PC.",
        ["FinishWhere"] = "Terpasang di {0}. Uninstall-nya dari Settings atau Control Panel, dan dia menghapus bersih sampai ke data dan sisa Temp.",
        ["OpenForDriver"] = "Buka USB Share sekarang untuk memasang driver (colok iPhone dulu)",
        ["UninstallHeading"] = "USB Share akan dihapus dari PC ini",
        ["UninstallBody"] = "Uninstaller ini menghapus semuanya, bukan hanya yang installer pasang. Kalau aplikasinya sedang jalan, dia ditutup dulu, sopan dulu lalu paksa kalau tidak mau pergi.",
        ["UninstallWhat1"] = "Folder aplikasi {0}, termasuk file apa pun yang tertinggal di dalamnya",
        ["UninstallWhat2"] = "Shortcut Start Menu dan desktop bersama, plus entri registry-nya",
        ["UninstallWhat3"] = "Data yang aplikasi buat sendiri — engine, log, pengaturan — untuk semua profil yang pernah membukanya, dan sisa kerjanya di Temp",
        ["UninstallSharedNote"] = "Satu akibat yang layak diketahui: folder data dipakai bersama versi portable, jadi log dan pengaturan portable ikut terhapus. Aplikasi portable-nya sendiri tidak disentuh.",
        ["DriverTitle"] = "Driver iPhone masih terpasang",
        ["DriverQuestion"] = "Copot sekalian? Kalau ya, Uninstall.ps1 dijalankan: berbagi internet dimatikan, filter libusb dicabut, filter Apple dikembalikan, lalu layanan dan file driver dibuang. Impor foto lewat kabel berfungsi lagi sesudahnya. iPhone boleh tetap tercolok, dan restart Windows biasanya tidak perlu.\n\nKalau tidak, USB Share tetap terhapus bersih, tapi driver-nya tertinggal dan harus dicopot manual nanti.",
        ["DriverRemove"] = "Copot juga driver filter libusb untuk iPhone",
        ["DriverFailed"] = "Driver-nya tidak selesai dicopot (kode {0}). USB Share tetap dihapus bersih; driver libusb masih ada di PC ini.",
        ["UninstallDoneHeading"] = "USB Share sudah hilang dari PC ini",
        ["UninstallDoneBody"] = "Folder aplikasi, shortcut, entri registry, data semua profil, dan sisa Temp semuanya sudah dihapus, termasuk salinan uninstaller ini sendiri.",
        ["UninstallDoneDriverKept"] = "Driver filter libusb sengaja ditinggalkan, sesuai pilihanmu. Dia tidak mengganggu apa pun, tapi impor foto lewat kabel tetap mati sampai driver itu dicopot.",
        ["ErrorHeading"] = "Tidak selesai",
        ["ErrorAdmin"] = "Memasang untuk semua pengguna butuh hak administrator, dan permintaan Windows tadi tidak disetujui. Jalankan setup ini lagi, lalu pilih Ya pada permintaan itu.",
        ["ErrorNoPayload"] = "Setup ini tidak membawa payload aplikasi. Ini build dev; pakai USBShare-Setup.exe hasil build-release.",
        ["ErrorInstall"] = "Pemasangannya berhenti dan dibatalkan bersih, jadi tidak ada setengah aplikasi yang mengaku terpasang. Sebabnya:",
        ["ErrorUninstall"] = "Pencopotannya berhenti di tengah. Sebabnya:",
        ["LogAt"] = "Log lengkapnya ada di {0}.",
        ["Back"] = "Kembali",
        ["Next"] = "Lanjut",
        ["Install"] = "Pasang",
        ["Remove"] = "Copot USB Share",
        ["Cancel"] = "Batal",
        ["Close"] = "Tutup",
        ["Finish"] = "Selesai",
        ["StepOf"] = "Langkah {0} dari {1}",
        ["DemoBadge"] = "Mode demo — tidak ada yang dipasang atau dihapus",
        ["SizeMb"] = "{0:0} MB",
        ["SizeGb"] = "{0:0.0} GB",
        ["LinkFailed"] = "Tautannya tidak bisa dibuka. Alamatnya:",
    };

    public static readonly IReadOnlyDictionary<string, string> English = new Dictionary<string, string>
    {
        ["SetupTitle"] = "USB Share Setup",
        ["UninstallTitle"] = "Uninstall USB Share",
        ["WelcomeHeading"] = "This PC's internet, shared to an iPhone over a cable",
        ["WelcomeBody"] = "USB Share makes the iPhone appear as a USB Ethernet adapter, then shares this PC's internet to it. A data cable and administrator rights are all it needs; .NET, Python, and internet for the driver aren't required, because everything already lives inside the app.",
        ["WelcomeWhatTitle"] = "What this setup will do",
        ["WelcomeWhat1"] = "Install USB Share for everyone on this PC, along with an uninstaller that removes it completely later.",
        ["WelcomeWhat2"] = "Create a Start Menu shortcut. A desktop shortcut only if you tick it.",
        ["WelcomeWhat3"] = "The iPhone driver isn't installed now, on purpose: the filter needs the iPhone plugged in. The Install driver button inside the app does that job, once per PC.",
        ["WelcomeUpgrade"] = "USB Share {0} is already installed in {1}. This version replaces the app files only; your settings and logs stay where they are.",
        ["VersionLine"] = "Version {0}  ·  Windows 10/11 64-bit  ·  MIT",
        ["LicenseHeading"] = "Who made what, then the licence",
        ["LicenseIntro"] = "This is a fork, so this part is worth a moment. The human summary first, the full MIT text below it.",
        ["LicenseMitTitle"] = "MIT licence, full text",
        ["LicenseAgree"] = "I've read the credits above and I agree to the MIT licence",
        ["LocationHeading"] = "Where USB Share goes",
        ["LocationBody"] = "The installation is for everyone on this PC, so Program Files is the default. You can move it, as long as the drive has room.",
        ["LocationFolder"] = "Install folder",
        ["Browse"] = "Browse…",
        ["SpaceNeeded"] = "Needed",
        ["SpaceFree"] = "Free on this drive",
        ["SpaceNotEnough"] = "There isn't enough room on this drive. Free some space, or pick another drive.",
        ["PathInvalid"] = "That folder can't be used. Pick a complete folder on a drive, not a drive root or the Windows folder.",
        ["ShortcutsTitle"] = "Shortcuts",
        ["ShortcutStartMenu"] = "Start Menu, for all users",
        ["ShortcutDesktop"] = "Shared desktop, for all users",
        ["ProgressHeading"] = "Installing USB Share",
        ["UninstallProgressHeading"] = "Removing USB Share",
        ["StagePrepare"] = "Preparing a staging folder…",
        ["StageCloseApp"] = "Closing the USB Share running from that folder…",
        ["StageExtract"] = "Assembling the app and checking every file's hash…",
        ["StageSwap"] = "Moving the finished app into place…",
        ["StageShortcuts"] = "Creating shortcuts…",
        ["StageRegistry"] = "Registering the uninstaller with Windows…",
        ["StageDriver"] = "Removing the driver through Uninstall.ps1…",
        ["StageData"] = "Deleting app data from every profile…",
        ["StageFiles"] = "Deleting the app folder and shortcuts…",
        ["StageDone"] = "Done.",
        ["FinishHeading"] = "USB Share is installed",
        ["FinishBody"] = "The iPhone driver wasn't installed by this installer, on purpose: the filter needs the iPhone plugged in. The driver files are already inside the app, so no internet is needed. Plug the iPhone in with a data cable, open USB Share, approve the administrator prompt, then press Install driver. Once per PC.",
        ["FinishWhere"] = "Installed in {0}. Uninstall it from Settings or Control Panel, and it removes everything down to the data and Temp leftovers.",
        ["OpenForDriver"] = "Open USB Share now to install the driver (plug the iPhone in first)",
        ["UninstallHeading"] = "USB Share will be removed from this PC",
        ["UninstallBody"] = "This uninstaller removes everything, not just what the installer put there. If the app is running, it's closed first — politely, then forcibly if it won't go.",
        ["UninstallWhat1"] = "The app folder {0}, including anything left inside it",
        ["UninstallWhat2"] = "The Start Menu and shared desktop shortcuts, plus the registry entry",
        ["UninstallWhat3"] = "The data the app made itself — engine, logs, settings — for every profile that ever opened it, and its Temp leftovers",
        ["UninstallSharedNote"] = "One consequence worth knowing: the data folder is shared with the portable version, so the portable logs and settings go too. The portable app itself isn't touched.",
        ["DriverTitle"] = "The iPhone driver is still installed",
        ["DriverQuestion"] = "Remove it too? If yes, Uninstall.ps1 runs: internet sharing is turned off, the libusb filter is detached, Apple's filter is restored, and the driver service and file are deleted. Photo import over the cable will work again afterwards. The iPhone can stay plugged in, and restarting Windows usually isn't needed.\n\nIf no, USB Share is still removed completely, but the driver stays behind and would need removing manually later.",
        ["DriverRemove"] = "Also remove the libusb filter driver for the iPhone",
        ["DriverFailed"] = "The driver wasn't fully removed (code {0}). USB Share was still removed completely; the libusb driver remains on this PC.",
        ["UninstallDoneHeading"] = "USB Share is gone from this PC",
        ["UninstallDoneBody"] = "The app folder, shortcuts, registry entry, every profile's data, and the Temp leftovers are all deleted, including this uninstaller's own copy.",
        ["UninstallDoneDriverKept"] = "The libusb filter driver was left in place, as you chose. It doesn't get in the way of anything, but photo import over the cable stays off until that driver is removed.",
        ["ErrorHeading"] = "That didn't finish",
        ["ErrorAdmin"] = "Installing for everyone needs administrator rights, and that Windows prompt wasn't approved. Run this setup again and choose Yes on the prompt.",
        ["ErrorNoPayload"] = "This setup doesn't carry an app payload. It's a dev build; use the USBShare-Setup.exe from build-release.",
        ["ErrorInstall"] = "The installation stopped and was rolled back cleanly, so there isn't half an app claiming to be installed. The reason:",
        ["ErrorUninstall"] = "The removal stopped partway. The reason:",
        ["LogAt"] = "The full log is at {0}.",
        ["Back"] = "Back",
        ["Next"] = "Next",
        ["Install"] = "Install",
        ["Remove"] = "Remove USB Share",
        ["Cancel"] = "Cancel",
        ["Close"] = "Close",
        ["Finish"] = "Finish",
        ["StepOf"] = "Step {0} of {1}",
        ["DemoBadge"] = "Demo mode — nothing gets installed or deleted",
        ["SizeMb"] = "{0:0} MB",
        ["SizeGb"] = "{0:0.0} GB",
        ["LinkFailed"] = "That link couldn't be opened. The address is:",
    };
}
