using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using UsbShare;
using UsbShare.Core;

namespace UsbShareSetup;

/// <summary>
/// Jendelanya. Dia menanyakan, menampilkan, dan melaporkan; seluruh kerja
/// disk dan registry ada di Engine, supaya jalur senyap dan jalur interaktif
/// tidak pernah berbeda urutan.
///
/// Mode demo ada untuk tangkapan jendela sungguhan: tiap halaman bisa dibuka
/// langsung tanpa memasang apa pun, karena render offscreen tidak bisa melihat
/// apa yang DWM gambar dan bug chrome persis lolos lewat celah itu.
/// </summary>
public partial class SetupWindow : Window
{
    public enum Page { Welcome, License, Location, Progress, Finish, Uninstall, Error }

    private readonly Options _options;
    private readonly Log _log;
    private readonly Payload? _payload;
    private readonly Loc _loc = new();
    private readonly Engine.Existing? _existing;
    private readonly bool _driverPresent;
    private Page _page;
    private bool _busy;
    private string _installedDirectory = "";
    private string _errorText = "";
    private string _stageKey = "StagePrepare";
    private double _fraction;
    private bool _driverKept;
    private string? _driverFailure;

    // Gerakannya tinggal di Motion.cs yang ditautkan dari aplikasi, jadi
    // jendela ini hanya menyebut apa yang bergerak dan ke mana.
    private readonly PageTransitions _pages;
    private readonly LanguageTransition _language;
    private readonly SlidingPill _languagePill;
    private readonly WindowMotion _windowMotion;
    private readonly ProgressChase _progress;
    private string _languageTarget;

    /// <summary>0 berhasil, 1 gagal, 2 dibatalkan user.</summary>
    public int Result { get; private set; } = 2;

    public SetupWindow(Options options, Log log, Payload? payload, string? startupError = null)
    {
        _options = options;
        _log = log;
        _payload = payload;
        _existing = options.Demo ? null : Engine.FindExisting();
        // Demo uninstall menampilkan panel driver dengan deteksi simulasi,
        // karena di PC pembuatnya layanan libusb tidak ada dan halaman itu
        // tetap harus pernah dilihat mata.
        _driverPresent = options.Demo ? options.DemoPage == "uninstall" : Engine.DriverInstalled();

        Motion.InstallButtonMotion();
        InitializeComponent();
        _loc.SetLanguage(Strings.Language);
        _languageTarget = Strings.Language;
        _pages = new PageTransitions(new FrameworkElement[]
        {
            WelcomePage, LicensePage, LocationPage, ProgressPage, FinishPage,
            UninstallPage, ErrorPage,
        });
        // Pil bahasa dan tombol jendela tidak ikut memudar: pil-nya sedang
        // bergeser, dan tombol tutup yang memudar terbaca seperti
        // jendelanya mau pergi.
        _language = new LanguageTransition(new FrameworkElement[] { TitleLeft, ContentArea, FooterArea });
        _languagePill = new SlidingPill(LangThumb, new FrameworkElement[] { LangId, LangEn });
        _languagePill.MoveTo(_languageTarget == "en" ? 1 : 0, animate: false);
        _windowMotion = new WindowMotion(this, Root, WindowContent);
        _progress = new ProgressChase(ApplyProgress);
        if (options.Motion is { } motion)
            Loaded += (_, _) => Dispatcher.BeginInvoke(
                new Action(() => ApplyDemoMotion(motion)),
                System.Windows.Threading.DispatcherPriority.Background);

        FolderBox.Text = options.Directory ?? _existing?.Directory ?? Engine.DefaultDirectory;
        StartMenuCheck.IsChecked = options.StartMenu;
        DesktopCheck.IsChecked = options.DesktopIcon;
        MitTextEl.Text = Payload.LicenseText();
        DemoEl.Visibility = options.Demo ? Visibility.Visible : Visibility.Collapsed;

        SourceInitialized += (_, _) => ApplyGlass();
        ThemeManager.Changed += ApplyGlass;

        if (startupError is not null)
        {
            _errorText = startupError;
            Show(Page.Error, direction: 0);
        }
        else if (options.Demo)
        {
            Show(DemoPage(options.DemoPage));
            if (_page == Page.Progress) SetProgress("StageExtract", 0.62);
            if (_page == Page.Finish) _installedDirectory = Engine.DefaultDirectory;
            Refresh();
        }
        else Show(options.Uninstall ? Page.Uninstall : Page.Welcome);
    }

    private static Page DemoPage(string? name) => name switch
    {
        "license" or "lisensi" => Page.License,
        "location" or "lokasi" => Page.Location,
        "progress" or "kemajuan" => Page.Progress,
        "finish" or "akhir" => Page.Finish,
        "uninstall" or "copot" => Page.Uninstall,
        "error" => Page.Error,
        _ => Page.Welcome,
    };

    public string Version => _payload?.Info.Version
        ?? System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "1.5.2";

    private string AppDirectory => _options.AppDir ?? _existing?.Directory ?? Engine.DefaultDirectory;

    private void ApplyGlass()
    {
        if (!IsLoaded && PresentationSource.FromVisual(this) is null) return;
        var tier = GlassBackdrop.Apply(this, ThemeManager.IsDark);
        Root.SetResourceReference(Panel.BackgroundProperty,
            tier == BackdropTier.Solid ? "SolidBackgroundBrush" : "WindowTintBrush");
    }

    // --- Halaman dan teks ---------------------------------------------------

    private FrameworkElement Element(Page page) => page switch
    {
        Page.License => LicensePage,
        Page.Location => LocationPage,
        Page.Progress => ProgressPage,
        Page.Finish => FinishPage,
        Page.Uninstall => UninstallPage,
        Page.Error => ErrorPage,
        _ => WelcomePage,
    };

    /// <summary>
    /// Satu-satunya jalan pindah halaman. Arahnya disebut pemanggil karena
    /// hanya pemanggil yang tahu ini langkah maju, langkah mundur, atau
    /// bukan langkah sama sekali: halaman gagal masuk dengan pudar saja,
    /// sebab menggeser pesan kesalahan dari kanan terbaca seperti dia
    /// langkah berikutnya.
    ///
    /// Teks dan tombolnya diperbarui lebih dulu, baru halamannya bergerak.
    /// Indikator langkah dan tombol di kaki karena itu sudah benar sejak
    /// frame pertama dan tidak ikut bergeser, jadi klik berikutnya bisa
    /// datang kapan pun, termasuk di tengah transisi.
    /// </summary>
    internal void Show(Page page, int direction = 1, bool animate = true)
    {
        _page = page;
        Refresh();
        _pages.TransitionTo(Element(page), direction, animate && IsLoaded);
    }

    // Untuk self-test: keadaan transisinya sendiri, bukan tebakannya.
    internal Page CurrentPage => _page;
    internal PageTransitions Pages => _pages;
    internal bool BusyForTest { get => _busy; set => _busy = value; }
    internal void SwitchLanguageForTest(string code) => SwitchLanguage(code, animate: IsLoaded);
    internal LanguageTransition LanguageMotion => _language;
    internal SlidingPill PillMotion => _languagePill;
    internal FrameworkElement PageElement(Page page) => Element(page);

    private void Refresh()
    {
        var uninstalling = _options.Uninstall || _page == Page.Uninstall ||
                           (_options.Demo && _options.DemoPage == "uninstall");
        Title = Strings.T(uninstalling ? "UninstallTitle" : "SetupTitle");
        TitleEl.Text = Title;
        DemoEl.Text = Strings.T("DemoBadge");
        CreditEl.Text = _loc["CreditFooter"];
        CloseButton.ToolTip = _loc["TipClose"];
        PaintLanguagePills();

        WelcomeHeadingEl.Text = Strings.T("WelcomeHeading");
        WelcomeBodyEl.Text = Strings.T("WelcomeBody");
        WelcomeWhatTitleEl.Text = Strings.T("WelcomeWhatTitle");
        WelcomeWhat1El.Text = Strings.T("WelcomeWhat1");
        WelcomeWhat2El.Text = Strings.T("WelcomeWhat2");
        WelcomeWhat3El.Text = Strings.T("WelcomeWhat3");
        VersionEl.Text = Strings.F("VersionLine", Version);
        if (_existing is not null)
        {
            UpgradeEl.Visibility = Visibility.Visible;
            UpgradeEl.Text = Strings.F("WelcomeUpgrade", _existing.Version, _existing.Directory);
        }

        // Kredit dari kamus aplikasi, tautan dari Credits. Setup tidak punya
        // salinan URL atau paragraf kreditnya sendiri.
        LicenseHeadingEl.Text = Strings.T("LicenseHeading");
        LicenseIntroEl.Text = Strings.T("LicenseIntro");
        MitTitleEl.Text = Strings.T("LicenseMitTitle");
        AgreeEl.Text = Strings.T("LicenseAgree");
        OriginalTitleEl.Text = _loc["AboutOriginalTitle"];
        OriginalBodyEl.Text = _loc["AboutOriginalBody"];
        ForkTitleEl.Text = _loc["AboutForkTitle"];
        ForkBodyEl.Text = _loc["AboutForkBody"];
        SynacktivTitleEl.Text = _loc["AboutSynacktivTitle"];
        SynacktivBodyEl.Text = _loc["AboutSynacktivBody"];
        LibusbTitleEl.Text = _loc["AboutLibusbTitle"];
        LibusbBodyEl.Text = _loc["AboutLibusbBody"];
        Link(OriginalLinkEl, _loc["AboutOriginalLink"], Credits.OriginalRepoUrl);
        Link(ForkLinkEl, _loc["AboutForkLink"], Credits.ForkRepoUrl);
        Link(SynacktivLinkEl, _loc["AboutSynacktivLink"], Credits.SynacktivUrl);
        Link(LibusbLinkEl, _loc["AboutLibusbLink"], Credits.LibusbUrl);

        LocationHeadingEl.Text = Strings.T("LocationHeading");
        LocationBodyEl.Text = Strings.T("LocationBody");
        FolderLabelEl.Text = Strings.T("LocationFolder");
        BrowseButton.Content = Strings.T("Browse");
        SpaceNeededLabelEl.Text = Strings.T("SpaceNeeded");
        SpaceFreeLabelEl.Text = Strings.T("SpaceFree");
        ShortcutsTitleEl.Text = Strings.T("ShortcutsTitle");
        StartMenuEl.Text = Strings.T("ShortcutStartMenu");
        DesktopEl.Text = Strings.T("ShortcutDesktop");
        RefreshSpace();

        ProgressHeadingEl.Text = Strings.T(_options.Uninstall ? "UninstallProgressHeading" : "ProgressHeading");
        StageEl.Text = Strings.T(_stageKey);
        PercentEl.Text = $"{Math.Round(_progress.Displayed * 100)}%";

        if (_options.Uninstall && _page == Page.Finish)
        {
            FinishHeadingEl.Text = Strings.T("UninstallDoneHeading");
            FinishBodyEl.Text = Strings.T("UninstallDoneBody") +
                                (_driverKept ? "\n\n" + Strings.T("UninstallDoneDriverKept") : "") +
                                (_driverFailure is null ? "" : "\n\n" + _driverFailure);
            FinishWhereEl.Visibility = Visibility.Collapsed;
            OpenAppCheck.Visibility = Visibility.Collapsed;
        }
        else
        {
            FinishHeadingEl.Text = Strings.T("FinishHeading");
            FinishBodyEl.Text = Strings.T("FinishBody");
            FinishWhereEl.Visibility = Visibility.Visible;
            FinishWhereEl.Text = Strings.F("FinishWhere",
                _installedDirectory.Length > 0 ? _installedDirectory : Engine.DefaultDirectory);
            OpenAppCheck.Visibility = Visibility.Visible;
            OpenAppEl.Text = Strings.T("OpenForDriver");
        }

        UninstallHeadingEl.Text = Strings.T("UninstallHeading");
        UninstallBodyEl.Text = Strings.T("UninstallBody");
        UninstallWhat1El.Text = Strings.F("UninstallWhat1", AppDirectory);
        UninstallWhat2El.Text = Strings.T("UninstallWhat2");
        UninstallWhat3El.Text = Strings.T("UninstallWhat3");
        UninstallSharedEl.Text = Strings.T("UninstallSharedNote");
        DriverPanel.Visibility = _driverPresent ? Visibility.Visible : Visibility.Collapsed;
        DriverTitleEl.Text = Strings.T("DriverTitle");
        DriverQuestionEl.Text = Strings.T("DriverQuestion");
        DriverRemoveEl.Text = Strings.T("DriverRemove");

        ErrorHeadingEl.Text = Strings.T("ErrorHeading");
        ErrorBodyEl.Text = _errorText;
        ErrorLogEl.Text = _log.Path is null ? "" : Strings.F("LogAt", _log.Path);

        RefreshButtons();
    }

    private void PaintLanguagePills()
    {
        // Hanya warna teksnya. Latar aktifnya pil yang bergeser di belakang
        // keduanya, dan tujuannya yang dipakai, bukan bahasa yang sedang
        // tampil: selama teksnya pudar keluar bahasanya memang belum diganti.
        foreach (var (button, code) in new[] { (LangId, "id"), (LangEn, "en") })
            button.SetResourceReference(Control.ForegroundProperty,
                _languageTarget == code ? "TextBrush" : "MutedBrush");
    }

    private void RefreshButtons()
    {
        BackButton.Content = Strings.T("Back");
        CancelButton.Content = Strings.T("Cancel");
        StepEl.Text = _page switch
        {
            Page.Welcome => Strings.F("StepOf", 1, 3),
            Page.License => Strings.F("StepOf", 2, 3),
            Page.Location => Strings.F("StepOf", 3, 3),
            _ => "",
        };

        BackButton.Visibility = _page is Page.License or Page.Location
            ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = _page is Page.Progress or Page.Finish or Page.Error
            ? Visibility.Collapsed : Visibility.Visible;
        PrimaryButton.Visibility = _page == Page.Progress ? Visibility.Collapsed : Visibility.Visible;
        CloseButton.IsEnabled = !_busy;

        PrimaryButton.Content = _page switch
        {
            Page.Location => Strings.T("Install"),
            Page.Uninstall => Strings.T("Remove"),
            Page.Finish => Strings.T("Finish"),
            Page.Error => Strings.T("Close"),
            _ => Strings.T("Next"),
        };
        PrimaryButton.IsEnabled = _page switch
        {
            // Persetujuannya jelas, bukan tersirat dari menekan Lanjut.
            Page.License => AgreeCheck.IsChecked == true,
            Page.Location => FolderErrorEl.Visibility != Visibility.Visible,
            _ => !_busy,
        };
    }

    private static string Size(long bytes) => bytes >= 1024L * 1024 * 1024
        ? Strings.F("SizeGb", bytes / 1073741824.0)
        : Strings.F("SizeMb", bytes / 1048576.0);

    private void RefreshSpace()
    {
        var needed = _payload is null ? 0 : Engine.InstalledBytes(_payload);
        SpaceNeededEl.Text = needed == 0 ? "—" : Size(needed);
        if (!Engine.IsUsableDirectory(FolderBox.Text, out var directory))
        {
            SpaceFreeEl.Text = "—";
            FolderErrorEl.Text = Strings.T("PathInvalid");
            FolderErrorEl.Visibility = Visibility.Visible;
            return;
        }
        var free = Engine.FreeBytes(directory);
        SpaceFreeEl.Text = Size(free);
        var enough = needed == 0 || free >= needed + 64L * 1024 * 1024;
        FolderErrorEl.Text = Strings.T("SpaceNotEnough");
        FolderErrorEl.Visibility = enough ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void Link(Button button, string text, string url)
    {
        button.Content = text + "  ↗";
        button.Tag = url;
        button.ToolTip = url;
    }

    // --- Kejadian -----------------------------------------------------------

    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code }) SwitchLanguage(code);
    }

    private void SwitchLanguage(string code, bool animate = true)
    {
        if (code == _languageTarget) return;
        _languageTarget = code;
        PaintLanguagePills();
        // Pil-nya berangkat seketika supaya kliknya terasa dijawab, teksnya
        // menyusul dan diganti tepat saat dia tidak terlihat. Klik bolak-balik
        // yang cepat hanya mengganti tujuan yang menunggu, jadi bahasa antara
        // tidak pernah muncul sekejap.
        _languagePill.MoveTo(code == "en" ? 1 : 0, animate && IsLoaded);
        _language.Request(() =>
        {
            Strings.SetLanguage(code);
            _loc.SetLanguage(code);
            Refresh();
        }, animate && IsLoaded);
    }

    private void OnLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url }) return;
        try
        {
            // Hanya URL tetap dari Credits yang sampai ke sini.
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show(this, Strings.T("LinkFailed") + "\n" + url,
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnAgreeChanged(object sender, RoutedEventArgs e) => RefreshButtons();

    private void OnFolderChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshSpace();
        RefreshButtons();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Strings.T("LocationFolder"),
            InitialDirectory = Directory.Exists(FolderBox.Text)
                ? FolderBox.Text
                : Path.GetDirectoryName(FolderBox.Text) ?? Engine.DefaultDirectory,
        };
        if (dialog.ShowDialog(this) != true) return;
        // Orang yang memilih "Program Files" maksudnya USB Share di dalamnya,
        // bukan file aplikasi berserakan di akar Program Files.
        var chosen = dialog.FolderName.TrimEnd('\\');
        FolderBox.Text = string.Equals(Path.GetFileName(chosen), Engine.Product,
            StringComparison.OrdinalIgnoreCase)
            ? chosen
            : Path.Combine(chosen, Engine.Product);
    }

    private void OnBack(object sender, RoutedEventArgs e) =>
        Show(_page == Page.Location ? Page.License : Page.Welcome, direction: -1);

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Result = 2;
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Close();
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => _windowMotion.Minimize();

    private async void OnPrimary(object sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case Page.Welcome: Show(Page.License); break;
            case Page.License: Show(Page.Location); break;
            case Page.Location:
                if (_options.Demo) { Show(Page.Progress); SetProgress("StageExtract", 0.62); }
                else await InstallAsync();
                break;
            case Page.Uninstall:
                if (_options.Demo) { Show(Page.Progress); SetProgress("StageData", 0.55); }
                else await UninstallAsync();
                break;
            case Page.Finish:
                if (!_options.Uninstall && OpenAppCheck.IsChecked == true && !_options.Demo)
                    OpenInstalledApp();
                Close();
                break;
            case Page.Error: Close(); break;
        }
    }

    private void SetProgress(string stageKey, double fraction)
    {
        _stageKey = stageKey;
        _fraction = Math.Clamp(fraction, 0, 1);
        StageEl.Text = Strings.T(stageKey);
        // Bilahnya mengejar angka ini, tidak melompat ke sana dan tidak
        // pernah mendahuluinya. Kemajuannya tetap byte yang sudah ditulis.
        _progress.Set(_fraction, animate: IsLoaded);
    }

    private void ApplyProgress(double displayed)
    {
        ProgressDone.Width = new GridLength(displayed * 100, GridUnitType.Star);
        ProgressLeft.Width = new GridLength((1 - displayed) * 100 + 0.0001, GridUnitType.Star);
        PercentEl.Text = $"{Math.Round(displayed * 100)}%";
    }

    /// <summary>
    /// Pengaman tutup, dan urutannya seluruh maksudnya: kesibukan mesin
    /// diperiksa lebih dulu, animasi baru ditanya sesudahnya. Dulu pengaman
    /// ini hanya ada di tombol tutup dan tombol batal, jadi Alt+F4 dan tutup
    /// dari taskbar di tengah pemasangan tetap menutup jendelanya sementara
    /// Engine jalan di thread latar. Sekarang semua jalan tutup lewat sini.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }
        if (_windowMotion.ShouldDelayClose()) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>
    /// Mode demo terprogram untuk tangkapan frame tengah transisi:
    /// --demo --motion=next@0.4 (juga back, lang, close, minimize, restore).
    /// Transisi sungguhannya yang dijalankan pada jendela asli, lalu
    /// dibekukan di satu nilai t lewat jalur kode yang sama, karena
    /// menangkap layar 270 milidetik dengan timer dari luar hanya
    /// menghasilkan frame acak yang tidak bisa diulang. Tidak memasang,
    /// tidak menghapus, dan tidak benar-benar menutup apa pun.
    /// </summary>
    private void ApplyDemoMotion(string spec)
    {
        var parts = spec.Split('@');
        var kind = parts[0].Trim().ToLowerInvariant();
        var t = parts.Length > 1 &&
                double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 1) : 0.5;
        switch (kind)
        {
            case "next":
                Show(Page.Welcome, animate: false);
                Show(Page.License, direction: 1);
                _pages.SeekForDemo(t);
                break;
            case "next2":
                Show(Page.License, animate: false);
                AgreeCheck.IsChecked = true;
                RefreshButtons();
                Show(Page.Location, direction: 1);
                _pages.SeekForDemo(t);
                break;
            case "back":
                Show(Page.License, animate: false);
                Show(Page.Welcome, direction: -1);
                _pages.SeekForDemo(t);
                break;
            case "lang":
                SwitchLanguage(_languageTarget == "en" ? "id" : "en");
                _language.SeekForDemo(t);
                _languagePill.SeekForDemo(t);
                break;
            case "close" or "minimize" or "restore":
                _windowMotion.DemoFreeze(kind, t);
                break;
        }
    }

    private Action<string, double> Reporter() => (stage, fraction) =>
        Dispatcher.InvokeAsync(() => SetProgress(stage, fraction));

    private async Task InstallAsync()
    {
        if (_payload is null)
        {
            _errorText = Strings.T("ErrorNoPayload");
            Result = 1;
            Show(Page.Error, direction: 0);
            return;
        }
        var directory = FolderBox.Text;
        var startMenu = StartMenuCheck.IsChecked == true;
        var desktop = DesktopCheck.IsChecked == true;
        _busy = true;
        Show(Page.Progress);
        try
        {
            await Task.Run(() => Engine.Install(_payload, directory, startMenu, desktop, _log, Reporter()));
            _installedDirectory = directory.TrimEnd('\\');
            Result = 0;
            _busy = false;
            Show(Page.Finish);
        }
        catch (Exception ex)
        {
            _busy = false;
            Result = 1;
            _errorText = Strings.T("ErrorInstall") + "\n\n" + ex.Message;
            Show(Page.Error, direction: 0);
        }
    }

    private async Task UninstallAsync()
    {
        var directory = AppDirectory;
        var removeDriver = Engine.ShouldRemoveDriver(
            _driverPresent, silent: false, _options.RemoveDriver, DriverCheck.IsChecked == true);
        _driverKept = _driverPresent && !removeDriver;
        _busy = true;
        Show(Page.Progress);
        try
        {
            var result = await Task.Run(() =>
                Engine.Uninstall(directory, Version, removeDriver, silent: false, _log, Reporter()));
            if (result.DriverFailed) _driverFailure = Strings.F("DriverFailed", result.DriverCode);
            Result = 0;
            _busy = false;
            Show(Page.Finish);
        }
        catch (Exception ex)
        {
            _busy = false;
            Result = 1;
            _errorText = Strings.T("ErrorUninstall") + "\n\n" + ex.Message;
            Show(Page.Error, direction: 0);
        }
    }

    private void OpenInstalledApp()
    {
        var exe = Path.Combine(_installedDirectory, Engine.AppExe);
        if (!File.Exists(exe)) return;
        try
        {
            // Lewat shell, bukan langsung dari proses terelevasi ini, supaya
            // aplikasi meminta UAC-nya sendiri dan orangnya melihat satu
            // permintaan yang dia mengerti. Persis urutan Inno dulu.
            Process.Start(new ProcessStartInfo("explorer.exe", Options.Quote(exe))
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
            catch { /* shortcut-nya tetap ada */ }
        }
    }
}
