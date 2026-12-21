using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using UsbShare;
using UsbShare.Core;

namespace UsbShareSetup;

/// <summary>
/// Self-test tanpa desktop dan tanpa menyentuh pemasangan sungguhan.
///
/// Yang diperiksa adalah hal-hal yang gagal diam-diam: kunci registry yang
/// harus sama dengan Inno, flag senyap yang tidak boleh terbaca longgar,
/// pertanyaan driver dengan deteksi yang disimulasikan (driver sungguhan
/// tidak dipasang demi tes), tukaran folder dan rollback-nya, kunci bahasa
/// yang harus berpasangan, dan XAML yang benar-benar bisa di-layout di kedua
/// bahasa. Uji pasang-copot sungguhannya terpisah dan dijalankan di PC.
/// </summary>
public static class SelfTest
{
    private static int _passed;
    private static int _failed;
    private static readonly List<string> Lines = new();

    private static void Check(string name, bool condition, string detail = "")
    {
        if (condition) { _passed++; Lines.Add($"PASS  {name}"); }
        else { _failed++; Lines.Add($"FAIL  {name}  {detail}"); }
    }

    public static int Run(Options options)
    {
        try
        {
            Arguments();
            DriverLogic();
            Paths();
            RegistryShape();
            Languages();
            FolderSwap();
            DataCleanupShape();
            PayloadShape();
            Windows();
        }
        catch (Exception ex)
        {
            Check("self-test tidak meledak", false, ex.ToString());
        }

        Lines.Add("");
        Lines.Add($"{_passed} lulus, {_failed} gagal");
        var path = options.LogPath ?? Path.Combine(Path.GetTempPath(), "usbshare-setup-selftest.log");
        File.WriteAllLines(path, Lines);
        return _failed == 0 ? 0 : 1;
    }

    private static void Arguments()
    {
        var silent = Options.Parse(new[]
            { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/DIR=C:\\Program Files\\USB Share", "/TASKS=desktopicon" });
        Check("senyap Inno terbaca", silent.Silent && silent.SuppressMessageBoxes);
        Check("/DIR= dengan spasi utuh", silent.Directory == @"C:\Program Files\USB Share", silent.Directory ?? "-");
        Check("/TASKS=desktopicon menyalakan desktop", silent.DesktopIcon && silent.StartMenu);

        Check("/S juga senyap", Options.Parse(new[] { "/S" }).Silent);
        Check("desktop mati secara bawaan", !Options.Parse(Array.Empty<string>()).DesktopIcon);
        Check("Start Menu menyala secara bawaan", Options.Parse(Array.Empty<string>()).StartMenu);
        Check("/STARTMENU=0 mematikan", !Options.Parse(new[] { "/STARTMENU=0" }).StartMenu);
        Check("/TASKS=!desktopicon mematikan",
            !Options.Parse(new[] { "/TASKS=!desktopicon" }).DesktopIcon);
        Check("/NOICONS mematikan keduanya",
            Options.Parse(new[] { "/NOICONS" }) is { StartMenu: false, DesktopIcon: false });

        // Yang paling penting di sini: hanya "1" persis yang berarti ya.
        Check("/REMOVEDRIVER=1 berarti ya", Options.Parse(new[] { "/REMOVEDRIVER=1" }).RemoveDriver);
        Check("/REMOVEDRIVER=true bukan ya", !Options.Parse(new[] { "/REMOVEDRIVER=true" }).RemoveDriver);
        Check("/REMOVEDRIVER kosong bukan ya", !Options.Parse(new[] { "/REMOVEDRIVER=" }).RemoveDriver);
        Check("/REMOVEDRIVER=0 bukan ya", !Options.Parse(new[] { "/REMOVEDRIVER=0" }).RemoveDriver);
        Check("tanpa flag, driver tidak disentuh", !Options.Parse(new[] { "/VERYSILENT" }).RemoveDriver);

        Check("/LANG=en", Options.Parse(new[] { "/LANG=en" }).Language == "en");
        Check("/LANG=id-ID dinormalkan", Options.Parse(new[] { "/LANG=id-ID" }).Language == "id");
        Check("bahasa aneh diabaikan", Options.Parse(new[] { "/LANG=xx" }).Language is null);
        Check("argumen aneh dicatat", Options.Parse(new[] { "/APA" }).Unknown.Count == 1);

        var handed = Options.Parse(new[] { "--uninstall", "/VERYSILENT", "/REMOVEDRIVER=1", "/LANG=en" })
            .ToTempUninstallArguments(@"C:\Program Files\USB Share", 4242);
        var again = Options.Parse(SplitArguments(handed));
        Check("serah terima ke salinan Temp bolak-balik utuh",
            again is { Uninstall: true, FromTemp: true, Silent: true, RemoveDriver: true, WaitPid: 4242 } &&
            again.AppDir == @"C:\Program Files\USB Share" && again.Language == "en", handed);
    }

    /// <summary>Pemecah argumen sederhana yang menghormati tanda kutip.</summary>
    private static string[] SplitArguments(string line)
    {
        var parts = new List<string>();
        var current = "";
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (c == ' ' && !quoted) { if (current.Length > 0) parts.Add(current); current = ""; }
            else current += c;
        }
        if (current.Length > 0) parts.Add(current);
        return parts.ToArray();
    }

    private static void DriverLogic()
    {
        // Deteksi disimulasikan. Di PC pembuatnya layanan libusb tidak ada,
        // dan memasang driver sungguhan demi tes bukan pilihan.
        Check("tidak ada driver, tidak ada pertanyaan",
            !Engine.ShouldRemoveDriver(false, false, true, true));
        Check("senyap tanpa flag tidak mencopot driver",
            !Engine.ShouldRemoveDriver(true, true, false, true));
        Check("senyap dengan /REMOVEDRIVER=1 mencopot",
            Engine.ShouldRemoveDriver(true, true, true, false));
        Check("interaktif mengikuti centang user",
            Engine.ShouldRemoveDriver(true, false, false, true) &&
            !Engine.ShouldRemoveDriver(true, false, true, false));
    }

    private static void Paths()
    {
        Check("folder bawaan Program Files",
            Engine.DefaultDirectory.EndsWith(@"Program Files\USB Share", StringComparison.OrdinalIgnoreCase),
            Engine.DefaultDirectory);
        Check("shortcut desktop di desktop bersama",
            Engine.DesktopShortcut.Contains(@"\Public\Desktop\", StringComparison.OrdinalIgnoreCase),
            Engine.DesktopShortcut);
        Check("Start Menu bersama",
            Engine.StartMenuGroup.Contains(@"\ProgramData\", StringComparison.OrdinalIgnoreCase),
            Engine.StartMenuGroup);
        Check("folder normal diterima",
            Engine.IsUsableDirectory(@"C:\Program Files\USB Share", out var ok) && ok == @"C:\Program Files\USB Share");
        Check("akar drive ditolak", !Engine.IsUsableDirectory(@"C:\", out _));
        Check("folder Windows ditolak",
            !Engine.IsUsableDirectory(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "USB Share"), out _));
        Check("kosong ditolak", !Engine.IsUsableDirectory("  ", out _));
        Check("garis miring akhir dibuang",
            Engine.IsUsableDirectory(@"D:\Aplikasi\USB Share\", out var trimmed) &&
            trimmed == @"D:\Aplikasi\USB Share");
    }

    private static void RegistryShape()
    {
        Check("kunci registry sama persis dengan Inno",
            Engine.UninstallKey ==
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{69B17B49-07C0-460D-8081-0FDF085875EA}_is1");
        var values = Engine.RegistryValues("1.5.0", @"C:\Program Files\USB Share", 210_000_000);
        Check("publisher Lumskilat", (string)values["Publisher"] == "Lumskilat");
        Check("URL menunjuk repo fork, bukan profil",
            (string)values["URLInfoAbout"] ==
            "https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc");
        Check("komentar menyebut penulis asli dan fork",
            ((string)values["Comments"]).Contains("0xaander") &&
            ((string)values["Comments"]).Contains("Lumskilat"));
        Check("UninstallString berkutip dan berargumen",
            (string)values["UninstallString"] ==
            "\"C:\\Program Files\\USB Share\\USBShare-Uninstall.exe\" --uninstall",
            (string)values["UninstallString"]);
        var quiet = (string)values["QuietUninstallString"];
        Check("QuietUninstallString benar-benar senyap",
            quiet.Contains("/VERYSILENT") && quiet.Contains("/SUPPRESSMSGBOXES"));
        Check("QuietUninstallString tidak menyentuh driver", !quiet.Contains("REMOVEDRIVER"));
        Check("EstimatedSize dalam KB", (int)values["EstimatedSize"] == 210_000_000 / 1024);
        Check("InstallLocation berakhiri garis miring",
            ((string)values["InstallLocation"]).EndsWith('\\'));
        Check("NoModify dan NoRepair", (int)values["NoModify"] == 1 && (int)values["NoRepair"] == 1);
        Check("ikon menunjuk aplikasi",
            ((string)values["DisplayIcon"]).EndsWith("USBShare.exe", StringComparison.Ordinal));
    }

    private static void Languages()
    {
        var id = Strings.Indonesian.Keys.OrderBy(k => k).ToList();
        var en = Strings.English.Keys.OrderBy(k => k).ToList();
        Check("kunci wizard ID dan EN sama persis", id.SequenceEqual(en),
            string.Join(",", id.Except(en).Concat(en.Except(id))));
        Check("tidak ada teks wizard kosong",
            Strings.Indonesian.Values.Concat(Strings.English.Values).All(v => !string.IsNullOrWhiteSpace(v)));

        // Kredit datang dari kamus aplikasi. Kalau kunci About* pernah hilang
        // di sana, halaman lisensi akan menampilkan nama kuncinya, jadi itu
        // diperiksa di sini, bukan ditemukan user.
        string[] creditKeys =
        {
            "CreditFooter", "AboutOriginalTitle", "AboutOriginalBody", "AboutOriginalLink",
            "AboutForkTitle", "AboutForkBody", "AboutForkLink", "AboutSynacktivTitle",
            "AboutSynacktivBody", "AboutSynacktivLink", "AboutLibusbTitle", "AboutLibusbBody",
            "AboutLibusbLink",
        };
        foreach (var language in new[] { "id", "en" })
        {
            var loc = new Loc();
            loc.SetLanguage(language);
            Check($"kredit aplikasi lengkap ({language})",
                creditKeys.All(k => loc[k] != k && loc[k].Length > 3));
            Check($"kaki kredit menyebut kedua penulis ({language})",
                loc["CreditFooter"].Contains("0xaander") && loc["CreditFooter"].Contains("Lumskilat"));
        }

        var license = Payload.LicenseText();
        Check("LICENSE memuat baris penulis asli apa adanya",
            license.Contains(Credits.LicenseLineOriginal));
        Check("LICENSE memuat baris modifikasi fork", license.Contains(Credits.LicenseLineFork));
        Check("LICENSE teks MIT penuh, bukan ringkasan",
            license.Contains("Permission is hereby granted") && license.Contains("THE SOFTWARE IS PROVIDED"));
        Check("tautan kredit empat dan https",
            Credits.Links.Count == 4 && Credits.Links.All(u => u.StartsWith("https://", StringComparison.Ordinal)));
    }

    private static void FolderSwap()
    {
        var root = Path.Combine(Path.GetTempPath(), "usbshare-setup-test-" + Guid.NewGuid().ToString("N")[..8]);
        var log = new Log(null);
        try
        {
            var target = Path.Combine(root, "USB Share");
            var staging = Path.Combine(root, ".staging");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "USBShare.exe"), "baru");

            var backup = Engine.SwapIn(staging, target, "t1", log);
            Check("tukaran segar tanpa cadangan",
                backup is null && File.ReadAllText(Path.Combine(target, "USBShare.exe")) == "baru");

            // Upgrade: yang lama disimpan, file buatan sendiri dipertahankan,
            // sisa Inno tidak.
            File.WriteAllText(Path.Combine(target, "catatan-saya.txt"), "milik user");
            File.WriteAllText(Path.Combine(target, "unins000.exe"), "sisa inno");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "USBShare.exe"), "lebih baru");
            backup = Engine.SwapIn(staging, target, "t2", log);
            Check("upgrade menyimpan yang lama", backup is not null && Directory.Exists(backup));
            Engine.PreserveExtras(backup!, target, log);
            Check("file buatan sendiri selamat dari upgrade",
                File.Exists(Path.Combine(target, "catatan-saya.txt")));
            Check("uninstaller Inno lama tidak ikut",
                !File.Exists(Path.Combine(target, "unins000.exe")));
            Check("aplikasi baru yang berlaku",
                File.ReadAllText(Path.Combine(target, "USBShare.exe")) == "lebih baru");

            // Rollback: staging yang tidak ada harus mengembalikan yang lama,
            // bukan meninggalkan folder kosong yang mengaku terpasang.
            var threw = false;
            try { Engine.SwapIn(Path.Combine(root, ".tidak-ada"), target, "t3", log); }
            catch { threw = true; }
            Check("tukaran gagal melempar", threw);
            Check("rollback mengembalikan folder lama utuh",
                File.Exists(Path.Combine(target, "USBShare.exe")) &&
                File.Exists(Path.Combine(target, "catatan-saya.txt")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* Temp */ }
        }
    }

    private static void DataCleanupShape()
    {
        var root = Path.Combine(Path.GetTempPath(), "usbshare-setup-data-" + Guid.NewGuid().ToString("N")[..8]);
        var log = new Log(null);
        try
        {
            var local = Path.Combine(root, "AppData", "Local");
            Directory.CreateDirectory(Path.Combine(local, "UsbShare", "engine", "1.5.0"));
            File.WriteAllText(Path.Combine(local, "UsbShare", "settings.json"), "{}");
            Directory.CreateDirectory(Path.Combine(local, "Temp", ".net", "USBShare"));
            Directory.CreateDirectory(Path.Combine(local, "Temp", ".net", "USBShare-Setup"));
            File.WriteAllText(Path.Combine(local, "Temp", "usbshare-mode-123.txt"), "x");
            File.WriteAllText(Path.Combine(local, "Temp", "libusb-win32-bin-1.4.0.2.zip"), "x");
            // Milik orang lain. Polanya tidak boleh selebar ini.
            File.WriteAllText(Path.Combine(local, "Temp", "dokumen-penting.txt"), "jangan");
            Directory.CreateDirectory(Path.Combine(local, "AplikasiLain"));

            Engine.DeleteDataForLocal(local, log);
            Check("folder data hilang", !Directory.Exists(Path.Combine(local, "UsbShare")));
            Check("ekstraksi .NET aplikasi dan setup hilang",
                !Directory.Exists(Path.Combine(local, "Temp", ".net", "USBShare")) &&
                !Directory.Exists(Path.Combine(local, "Temp", ".net", "USBShare-Setup")));
            Check("sisa Temp engine hilang",
                !File.Exists(Path.Combine(local, "Temp", "usbshare-mode-123.txt")) &&
                !File.Exists(Path.Combine(local, "Temp", "libusb-win32-bin-1.4.0.2.zip")));
            Check("file Temp orang lain tidak disentuh",
                File.Exists(Path.Combine(local, "Temp", "dokumen-penting.txt")));
            Check("aplikasi lain tidak disentuh", Directory.Exists(Path.Combine(local, "AplikasiLain")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* Temp */ }
        }
    }

    private static void PayloadShape()
    {
        var payload = Payload.OpenEmbedded();
        if (payload is null)
        {
            Lines.Add("SKIP  payload (build dev tanpa payload)");
            return;
        }
        var info = payload.Info;
        Check("payload empat file", info.Files.Count == 4,
            string.Join(",", info.Files.Select(f => f.Name)));
        Check("payload memuat aplikasi dan lisensinya",
            info.Files.Any(f => f.Name == "USBShare.exe") &&
            info.Files.Any(f => f.Name == "LICENSE") &&
            info.Files.Any(f => f.Name == "THIRD_PARTY_NOTICES.md"));
        Check("semua hash payload berbentuk SHA-256",
            info.Files.All(f => f.Sha256.Length == 64));
        Check("runtime dibagi, bukan dibawa dua kali",
            info.SharedEntries > 300 && info.SharedBytes > 100_000_000,
            $"{info.SharedEntries} entri, {info.SharedBytes} byte");
        var exe = info.Files.First(f => f.Name == info.Exe);
        Check("segmen rakitan di dalam exe",
            info.ExeSegments.All(s => s.Offset >= 0 && s.Offset + s.Size <= exe.Bytes));
        Check("segmen tidak tumpang tindih",
            info.ExeSegments.OrderBy(s => s.Offset)
                .Zip(info.ExeSegments.OrderBy(s => s.Offset).Skip(1))
                .All(p => p.First.Offset + p.First.Size <= p.Second.Offset));
        Check("publisher dan URL payload benar",
            info.Publisher == "Lumskilat" && info.SupportUrl == Credits.ForkRepoUrl &&
            info.OriginalUrl == Credits.OriginalRepoUrl);

        // Bundle setup sendiri harus benar-benar memuat entri yang dijanjikan
        // resepnya. Ini yang gagal kalau runtime-nya pernah berganti.
        var self = File.ReadAllBytes(Environment.ProcessPath!);
        try
        {
            var bundle = Bundle.Read(self);
            var missing = info.ExeSegments.Where(s => s.BundleEntry is not null)
                .Where(s => bundle.Find(s.BundleEntry!) is null).ToList();
            Check("semua entri runtime yang dijanjikan ada di setup ini",
                missing.Count == 0, string.Join(",", missing.Take(3).Select(m => m.BundleEntry)));
            Check("ukuran entri runtime cocok dengan resepnya",
                info.ExeSegments.Where(s => s.BundleEntry is not null)
                    .All(s => bundle.Find(s.BundleEntry!)!.Size == s.Size));
        }
        catch (Exception ex)
        {
            // Build dev bukan single-file, jadi tidak ada bundle untuk dibaca.
            Lines.Add($"SKIP  bundle setup sendiri ({ex.Message})");
        }
    }

    private static void Windows()
    {
        var app = new Application();
        app.Resources.MergedDictionaries.Add(ThemeManager.LoadDictionary(GlassTheme.Gelap));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("Styles.xaml", UriKind.Relative),
        });

        foreach (var language in new[] { "id", "en" })
        foreach (var page in new[] { "welcome", "license", "location", "progress", "finish", "uninstall" })
        {
            Strings.SetLanguage(language);
            var options = Options.Parse(new[] { "--demo", "--page=" + page, "--lang=" + language });
            var window = new SetupWindow(options, new Log(null), Payload.OpenEmbedded());
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(800, 620));
            content.Arrange(new Rect(0, 0, 800, 620));
            content.UpdateLayout();
            Check($"halaman {page} ter-layout ({language})",
                content.ActualWidth > 0 && content.ActualHeight > 0);
            window.Close();
        }

        // Tema terang juga, karena brush yang hilang hanya ketahuan saat
        // kamusnya ditukar.
        ThemeManager.Apply(GlassTheme.Terang);
        var light = new SetupWindow(Options.Parse(new[] { "--demo", "--page=license" }),
            new Log(null), Payload.OpenEmbedded());
        var lightContent = (FrameworkElement)light.Content;
        lightContent.Measure(new Size(800, 620));
        lightContent.Arrange(new Rect(0, 0, 800, 620));
        lightContent.UpdateLayout();
        Check("tema terang ter-layout", lightContent.ActualWidth > 0);
        light.Close();
        ThemeManager.Apply(GlassTheme.Gelap);
        MotionChecks();
    }

    /// <summary>
    /// Gerakannya dimainkan, bukan dibaca. Tween menerima nilai t langsung
    /// lewat jalur Apply yang sama dengan jam sungguhan, jadi arah, urutan
    /// pudar, dan keadaan sesudah klik cepat bisa diperiksa tanpa desktop
    /// dan tanpa menunggu. Yang tidak dibuktikan di sini adalah rasanya di
    /// layar; itu urusan tangkapan jendela sungguhan.
    /// </summary>
    private static void MotionChecks()
    {
        // Saklar Windows: satu saja mati berarti tidak ada gerakan.
        Check("reduced motion mati kalau Windows mengizinkan semuanya",
            !Motion.DecideReduced(true, true, true, false));
        Check("animasi Windows mati berarti reduced",
            Motion.DecideReduced(false, true, true, false));
        Check("MinAnimate lama yang mati juga berarti reduced",
            Motion.DecideReduced(true, false, true, false));
        Check("transparansi mati berarti reduced",
            Motion.DecideReduced(true, true, false, false));
        Check("high contrast menang atas segalanya",
            Motion.DecideReduced(true, true, true, true));
        Check("durasi tetap di dalam batas yang diminta",
            Motion.PageMs >= 220 && Motion.PageMs <= 300 &&
            Motion.WindowOutMs >= 150 && Motion.WindowOutMs <= 200 &&
            Motion.WindowMinimizeMs >= 150 && Motion.WindowMinimizeMs <= 200,
            $"halaman {Motion.PageMs} ms, tutup {Motion.WindowOutMs} ms, minimize {Motion.WindowMinimizeMs} ms");

        Strings.SetLanguage("id");
        var window = new SetupWindow(Options.Parse(new[] { "--demo", "--page=welcome" }),
            new Log(null), Payload.OpenEmbedded());
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(800, 620));
        content.Arrange(new Rect(0, 0, 800, 620));
        content.UpdateLayout();
        var pages = window.Pages;
        var welcome = window.PageElement(SetupWindow.Page.Welcome);
        var license = window.PageElement(SetupWindow.Page.License);
        var location = window.PageElement(SetupWindow.Page.Location);
        double X(FrameworkElement e) => ((TranslateTransform)e.RenderTransform).X;

        // Maju: yang baru dari kanan, yang lama pergi ke kiri, dan yang lama
        // selalu lebih redup daripada yang baru begitu mereka berpapasan.
        pages.TransitionTo(license, direction: 1);
        pages.SeekForDemo(0.25);
        Check("Next: halaman baru masuk dari kanan, yang lama pergi ke kiri",
            X(license) > 0 && X(welcome) < 0, $"masuk {X(license):0.0}, pergi {X(welcome):0.0}");
        Check("Next: dua halaman teks tidak pernah sama-sama kuat",
            welcome.Opacity < 0.12 && license.Opacity > welcome.Opacity && license.Opacity < 0.5,
            $"lama {welcome.Opacity:0.00}, baru {license.Opacity:0.00}");
        pages.SeekForDemo(0.5);
        Check("Next: halaman lama sudah hilang di tengah jalan", welcome.Opacity == 0);
        pages.FinishNow();
        Check("Next selesai: tepat satu halaman, bersih tanpa sisa transform",
            pages.VisibleCount == 1 && ReferenceEquals(pages.Current, license) &&
            license.Opacity == 1 && X(license) == 0 && license.IsHitTestVisible);

        pages.TransitionTo(welcome, direction: -1);
        pages.SeekForDemo(0.25);
        Check("Back: arahnya kebalikan Next persis",
            X(welcome) < 0 && X(license) > 0, $"masuk {X(welcome):0.0}, pergi {X(license):0.0}");
        pages.FinishNow();

        // Klik cepat beruntun, termasuk berbalik arah di tengah. Yang dijaga:
        // tidak pernah tiga halaman, dan akhirnya tepat satu yang diminta
        // klik terakhir.
        pages.TransitionTo(license, direction: 1);
        pages.TransitionTo(location, direction: 1);
        Check("klik cepat menyelesaikan transisi lama, bukan menumpuknya",
            pages.VisibleCount == 2 && welcome.Visibility == Visibility.Collapsed &&
            ReferenceEquals(pages.Current, location));
        pages.TransitionTo(license, direction: -1);
        pages.TransitionTo(welcome, direction: -1);
        pages.TransitionTo(license, direction: 1);
        pages.FinishNow();
        Check("lima klik beruntun berakhir di satu halaman yang benar",
            pages.VisibleCount == 1 && ReferenceEquals(pages.Current, license) &&
            license.Opacity == 1 && X(license) == 0);
        pages.TransitionTo(license, direction: 1);
        Check("meminta halaman yang sudah tampil tidak menggerakkan apa pun",
            pages.VisibleCount == 1 && !pages.IsAnimating);

        var error = window.PageElement(SetupWindow.Page.Error);
        pages.TransitionTo(error, direction: 0);
        pages.SeekForDemo(0.3);
        Check("halaman gagal memudar saja, tidak bergeser seperti langkah",
            X(error) == 0 && X(license) == 0);
        pages.FinishNow();

        // Bahasa: diganti saat tidak terlihat, dan klik bolak-balik yang
        // cepat tidak pernah menampilkan bahasa antara.
        var probe = new Border();
        var language = new LanguageTransition(new FrameworkElement[] { probe });
        var swaps = new List<string>();
        language.Request(() => swaps.Add("en"));
        language.Request(() => swaps.Add("id"));
        language.SeekForDemo(0.18);
        Check("bahasa belum diganti selagi teksnya masih terlihat",
            swaps.Count == 0 && probe.Opacity is > 0 and < 1, $"opasitas {probe.Opacity:0.00}");
        language.SeekForDemo(0.6);
        Check("klik bahasa beruntun hanya mengganti ke tujuan terakhir",
            swaps.Count == 1 && swaps[0] == "id" && probe.Opacity is > 0 and < 1);
        language.FinishNow();
        Check("bahasa selesai pada opasitas penuh", probe.Opacity == 1);

        // Pil-nya diukur dari tombol sungguhan di jendela ini.
        var pill = window.PillMotion;
        pill.MoveTo(0, animate: false);
        var idX = pill.ThumbX;
        pill.MoveTo(1);
        pill.SeekForDemo(0.5);
        var midX = pill.ThumbX;
        pill.SeekForDemo(1);
        Check("pil bahasa bergeser ke tombol lain, bukan berkedip ke sana",
            pill.ThumbWidth > 0 && midX > idX && pill.ThumbX > midX,
            $"ID {idX:0.0}, tengah {midX:0.0}, EN {pill.ThumbX:0.0}, lebar {pill.ThumbWidth:0.0}");

        // Lapis hover benar-benar ada di template-nya. Template yang
        // kehilangan lapisnya gagal diam-diam: tombolnya tetap tampil, hanya
        // tidak pernah bereaksi.
        var primary = (Button)window.FindName("PrimaryButton");
        var close = (Button)window.FindName("CloseButton");
        primary.ApplyTemplate();
        close.ApplyTemplate();
        Check("tombol utama dan tombol tutup punya lapis hover dan tekan",
            primary.Template.FindName("HoverLayer", primary) is FrameworkElement { Opacity: 0 } &&
            primary.Template.FindName("PressLayer", primary) is FrameworkElement &&
            close.Template.FindName("HoverLayer", close) is FrameworkElement &&
            Motion.GetPressScale(primary) < 1 && Motion.GetPressScale(close) == 1);

        // Bilah kemajuan mengejar, tidak mendahului dan tidak melompat.
        var shown = -1.0;
        var chase = new ProgressChase(v => shown = v);
        chase.Set(0.6);
        Check("kemajuan mulai dari tempatnya, bukan dari sasarannya",
            shown == 0 && chase.Target == 0.6);
        chase.FinishNow();
        Check("kemajuan sampai persis ke angka yang dilaporkan", shown == 0.6);
        chase.Set(0.2);
        Check("operasi baru yang mundur dipasang seketika", shown == 0.2);

        // Reduced motion: semuanya seketika, tanpa keadaan tengah.
        Motion.ReducedOverride = true;
        try
        {
            pages.TransitionTo(location, direction: 1);
            Check("reduced motion: halaman berganti seketika dan tetap satu",
                pages.VisibleCount == 1 && ReferenceEquals(pages.Current, location) &&
                !pages.IsAnimating && location.Opacity == 1 && X(location) == 0);
            var swapped = false;
            language.Request(() => swapped = true);
            Check("reduced motion: bahasa diganti sekarang juga",
                swapped && probe.Opacity == 1 && !language.IsAnimating);
            pill.MoveTo(0);
            Check("reduced motion: pil-nya sudah di tempat, tidak berjalan",
                !pill.IsAnimating && Math.Abs(pill.ThumbX - idX) < 0.5);
            chase.Set(0.9);
            Check("reduced motion: bilah kemajuan langsung pada angkanya", shown == 0.9);
        }
        finally { Motion.ReducedOverride = null; }

        // Pengaman tutup. Ini yang paling penting di bagian ini: animasi
        // tutup tidak boleh jadi jalan melewati instalasi yang sedang jalan,
        // dan Alt+F4 serta taskbar masuk lewat OnClosing yang sama.
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.BusyForTest = true;
        window.Close();
        Check("tutup saat instalasi berjalan ditolak, animasi atau bukan", !closed);
        window.BusyForTest = false;
        window.Close();
        Check("tutup sesudah selesai tetap jalan", closed);
    }
}
