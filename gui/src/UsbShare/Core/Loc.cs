using System.ComponentModel;
using System.Globalization;

namespace UsbShare.Core;

/// <summary>
/// Seluruh teks antarmuka dalam dua bahasa, bisa diganti saat aplikasi jalan.
///
/// Caranya indexer plus notifikasi "Item[]": XAML menulis {Binding L[Start]},
/// dan saat bahasanya berganti, satu notifikasi Item[] membuat WPF membaca
/// ulang semua binding indexer itu. Tidak ada file .resx dan tidak ada
/// satellite assembly yang bisa tertinggal saat publish satu file.
///
/// Bahasa awalnya Indonesia, karena user-nya Indonesia. Log teknis dari
/// engine PowerShell tetap apa adanya dalam bahasa engine itu sendiri:
/// menerjemahkan baris driver justru membuat laporan diagnostik tidak bisa
/// dicocokkan dengan yang dilihat orang lain.
///
/// Kunci yang hilang mengembalikan nama kuncinya, bukan string kosong.
/// Tombol bertuliskan "RunSetup" langsung ketahuan; tombol kosong tidak.
/// Self-test memeriksa kedua kamus punya kunci yang sama persis.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language { get; private set; } = "id";

    public bool IsIndonesian => Language == "id";

    public string this[string key] =>
        (IsIndonesian ? Indonesian : English).TryGetValue(key, out var text) ? text : key;

    public void SetLanguage(string? language)
    {
        var normalized = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? "en"
            : "id";
        if (normalized == Language)
        {
            // Tetap beri tahu: tombol pemilih bahasa yang diklik saat sudah
            // aktif perlu dikembalikan ke keadaan yang benar.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            return;
        }
        Language = normalized;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsIndonesian)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public string Format(string key, params object[] args)
    {
        try
        {
            return string.Format(CultureInfo.InvariantCulture, this[key], args);
        }
        catch (FormatException)
        {
            return this[key]; // template yang salah tidak boleh menjatuhkan UI
        }
    }

    /// <summary>Nama sebab putus dalam bahasa yang aktif.</summary>
    public string Cause(DropCause cause) => this[cause switch
    {
        DropCause.PhoneUnplugged => "CausePhoneUnplugged",
        DropCause.AdapterVanished => "CauseAdapterVanished",
        DropCause.AdapterIdentityChanged => "CauseAdapterIdentityChanged",
        DropCause.AdapterDown => "CauseAdapterDown",
        DropCause.IcsLost => "CauseIcsLost",
        DropCause.UplinkLost => "CauseUplinkLost",
        DropCause.LeaseLost => "CauseLeaseLost",
        _ => "CauseNone",
    }];

    /// <summary>Kalimat untuk kunci tahap engine, atau null kalau kuncinya
    /// tidak dikenal. Engine yang lebih baru boleh mengirim tahap yang GUI
    /// ini belum tahu; itu harus berarti kalimat lama tetap tampil, bukan
    /// kunci mentah di layar.</summary>
    public string? Stage(string? key) => key switch
    {
        "engine-start" => this["StageEngineStart"],
        "prepare" => this["StagePrepare"],
        "reset-usb" => this["StageResetUsb"],
        "wait-filter" => this["StageWaitFilter"],
        "repair-filter" => this["StageRepairFilter"],
        "mode-switch" => this["StageModeSwitch"],
        "wait-adapter" => this["StageWaitAdapter"],
        "ics" => this["StageIcs"],
        "bounce" => this["StageBounce"],
        "dhcp" => this["StageDhcp"],
        "confirm" => this["StageConfirm"],
        "cancel-operation" => this["StageCancelOperation"],
        "stop-ics" => this["StageStopIcs"],
        "stop-index" => this["StageStopIndex"],
        _ => null,
    };

    public static readonly IReadOnlyDictionary<string, string> Indonesian =
        new Dictionary<string, string>
    {
        ["AppSubtitle"] = "internet PC ke iPhone lewat kabel USB",
        ["Start"] = "Mulai",
        ["Stop"] = "Berhenti",
        ["Stopping"] = "Menghentikan…",
        ["ThemeDark"] = "Gelap",
        ["ThemeLight"] = "Terang",
        ["TipTheme"] = "Tema yang sedang dipakai. Klik untuk menggantinya (Ctrl+Shift+L)",
        ["TipMinimize"] = "Minimalkan",
        ["TipMaximize"] = "Maksimalkan",
        ["TipClose"] = "Tutup",

        ["StateIdle"] = "Belum dimulai",
        ["StateWaitingPhone"] = "Menunggu iPhone",
        ["StateConnecting"] = "Menghubungkan…",
        ["StateConnected"] = "Terhubung",
        ["StateSuspectDrop"] = "Terhubung, sedang diperiksa",
        ["StateRecovering"] = "Memulihkan…",
        ["StateBackoff"] = "Menunggu sebelum mencoba lagi",
        ["StateProblem"] = "Ada masalah",

        ["SubIdle"] = "Tekan Mulai, lalu colok iPhone dengan kabel data.",
        ["SubIdlePhone"] = "iPhone sudah tercolok. Tekan Mulai untuk membagikan internet PC ini lewat kabel.",
        ["SubWaitingPhone"] = "Colok iPhone-nya. Kalau terkunci lebih dari sejam, buka kuncinya sekali sesudah dicolok.",
        ["SubConnecting"] = "Mode switch dan ICS sedang dikerjakan engine.",
        ["SubConnected"] = "Internet dari {0} · iPhone {1}",
        ["SubSuspectDrop"] = "Satu pemeriksaan terlihat buruk: {0}. Belum disentuh apa-apa; putus baru diakui kalau berulang.",
        ["SubRecovering"] = "{0}. Pemulihan sedang jalan, kabel tidak perlu dicabut.",
        ["SubBackoff"] = "Percobaan terakhir gagal. Mencoba lagi dalam {0} detik.",
        ["SubProblem"] = "{0}. Tetap dicoba tiap menit selama iPhone tercolok.",
        ["SubProblemUplink"] = "PC ini sendiri sedang tidak punya internet. Begitu Wi-Fi atau kabelnya kembali, berbaginya dipasang ulang otomatis.",
        ["SubProblemAutoOff"] = "{0}. Sambung ulang otomatis sedang dimatikan, jadi tidak ada yang dipulihkan sampai sesi dimulai lagi.",
        ["SubEngineMissing"] = "USB-Share.ps1 tidak ketemu di samping aplikasi ini maupun lima folder di atasnya. Taruh USBShare.exe di folder project-nya, lalu buka lagi.",
        ["SubNotElevated"] = "Berjalan tanpa hak administrator, jadi engine tidak bisa mengubah driver atau ICS. Tutup aplikasi ini dan buka lagi, lalu setujui permintaan Windows.",

        ["SectionConnection"] = "Sambungan",
        ["LabelPhone"] = "iPhone",
        ["LabelAdapter"] = "Adapter USB",
        ["LabelPhoneIp"] = "Alamat iPhone",
        ["LabelUplink"] = "Sumber internet",
        ["LabelDuration"] = "Durasi sesi",
        ["ValueNone"] = "—",
        ["ValuePhoneAbsent"] = "belum tercolok",
        ["ValueAdapterAbsent"] = "belum muncul",
        ["ValueNoLease"] = "menunggu DHCP",
        ["ValueNoUplink"] = "tidak ada",
        ["ValueNoAddress"] = "belum ada alamat",
        ["ValueNotStarted"] = "belum mulai",

        ["SectionTraffic"] = "Lalu lintas",
        ["Download"] = "Unduh iPhone",
        ["Upload"] = "Unggah iPhone",
        ["TotalSession"] = "Total sesi",
        ["Peak"] = "Puncak",
        ["Reconnects"] = "Sambung ulang",
        ["GraphWindow"] = "2 menit terakhir",
        ["GraphEmpty"] = "Belum ada lalu lintas",
        ["GraphEmptyHint"] = "Grafik terisi sendiri begitu sesi jalan dan iPhone mulai memakai internet PC ini.",

        ["SectionSetup"] = "Setup sekali jalan",
        ["SetupLibusbService"] = "Driver filter libusb terpasang",
        ["SetupLibusbRunning"] = "Layanan libusb berjalan",
        ["SetupNative"] = "Mode iPhone bawaan, tanpa Python",
        ["SetupNativeLoads"] = "libusb0.dll berhasil dimuat",
        ["SetupFiles"] = "File engine lengkap",
        ["SetupUnchecked"] = "belum diperiksa",
        ["SetupOk"] = "Setup terlihat lengkap.",
        ["SetupIncomplete"] = "Belum siap. Driver sekali saja per PC (administrator, tanpa internet). Colok iPhone, lalu Install driver.",
        ["RunSetup"] = "Jalankan Setup",
        ["SetupConfirmTitle"] = "Pasang driver iPhone?",
        ["SetupConfirmBody"] = "Driver filter libusb akan dipasang untuk iPhone ini saja, plus dua pengaturan usbccgp, lalu iPhone diverifikasi bisa dijangkau lewat helper bawaan. Colok iPhone-nya dengan kabel data dulu, karena Setup membutuhkannya untuk memasang filter ke perangkat yang benar. File driver-nya sudah ada di dalam aplikasi ini, jadi tidak ada yang diunduh; pemasangannya sekali saja per PC dan butuh hak administrator. Kemajuannya tampil di log, dan tombol Uninstall driver membatalkan semuanya.",
        ["SetupMissing"] = "Setup.ps1 tidak ketemu di folder engine. Periksa folder project-nya, lalu coba lagi.",
        ["DriverInstall"] = "Install driver",
        ["DriverRepair"] = "Perbaiki driver",
        ["DriverUninstall"] = "Uninstall driver",

        ["GuideButton"] = "Cara install driver",
        ["UpdateCheck"] = "Periksa update",
        ["UpdateChecking"] = "Memeriksa update…",
        ["UpdateUpToDate"] = "Sudah versi terbaru.",
        ["UpdateUnreachable"] = "GitHub tidak terjangkau, coba lagi nanti.",
        ["UpdateOpenFailed"] = "Halaman rilis tidak bisa dibuka.",
        ["UpdateAvailableTitle"] = "USBShare {0} tersedia",
        ["UpdateAvailableBody"] = "Versi baru sudah terbit di GitHub. Tombol Unduh membuka halaman rilisnya di browser; aplikasi ini tidak mengunduh atau memasang apa pun sendiri.",
        ["UpdateDownload"] = "Unduh",
        ["UpdateLater"] = "Nanti",
        ["UpdateAuto"] = "Cek update otomatis",
        ["UpdateAutoHint"] = "Sekali sehari bertanya ke GitHub. Matikan kalau tidak mau aplikasi menghubungi internet sendiri.",
        ["UpdateDemoNotes"] = "Contoh catatan rilis. Sensor otomatis laporan dan log, plus pemeriksa update.",

        ["GuideTitle"] = "Cara install driver",
        ["GuideSubtitle"] = "Sekali saja per PC. Sesudah itu tinggal colok iPhone lalu tekan Mulai.",
        ["GuideClose"] = "Tutup panduan",
        ["GuideStep1Title"] = "Colok iPhone-nya",
        ["GuideStep1Body"] = "Kabel data, buka kunci HP, lalu ketuk Percayai kalau iPhone memintanya.",
        ["GuideStep2Title"] = "Tekan Install driver",
        ["GuideStep2Body"] = "Di panel Setup sekali jalan. Ikuti log-nya — tidak ada yang diunduh.",
        ["GuideWindowsNote"] = "Windows mungkin bertanya sekali: SmartScreen → More info → Run anyway, lalu izinkan UAC.",
        ["GuideStep3Title"] = "Kalau diminta restart",
        ["GuideStep3Body"] = "Kalau log menyebut pending reboot, cabut iPhone, tunggu 5 detik, colok lagi tidak terkunci. Belum menjawab? Restart Windows sekali.",
        ["GuideStep4Title"] = "Tekan Mulai",
        ["GuideStep4Body"] = "Sekitar 19 detik di pengujian kami sampai Terhubung.",
        ["GuideStep5Title"] = "Cek internet di HP",
        ["GuideStep5Body"] = "Buka halaman web apa pun. Kalau jalan, selesai — internetnya datang dari PC ini.",
        ["GuideStep6Title"] = "Berhenti sebelum mencabut",
        ["GuideStep6Body"] = "Tekan Berhenti dulu, baru cabut kabelnya.",
        ["GuideStuckTitle"] = "Kalau macet",
        ["GuideStuckBody"] = "Jangan cabut dulu. Tekan Salin laporan di panel Log, lalu tempel saat minta bantuan — isinya menyebut macetnya di mana.",

        ["DriverBusyInstall"] = "Memasang driver… jangan cabut iPhone-nya.",
        ["DriverBusyUninstall"] = "Mencopot driver…",
        ["DriverNeedsPhone"] = "Colok iPhone-nya dulu. Setup memasang filter ke perangkat yang sedang tercolok, jadi tanpa iPhone dia tidak tahu perangkat mana yang harus diubah.",
        ["DriverNeedsAdmin"] = "Tombol driver butuh hak administrator. Tutup aplikasi ini, buka lagi, lalu pilih Ya pada permintaan Windows.",
        ["UninstallMissing"] = "Uninstall.ps1 tidak ketemu di folder engine. Periksa folder project-nya, lalu coba lagi.",
        ["UninstallConfirmTitle"] = "Copot driver iPhone?",
        ["UninstallConfirmBody"] = "Ini membatalkan seluruh setup: berbagi internet (ICS) dimatikan, filter libusb dicabut dari iPhone, filter Apple dikembalikan, pengaturan usbccgp dihapus, lalu layanan dan file driver libusb0 dibuang.\n\nImpor foto lewat kabel akan berfungsi lagi sesudah ini. iPhone boleh tetap tercolok; perangkatnya dimulai ulang di akhir, dan restart Windows biasanya tidak perlu. Aplikasi USB Share sendiri tidak terhapus, tapi dia tidak akan bisa berbagi internet sampai driver-nya dipasang lagi.",
        ["NoteDriverInstallStart"] = "Memasang driver lewat Setup.ps1 (jalur bawaan, tanpa Python).",
        ["NoteDriverInstallOk"] = "Driver terpasang dan iPhone terjangkau lewat helper bawaan.",
        ["NoteDriverInstallFail"] = "Setup gagal (exit {0}). Baris log di atas menyebut sebabnya. Kalau filternya terpasang tapi iPhone belum menjawab, cabut iPhone, tunggu 5 detik, colok lagi dalam keadaan tidak terkunci, lalu tekan Install driver sekali lagi - mengulanginya aman.",
        ["NoteDriverUninstallStart"] = "Mencopot driver lewat Uninstall.ps1.",
        ["NoteDriverUninstallOk"] = "Driver tercopot. Impor foto lewat kabel seharusnya kembali; status di panel kanan sudah diperbarui.",
        ["NoteDriverUninstallFail"] = "Uninstall selesai dengan exit {0}. Periksa log di atas dan status di panel kanan sebelum mencoba lagi.",
        ["NoteDriverCancelled"] = "Dibatalkan. Tidak ada yang diubah.",
        ["NoteRebootRequired"] = "Windows sedang menahan iPhone dalam status menunggu restart (pending system reboot), biasanya sesudah driver dicopot lalu dipasang lagi. Filter dan layanannya bisa terlihat sehat, tapi Windows menolak mengaktifkan tumpukan driver barunya, jadi menunggu atau mengulang tidak akan menembusnya. Restart Windows sekali, colok iPhone dalam keadaan tidak terkunci, lalu coba lagi - itu perbaikan yang pasti. Cabut iPhone, tunggu 5 detik penuh, lalu colok lagi kadang sudah cukup membersihkan statusnya, jadi itu boleh dicoba dulu kalau restart sekarang mengganggu.",
        ["NoteRebootSessionStopped"] = "Sesi dihentikan supaya watchdog tidak mengulang percobaan yang pasti gagal. Sesudah Windows direstart, atau sesudah iPhone dicabut-colok dan statusnya bersih, tekan Mulai lagi.",

        ["SectionSettings"] = "Pengaturan",
        ["LabelLanguage"] = "Bahasa",
        ["LabelTheme"] = "Tema",
        ["AutoReconnect"] = "Sambung ulang otomatis",
        ["AutoReconnectHint"] = "Pulihkan sendiri sesudah reset iOS, tanpa mencabut kabel.",
        ["AutoStart"] = "Mulai saat aplikasi dibuka",
        ["AutoStartHint"] = "Sesi langsung jalan begitu USB Share dibuka.",

        ["SectionLog"] = "Log",
        ["LogAutoScroll"] = "Gulir otomatis",
        ["LogCopy"] = "Salin",
        ["LogExport"] = "Ekspor",
        ["LogClear"] = "Bersihkan",
        ["LogShow"] = "Tampilkan log",
        ["LogHide"] = "Ciutkan log",
        ["Diagnostics"] = "Diagnostik",
        ["CopyDiagnostics"] = "Salin laporan",
        ["NoteLogCopied"] = "Log disalin ke clipboard.",
        ["NoteDiagnosticsCopied"] = "Laporan diagnostik disalin. Tempel saja ke pesanmu.",
        ["NoteLogExported"] = "Log diekspor ke {0}",

        ["CauseNone"] = "tidak ada gangguan",
        ["CausePhoneUnplugged"] = "iPhone dicabut",
        ["CauseAdapterVanished"] = "adapter USB hilang sementara iPhone masih ada, ciri khas reset iOS",
        ["CauseAdapterIdentityChanged"] = "adapter muncul lagi dengan nama atau GUID baru",
        ["CauseAdapterDown"] = "adapter ada tapi tidak aktif",
        ["CauseIcsLost"] = "berbagi internet (ICS) lepas",
        ["CauseUplinkLost"] = "PC kehilangan internetnya",
        ["CauseLeaseLost"] = "iPhone lama tidak mendapat alamat DHCP",

        ["NoteStarted"] = "Sesi dimulai. Menunggu iPhone.",
        ["NotePhoneAppeared"] = "iPhone terdeteksi: {0}",
        ["NoteConnectingFull"] = "Menjalankan urutan koneksi engine.",
        ["NoteConnected"] = "Terhubung lewat {0}. Alamat iPhone {1}.",
        ["NoteReconnected"] = "Tersambung lagi (ke-{0} sesi ini). Kabel tidak perlu dicabut.",
        ["NoteBlip"] = "Gangguan sesaat saja, {0} pemeriksaan buruk lalu sehat lagi. Tidak ada yang diubah.",
        ["NoteSuspectDrop"] = "Pemeriksaan buruk: {0}. Menunggu bukti berulang sebelum menyimpulkan putus.",
        ["NoteDropConfirmed"] = "Putus terkonfirmasi sesudah pemeriksaan berulang: {0}.",
        ["NotePhoneUnplugged"] = "iPhone tidak ada lagi. ICS dibiarkan; sesi menunggu kabel dicolok lagi.",
        ["NoteRecoverFull"] = "Memulihkan dengan urutan penuh engine.",
        ["NoteRecoverIcs"] = "Adapter masih sehat, jadi cukup ICS yang dipasang ulang.",
        ["NoteOperationFailed"] = "Engine melaporkan gagal. Percobaan berikutnya dalam {0} detik.",
        ["NoteConfirmTimeout"] = "Engine bilang selesai, tapi jalurnya belum terbukti utuh. Mencoba lagi dalam {0} detik.",
        ["NoteRetryNow"] = "Percobaan pemulihan ke-{0}.",
        ["NoteUplinkGone"] = "PC kehilangan internet. iPhone tidak diutak-atik; menunggu sumbernya kembali.",
        ["NoteUplinkBack"] = "Internet PC kembali lewat {0}.",
        ["NoteAutoReconnectOff"] = "Sambung ulang otomatis mati, jadi putusnya hanya dilaporkan.",
        ["NoteAdapterAdopted"] = "Adapter berganti identitas jadi {0}, tapi jalurnya utuh. Diadopsi tanpa gangguan.",
        ["NoteProblemStillTrying"] = "Sudah beberapa kali gagal. Tetap dicoba tiap menit selama iPhone tercolok.",
        ["NoteStopping"] = "Menghentikan sesi dan mengembalikan pengaturan USB ke keadaan aman.",
        ["NoteStopped"] = "Sesi berhenti.",
        ["NoteEngineFound"] = "Engine: {0}",
        ["NoteEngineMissing"] = "USB-Share.ps1 tidak ketemu. Taruh USBShare.exe di folder project-nya.",
        ["NoteEngineBundleFail"] = "Engine bawaan tidak bisa dikeluarkan ke folder data: {0}. Periksa ruang disk dan izin %LOCALAPPDATA%\\UsbShare, lalu buka lagi aplikasinya.",
        ["NoteProbeFailed"] = "Probe gagal atau kehabisan waktu ({0}). Pemeriksaan berikutnya tetap jalan.",
        ["NoteDiagnosticsRunning"] = "Menjalankan probe penuh, termasuk memuat libusb0.dll lewat helper bawaan. Ini bisa makan beberapa detik.",
        ["NoteDiagnosticsDone"] = "Probe penuh selesai.",
        ["NoteSetupLaunched"] = "Setup.ps1 dibuka di jendela PowerShell administrator.",
        ["NoteBusy"] = "Engine sedang sibuk. Tunggu operasi yang jalan selesai dulu.",
        ["NoteDemo"] = "Mode demo: data contoh, engine tidak dijalankan.",

        ["UacDeclinedTitle"] = "USB Share butuh hak administrator",
        ["UacDeclinedBody"] = "Permintaan Windows tadi ditolak, jadi aplikasi dibuka dalam keadaan terbatas. Mode switch iPhone dan berbagi internet sama-sama mengubah driver dan pengaturan jaringan, dan Windows hanya mengizinkan itu untuk administrator.\n\nKamu tetap bisa melihat status dan log di sini. Untuk benar-benar berbagi internet, tutup aplikasi ini, buka lagi, lalu pilih Ya pada permintaan Windows. Permintaannya hanya muncul sekali per buka aplikasi, termasuk untuk sambung ulang berikutnya.",
        ["ErrorTitle"] = "USB Share — ada yang salah",


        // Tahap yang sedang jalan, disebut apa adanya. Sebagian besar waktu
        // koneksi memang habis menunggu Windows atau iPhone, dan user
        // berhak tahu menunggu yang mana, bukan cuma melihat kalimat yang
        // tidak bergerak.
        ["StageEngineStart"] = "Menjalankan engine…",
        ["StagePrepare"] = "Memeriksa iPhone dan sumber internet…",
        ["StageResetUsb"] = "Mengembalikan iPhone ke mode USB awal — menunggu Windows mendaftarkan ulang perangkatnya…",
        ["StageWaitFilter"] = "Menunggu filter libusb menjawab…",
        ["StageRepairFilter"] = "Filter belum menjawab, jadi driver-nya diperiksa dan diperbaiki…",
        ["StageModeSwitch"] = "Meminta iPhone pindah ke mode jaringan USB…",
        ["StageWaitAdapter"] = "Menunggu Windows memunculkan adapter USB iPhone…",
        ["StageIcs"] = "Memasang berbagi internet (ICS) — bagian ini memang Windows yang lama…",
        ["StageBounce"] = "Menghidupkan ulang sambungan USB supaya iPhone meminta alamat baru…",
        ["StageDhcp"] = "Menunggu iPhone mendapat alamat DHCP…",
        ["StageConfirm"] = "Memeriksa jalurnya benar-benar utuh…",
        ["StageCancelOperation"] = "Menghentikan operasi yang sedang jalan dulu…",
        ["StageStopIcs"] = "Mematikan berbagi internet (ICS) dan memastikannya mati…",
        ["StageStopIndex"] = "Mengembalikan pengaturan USB ke nilai aman…",
        ["StageElapsed"] = "{0} detik",
        ["NoteTimingConnecting"] = "Waktu: terhubung dalam {0} detik sejak Mulai ditekan. Rincian per tahap ada di baris timing: di atas.",
        ["NoteTimingRecovering"] = "Waktu: pulih dalam {0} detik sejak pemulihan mulai. Rincian per tahap ada di baris timing: di atas.",
        ["NoteTimingStopping"] = "Waktu: berhenti dalam {0} detik sejak Berhenti ditekan.",
        ["NoteStopFailed"] = "Engine melaporkan berhenti belum bersih (exit {0}). Baris log di atas menyebut yang masih tertinggal; tekan Mulai lalu Berhenti lagi, atau jalankan Diagnostik.",
        ["NoteCachedProbe"] = "iPhone sudah terlihat pada pemeriksaan {0} detik lalu, jadi engine langsung jalan tanpa probe ulang. Engine tetap memeriksa sendiri sebelum menyentuh apa pun.",
        ["DiagTitle"] = "Laporan diagnostik USB Share",
        ["DiagProbe"] = "Probe terakhir",
        ["DiagNoProbe"] = "belum ada probe",
        ["DiagLog"] = "100 baris log terakhir",
        ["CreditFooter"] = "Proyek asli 0xaander (dulu Baksa) · versi PC ini fork Lumskilat · MIT",
        ["About"] = "Tentang",
        ["AboutTitle"] = "Tentang USB Share",
        ["TipAbout"] = "Siapa membuat apa, dan lisensinya",
        ["AboutOriginalTitle"] = "Proyek asli — 0xaander",
        ["AboutOriginalBody"] = "Inti tekniknya karya penulis yang sekarang memakai nama 0xaander (dulu Baksa, 0xbaksa): mode switch CDC-NCM yang membuat iPhone tampil sebagai adapter USB Ethernet, pengaturan usbccgp yang membawa fungsi NCM itu ke driver Windows, ICS, dan urutan langkah yang benar. Tanpa kerja itu aplikasi ini tidak ada.",
        ["AboutOriginalLink"] = "Repo asli di GitHub",
        ["AboutForkTitle"] = "Versi PC ini — fork Lumskilat",
        ["AboutForkBody"] = "Yang kamu pakai ini fork Lumskilat. Tambahannya: internet dari LAN dan adapter Wi-Fi USB, bukan hanya Wi-Fi bawaan laptop; GUI glass ini dengan watchdog yang menyambung ulang sendiri, statistik, dan log; helper mode iPhone native, jadi Python tidak perlu lagi; dan paket portable serta setup yang mandiri.",
        ["AboutForkLink"] = "Repo fork di GitHub",
        ["AboutSynacktivTitle"] = "Synacktiv — Florian Le Minoux",
        ["AboutSynacktivBody"] = "Riset 2024 yang membongkar mode switch-nya, konfigurasi CDC-NCM, dan perilaku dua interface di iOS 16/17. Seluruh proyek ini berdiri di atas artikel itu.",
        ["AboutSynacktivLink"] = "iOS: a journey in the USB networking stack",
        ["AboutLibusbTitle"] = "libusb-win32 1.4.0.2",
        ["AboutLibusbBody"] = "Driver filter bertanda tangan (Stephan Meyer, Travis Robinson, Peter Dons Tychsen, dan kawan-kawan) yang membuat permintaan mode switch bisa dikirim tanpa mengganti driver Apple. Dibawa tanpa diubah: library dan installer-nya LGPL v3, driver kernel-nya GPL v3, dan source resmi untuk rilis persis itu ikut di samping engine yang dikeluarkan aplikasi.",
        ["AboutLibusbLink"] = "libusb-win32 di GitHub",
        ["AboutLicenseTitle"] = "Lisensi",
        ["AboutLicenseBody"] = "USB Share berlisensi MIT. Baris hak cipta penulis asli tetap persis seperti aslinya, walau namanya sekarang 0xaander; baris kedua menandai modifikasi fork ini. Teks penuhnya ada di LICENSE, dan rinciannya di THIRD_PARTY_NOTICES.md, keduanya ikut di dalam aplikasi.",
        ["AboutClose"] = "Tutup",
        ["AboutLinkFailed"] = "Tautannya tidak bisa dibuka. Alamatnya:",
    };

    public static readonly IReadOnlyDictionary<string, string> English =
        new Dictionary<string, string>
    {
        ["AppSubtitle"] = "this PC's internet on the iPhone, over a USB cable",
        ["Start"] = "Start",
        ["Stop"] = "Stop",
        ["Stopping"] = "Stopping…",
        ["ThemeDark"] = "Dark",
        ["ThemeLight"] = "Light",
        ["TipTheme"] = "The theme in use right now. Click to switch it (Ctrl+Shift+L)",
        ["TipMinimize"] = "Minimize",
        ["TipMaximize"] = "Maximize",
        ["TipClose"] = "Close",

        ["StateIdle"] = "Not started",
        ["StateWaitingPhone"] = "Waiting for the iPhone",
        ["StateConnecting"] = "Connecting…",
        ["StateConnected"] = "Connected",
        ["StateSuspectDrop"] = "Connected, double-checking",
        ["StateRecovering"] = "Recovering…",
        ["StateBackoff"] = "Waiting before the next try",
        ["StateProblem"] = "Something's wrong",

        ["SubIdle"] = "Press Start, then plug the iPhone in with a data cable.",
        ["SubIdlePhone"] = "The iPhone is already plugged in. Press Start to share this PC's internet over the cable.",
        ["SubWaitingPhone"] = "Plug the iPhone in. If it's been locked for over an hour, unlock it once after plugging in.",
        ["SubConnecting"] = "The engine is running the mode switch and ICS.",
        ["SubConnected"] = "Internet from {0} · iPhone {1}",
        ["SubSuspectDrop"] = "One check looked bad: {0}. Nothing has been touched; a drop only counts if it repeats.",
        ["SubRecovering"] = "{0}. Recovery is running, and the cable can stay where it is.",
        ["SubBackoff"] = "The last attempt failed. Trying again in {0} seconds.",
        ["SubProblem"] = "{0}. Still trying every minute while the iPhone stays plugged in.",
        ["SubProblemUplink"] = "This PC itself has no internet right now. As soon as its Wi-Fi or cable comes back, sharing is set up again automatically.",
        ["SubProblemAutoOff"] = "{0}. Automatic reconnection is off, so nothing gets recovered until you start the session again.",
        ["SubEngineMissing"] = "USB-Share.ps1 isn't beside this app or in the five folders above it. Put USBShare.exe in the project folder and open it again.",
        ["SubNotElevated"] = "Running without administrator rights, so the engine can't change drivers or ICS. Close this app, open it again, and approve the Windows prompt.",

        ["SectionConnection"] = "Connection",
        ["LabelPhone"] = "iPhone",
        ["LabelAdapter"] = "USB adapter",
        ["LabelPhoneIp"] = "iPhone address",
        ["LabelUplink"] = "Internet source",
        ["LabelDuration"] = "Session time",
        ["ValueNone"] = "—",
        ["ValuePhoneAbsent"] = "not plugged in",
        ["ValueAdapterAbsent"] = "not there yet",
        ["ValueNoLease"] = "waiting for DHCP",
        ["ValueNoUplink"] = "none",
        ["ValueNoAddress"] = "no address yet",
        ["ValueNotStarted"] = "not started",

        ["SectionTraffic"] = "Traffic",
        ["Download"] = "iPhone download",
        ["Upload"] = "iPhone upload",
        ["TotalSession"] = "Session total",
        ["Peak"] = "Peak",
        ["Reconnects"] = "Reconnects",
        ["GraphWindow"] = "last 2 minutes",
        ["GraphEmpty"] = "No traffic yet",
        ["GraphEmptyHint"] = "The graph fills in on its own once the session is running and the iPhone starts using this PC's internet.",

        ["SectionSetup"] = "One-time setup",
        ["SetupLibusbService"] = "libusb filter driver installed",
        ["SetupLibusbRunning"] = "libusb service running",
        ["SetupNative"] = "Built-in iPhone mode, no Python",
        ["SetupNativeLoads"] = "libusb0.dll loads",
        ["SetupFiles"] = "Engine files complete",
        ["SetupUnchecked"] = "not checked yet",
        ["SetupOk"] = "Setup looks complete.",
        ["SetupIncomplete"] = "Not ready yet. The driver installs once per PC (administrator, no internet). Plug the iPhone in, then Install driver.",
        ["RunSetup"] = "Run Setup",
        ["SetupConfirmTitle"] = "Install the iPhone driver?",
        ["SetupConfirmBody"] = "The libusb filter driver will be installed for this iPhone only, plus two usbccgp settings, and then the iPhone is verified reachable through the built-in helper. Plug the iPhone in with a data cable first, because Setup needs it to attach the filter to the right device. The driver files are already inside this app, so nothing gets downloaded; installing them happens once per PC and needs administrator rights. Progress appears in the log, and the Uninstall driver button undoes all of it.",
        ["SetupMissing"] = "Setup.ps1 isn't in the engine folder. Check the project folder and try again.",
        ["DriverInstall"] = "Install driver",
        ["DriverRepair"] = "Repair driver",
        ["DriverUninstall"] = "Uninstall driver",

        ["GuideButton"] = "How to install the driver",
        ["UpdateCheck"] = "Check for updates",
        ["UpdateChecking"] = "Checking for updates…",
        ["UpdateUpToDate"] = "Already up to date.",
        ["UpdateUnreachable"] = "GitHub could not be reached, try again later.",
        ["UpdateOpenFailed"] = "The release page could not be opened.",
        ["UpdateAvailableTitle"] = "USBShare {0} is available",
        ["UpdateAvailableBody"] = "A new version is out on GitHub. Download opens the release page in your browser; this app never downloads or installs anything itself.",
        ["UpdateDownload"] = "Download",
        ["UpdateLater"] = "Later",
        ["UpdateAuto"] = "Check for updates automatically",
        ["UpdateAutoHint"] = "Asks GitHub once a day. Turn it off if you do not want the app contacting the internet on its own.",
        ["UpdateDemoNotes"] = "Sample release notes. Automatic redaction for reports and logs, plus an update checker.",

        ["GuideTitle"] = "How to install the driver",
        ["GuideSubtitle"] = "Once per PC. After that, just plug the iPhone in and press Start.",
        ["GuideClose"] = "Close the guide",
        ["GuideStep1Title"] = "Plug the iPhone in",
        ["GuideStep1Body"] = "Data cable, unlock the phone, and tap Trust if the iPhone asks.",
        ["GuideStep2Title"] = "Press Install driver",
        ["GuideStep2Body"] = "It's in the One-time setup panel. Follow the log — nothing gets downloaded.",
        ["GuideWindowsNote"] = "Windows may ask once: SmartScreen → More info → Run anyway, then allow the UAC prompt.",
        ["GuideStep3Title"] = "If it asks for a restart",
        ["GuideStep3Body"] = "If the log says pending reboot, unplug the iPhone, wait 5 seconds, and plug it back in unlocked. Still no answer? Restart Windows once.",
        ["GuideStep4Title"] = "Press Start",
        ["GuideStep4Body"] = "About 19 seconds in our testing to reach Connected.",
        ["GuideStep5Title"] = "Check the internet on the phone",
        ["GuideStep5Body"] = "Open any web page. If it loads, you're done — the internet is coming from this PC.",
        ["GuideStep6Title"] = "Stop before unplugging",
        ["GuideStep6Body"] = "Press Stop first, then pull the cable.",
        ["GuideStuckTitle"] = "If something gets stuck",
        ["GuideStuckBody"] = "Don't unplug yet. Press Copy report in the Log panel and paste it when you ask for help.",

        ["DriverBusyInstall"] = "Installing the driver… don't unplug the iPhone.",
        ["DriverBusyUninstall"] = "Removing the driver…",
        ["DriverNeedsPhone"] = "Plug the iPhone in first. Setup attaches the filter to the device that's plugged in, so without one it doesn't know which device to change.",
        ["DriverNeedsAdmin"] = "The driver buttons need administrator rights. Close this app, open it again, and choose Yes on the Windows prompt.",
        ["UninstallMissing"] = "Uninstall.ps1 isn't in the engine folder. Check the project folder and try again.",
        ["UninstallConfirmTitle"] = "Remove the iPhone driver?",
        ["UninstallConfirmBody"] = "This undoes the whole setup: internet sharing (ICS) is turned off, the libusb filter is detached from the iPhone, Apple's filter is restored, the usbccgp settings are removed, and the libusb0 service and driver file are deleted.\n\nPhoto import over the cable will work again afterwards. The iPhone can stay plugged in; its device is restarted at the end, and restarting Windows usually isn't needed. The USB Share app itself isn't deleted, but it won't be able to share internet until the driver is installed again.",
        ["NoteDriverInstallStart"] = "Installing the driver through Setup.ps1 (built-in path, no Python).",
        ["NoteDriverInstallOk"] = "Driver installed, and the iPhone is reachable through the built-in helper.",
        ["NoteDriverInstallFail"] = "Setup failed (exit {0}). The log line above names the cause. If the filter installed but the iPhone did not answer yet, unplug it, wait 5 seconds, plug it back in unlocked, then press Install driver again - repeating it is safe.",
        ["NoteDriverUninstallStart"] = "Removing the driver through Uninstall.ps1.",
        ["NoteDriverUninstallOk"] = "Driver removed. Photo import over the cable should be back; the status on the right has been refreshed.",
        ["NoteDriverUninstallFail"] = "Uninstall finished with exit {0}. Check the log above and the status on the right before trying again.",
        ["NoteDriverCancelled"] = "Cancelled. Nothing was changed.",
        ["NoteRebootRequired"] = "Windows is holding the iPhone pending a system reboot, usually after the driver was removed and installed again. The filter and its service can look healthy, but Windows refuses to activate the new driver stack, so waiting or repeating won't get through it. Restart Windows once, plug the iPhone back in unlocked, then try again - that's the fix that always works. Unplugging the iPhone, waiting a full 5 seconds, and plugging it back in sometimes clears the status by itself, so that's worth trying first if restarting right now is in the way.",
        ["NoteRebootSessionStopped"] = "The session was stopped so the watchdog doesn't keep repeating an attempt that can't succeed. After Windows restarts, or after the iPhone has been unplugged and plugged back in with the status clear, press Start again.",

        ["SectionSettings"] = "Settings",
        ["LabelLanguage"] = "Language",
        ["LabelTheme"] = "Theme",
        ["AutoReconnect"] = "Reconnect automatically",
        ["AutoReconnectHint"] = "Recover on its own after an iOS reset, no unplugging.",
        ["AutoStart"] = "Start when the app opens",
        ["AutoStartHint"] = "The session starts as soon as USB Share opens.",

        ["SectionLog"] = "Log",
        ["LogAutoScroll"] = "Auto-scroll",
        ["LogCopy"] = "Copy",
        ["LogExport"] = "Export",
        ["LogClear"] = "Clear",
        ["LogShow"] = "Show log",
        ["LogHide"] = "Collapse log",
        ["Diagnostics"] = "Diagnostics",
        ["CopyDiagnostics"] = "Copy report",
        ["NoteLogCopied"] = "Log copied to the clipboard.",
        ["NoteDiagnosticsCopied"] = "Diagnostic report copied. Just paste it into your message.",
        ["NoteLogExported"] = "Log exported to {0}",

        ["CauseNone"] = "nothing wrong",
        ["CausePhoneUnplugged"] = "the iPhone was unplugged",
        ["CauseAdapterVanished"] = "the USB adapter vanished while the iPhone stayed, the classic iOS reset",
        ["CauseAdapterIdentityChanged"] = "the adapter came back with a new name or GUID",
        ["CauseAdapterDown"] = "the adapter exists but isn't up",
        ["CauseIcsLost"] = "internet sharing (ICS) came off",
        ["CauseUplinkLost"] = "the PC lost its own internet",
        ["CauseLeaseLost"] = "the iPhone hasn't received a DHCP address for a long time",

        ["NoteStarted"] = "Session started. Waiting for the iPhone.",
        ["NotePhoneAppeared"] = "iPhone detected: {0}",
        ["NoteConnectingFull"] = "Running the engine's connection sequence.",
        ["NoteConnected"] = "Connected through {0}. iPhone address {1}.",
        ["NoteReconnected"] = "Back online (reconnect {0} this session). The cable never had to move.",
        ["NoteBlip"] = "Just a blip: {0} bad checks, then healthy again. Nothing was changed.",
        ["NoteSuspectDrop"] = "Bad check: {0}. Waiting for repeated evidence before calling it a drop.",
        ["NoteDropConfirmed"] = "Drop confirmed after repeated checks: {0}.",
        ["NotePhoneUnplugged"] = "The iPhone is gone. ICS stays as it is; the session waits for the cable to come back.",
        ["NoteRecoverFull"] = "Recovering with the engine's full sequence.",
        ["NoteRecoverIcs"] = "The adapter is still healthy, so only ICS gets set up again.",
        ["NoteOperationFailed"] = "The engine reported failure. Next attempt in {0} seconds.",
        ["NoteConfirmTimeout"] = "The engine finished, but the path never proved itself. Trying again in {0} seconds.",
        ["NoteRetryNow"] = "Recovery attempt {0}.",
        ["NoteUplinkGone"] = "The PC lost its internet. The iPhone won't be touched; waiting for the source to return.",
        ["NoteUplinkBack"] = "The PC's internet is back through {0}.",
        ["NoteAutoReconnectOff"] = "Automatic reconnection is off, so the drop is only being reported.",
        ["NoteAdapterAdopted"] = "The adapter changed identity to {0}, but the path is intact. Adopted without a hiccup.",
        ["NoteProblemStillTrying"] = "Several attempts have failed. Still trying every minute while the iPhone stays plugged in.",
        ["NoteStopping"] = "Stopping the session and returning the USB settings to a safe state.",
        ["NoteStopped"] = "Session stopped.",
        ["NoteEngineFound"] = "Engine: {0}",
        ["NoteEngineMissing"] = "USB-Share.ps1 wasn't found. Put USBShare.exe in the project folder.",
        ["NoteEngineBundleFail"] = "The built-in engine couldn't be extracted to the data folder: {0}. Check disk space and permissions on %LOCALAPPDATA%\\UsbShare, then reopen the app.",
        ["NoteProbeFailed"] = "A probe failed or timed out ({0}). The next check still runs.",
        ["NoteDiagnosticsRunning"] = "Running a full probe, including loading libusb0.dll through the built-in helper. This can take a few seconds.",
        ["NoteDiagnosticsDone"] = "Full probe finished.",
        ["NoteSetupLaunched"] = "Setup.ps1 opened in an administrator PowerShell window.",
        ["NoteBusy"] = "The engine is busy. Wait for the running operation to finish.",
        ["NoteDemo"] = "Demo mode: sample data, the engine isn't running.",

        ["UacDeclinedTitle"] = "USB Share needs administrator rights",
        ["UacDeclinedBody"] = "That Windows prompt was declined, so the app opened in a limited state. The iPhone mode switch and internet sharing both change drivers and network settings, and Windows only allows that for administrators.\n\nYou can still see status and the log here. To actually share internet, close this app, open it again, and choose Yes on the Windows prompt. It appears once per launch, reconnects included.",
        ["ErrorTitle"] = "USB Share — something went wrong",


        ["StageEngineStart"] = "Starting the engine…",
        ["StagePrepare"] = "Checking the iPhone and the internet source…",
        ["StageResetUsb"] = "Returning the iPhone to its initial USB mode — waiting for Windows to register the device again…",
        ["StageWaitFilter"] = "Waiting for the libusb filter to answer…",
        ["StageRepairFilter"] = "The filter isn't answering yet, so its driver is being checked and repaired…",
        ["StageModeSwitch"] = "Asking the iPhone to switch to USB network mode…",
        ["StageWaitAdapter"] = "Waiting for Windows to bring up the iPhone's USB adapter…",
        ["StageIcs"] = "Setting up internet sharing (ICS) — this part is Windows being slow…",
        ["StageBounce"] = "Restarting the USB link so the iPhone asks for a new address…",
        ["StageDhcp"] = "Waiting for the iPhone to get a DHCP address…",
        ["StageConfirm"] = "Checking the path is really intact…",
        ["StageCancelOperation"] = "Stopping the running operation first…",
        ["StageStopIcs"] = "Turning internet sharing (ICS) off and verifying it's off…",
        ["StageStopIndex"] = "Returning the USB settings to their safe value…",
        ["StageElapsed"] = "{0} s",
        ["NoteTimingConnecting"] = "Timing: connected in {0} s from pressing Start. The timing: lines above break it down by stage.",
        ["NoteTimingRecovering"] = "Timing: recovered in {0} s from the start of the repair. The timing: lines above break it down by stage.",
        ["NoteTimingStopping"] = "Timing: stopped in {0} s from pressing Stop.",
        ["NoteStopFailed"] = "The engine says the stop wasn't clean (exit {0}). The log above names what's left; press Start and Stop again, or run Diagnostics.",
        ["NoteCachedProbe"] = "The iPhone was already there in the check {0} s ago, so the engine starts right away without another probe. It still checks for itself before touching anything.",
        ["DiagTitle"] = "USB Share diagnostic report",
        ["DiagProbe"] = "Last probe",
        ["DiagNoProbe"] = "no probe yet",
        ["DiagLog"] = "Last 100 log lines",
        ["CreditFooter"] = "Original project by 0xaander (formerly Baksa) · this PC version is Lumskilat's fork · MIT",
        ["About"] = "About",
        ["AboutTitle"] = "About USB Share",
        ["TipAbout"] = "Who made what, and the licence",
        ["AboutOriginalTitle"] = "The original project — 0xaander",
        ["AboutOriginalBody"] = "The core technique is the work of the author who now goes by 0xaander (formerly Baksa, 0xbaksa): the CDC-NCM mode switch that makes the iPhone appear as a USB Ethernet adapter, the usbccgp settings that carry that NCM function to the Windows driver, ICS, and the order the steps have to happen in. Without that work this app wouldn't exist.",
        ["AboutOriginalLink"] = "Original repository on GitHub",
        ["AboutForkTitle"] = "This PC version — Lumskilat's fork",
        ["AboutForkBody"] = "What you're using is Lumskilat's fork. It adds internet from wired LAN and USB Wi-Fi adapters, not just a laptop's built-in Wi-Fi; this glass GUI with a watchdog that reconnects by itself, statistics, and a log; a native iPhone mode helper, so Python isn't needed any more; and self-contained portable and setup packages.",
        ["AboutForkLink"] = "Fork repository on GitHub",
        ["AboutSynacktivTitle"] = "Synacktiv — Florian Le Minoux",
        ["AboutSynacktivBody"] = "The 2024 research that reverse-engineered the mode switch, the CDC-NCM configuration, and the dual-interface behaviour in iOS 16/17. This whole project stands on that article.",
        ["AboutSynacktivLink"] = "iOS: a journey in the USB networking stack",
        ["AboutLibusbTitle"] = "libusb-win32 1.4.0.2",
        ["AboutLibusbBody"] = "The signed filter driver (Stephan Meyer, Travis Robinson, Peter Dons Tychsen, and others) that lets the mode switch request be sent without replacing Apple's driver. Carried unmodified: the library and installer are LGPL v3, the kernel driver is GPL v3, and the matching upstream source for exactly that release travels beside the engine the app extracts.",
        ["AboutLibusbLink"] = "libusb-win32 on GitHub",
        ["AboutLicenseTitle"] = "Licence",
        ["AboutLicenseBody"] = "USB Share is MIT licensed. The original author's copyright line stays exactly as it was, even though the name is 0xaander now; the second line marks this fork's modifications. The full text is in LICENSE, with the details in THIRD_PARTY_NOTICES.md, and both travel inside the app.",
        ["AboutClose"] = "Close",
        ["AboutLinkFailed"] = "That link couldn't be opened. The address is:",
    };
}
