using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using UsbShare.ViewModels;

namespace UsbShare;

/// <summary>
/// Code-behind tetap kurus: urusan jendela saja. Di sini itu berarti akrilik
/// DWM, title bar buatan sendiri, tombol tema, dan gulir otomatis log.
/// Keputusan sesi semuanya di Core, supaya bisa diuji tanpa layar.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Settings _settings;
    private readonly MainViewModel _viewModel;

    // Gerakannya di Motion.cs, yang juga ditautkan setup, jadi aplikasi dan
    // pemasangnya bergerak dengan durasi dan easing yang sama persis.
    private readonly LanguageTransition _language;
    private readonly SlidingPill _languagePill;
    private readonly WindowMotion _windowMotion;
    private readonly GuidePanelMotion _guide;
    private string _languageTarget;

    /// <summary>Demo saja: bekukan satu transisi di tengah untuk tangkapan
    /// jendela sungguhan, misalnya lang@0.6. Diisi App dari --motion=.</summary>
    public string? DemoMotion { get; set; }

    public MainWindow(MainViewModel viewModel, Settings? settings = null)
    {
        _settings = settings ?? Settings.Load();
        _viewModel = viewModel;
        Motion.InstallButtonMotion();
        InitializeComponent();
        DataContext = viewModel;
        _languageTarget = viewModel.L.Language;
        // Yang memudar saat bahasa berganti: judul, tombol tema yang
        // labelnya ikut berganti, dan seluruh halaman. Pil bahasa dan tombol
        // jendela tidak, karena pil-nya sedang bergeser dan tombol tutup
        // yang memudar terbaca seperti jendelanya mau pergi.
        // Panel panduan ikut memudar dari luar, bukan isinya: opasitas isi
        // panel milik animasi buka-tutupnya, dan dua animasi yang menulis
        // properti yang sama akan saling menimpa di tengah jalan. Opasitas
        // induk dan anak dikalikan WPF, jadi ganti bahasa selagi panel
        // sedang membuka tetap benar di keduanya.
        _language = new LanguageTransition(
            new FrameworkElement[] { TitleLeft, ThemeButton, PageScroll, GuidePanel });
        _guide = new GuidePanelMotion(this, GuideColumn, GuidePanel, GuideContent,
            open => GuideChevron.Text = open ? "\uE76B" : "\uE76C");
        _languagePill = new SlidingPill(LangThumb, new FrameworkElement[] { LangIdButton, LangEnButton });
        _languagePill.MoveTo(_languageTarget == "en" ? 1 : 0, animate: false);
        _windowMotion = new WindowMotion(this, Root, WindowContent);
        Loaded += (_, _) =>
        {
            if (DemoMotion is { } motion)
                Dispatcher.BeginInvoke(new Action(() => ApplyDemoMotion(motion)),
                    System.Windows.Threading.DispatcherPriority.Background);
        };

        Width = _settings.WindowWidth;
        Height = _settings.WindowHeight;
        if (_settings.Maximized) WindowState = WindowState.Maximized;

        RefreshThemeButton();
        RefreshMaximizeGlyph();

        // Handle jendela baru ada di SourceInitialized, dan DWM butuh handle.
        // Jendela yang tidak pernah ditampilkan (self-test, screenshot) tidak
        // pernah sampai ke sini, dan itu memang yang kita mau.
        SourceInitialized += (_, _) => ApplyGlass();
        ThemeManager.Changed += OnThemeChanged;
        StateChanged += (_, _) => RefreshMaximizeGlyph();
        Closed += (_, _) => ThemeManager.Changed -= OnThemeChanged;

        // Label tombol tema ditulis code-behind, jadi dia juga harus ikut
        // saat bahasanya berganti.
        _viewModel.L.PropertyChanged += (_, _) => RefreshThemeButton();

        _viewModel.LogEntries.CollectionChanged += OnLogChanged;
    }

    /// <summary>
    /// Gulir log ke baris terakhir lewat ScrollViewer milik ListBox sendiri.
    /// ScrollIntoView tidak boleh dipakai di sini: dia juga menggulir setiap
    /// leluhur yang bisa bergulir, jadi sejak halaman punya gulir sendiri
    /// (1.0.1) baris log baru akan menyeret seluruh jendela kecil ke bawah
    /// dan menyembunyikan panel status.
    /// </summary>
    public void ScrollLogToEnd() => FindScrollViewer(LogList)?.ScrollToBottom();

    private static ScrollViewer? FindScrollViewer(System.Windows.DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } deeper) return deeper;
        }
        return null;
    }

    public BackdropTier Backdrop { get; private set; } = BackdropTier.Solid;

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_viewModel.AutoScroll || _viewModel.LogEntries.Count == 0) return;
        // Sesudah layout, kalau tidak item barunya belum punya tempat.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            ScrollLogToEnd();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ApplyGlass()
    {
        Backdrop = GlassBackdrop.Apply(this, ThemeManager.IsDark);
        Root.SetResourceReference(Panel.BackgroundProperty,
            Backdrop == BackdropTier.Solid ? "SolidBackgroundBrush" : "WindowTintBrush");
    }

    private void OnThemeChanged()
    {
        RefreshThemeButton();
        // Akrilik DWM punya versi gelap dan terang sendiri.
        if (IsLoaded) ApplyGlass();
    }

    private void RefreshThemeButton()
    {
        // Label dan ikon menyebut tema yang SEDANG dipakai. Versi 1.0.0
        // menyebut tujuannya, jadi jendela terang membawa tombol "Dark"
        // dan tidak ada cara tahu mana yang aktif tanpa menebak aturannya.
        // Bahwa kliknya mengganti tema dijelaskan tooltip-nya.
        ThemeIcon.Text = ThemeManager.IsDark ? "\uE708" : "\uE706"; // bulan / matahari
        ThemeLabel.Text = _viewModel.L[ThemeManager.IsDark ? "ThemeDark" : "ThemeLight"];
    }

    private void RefreshMaximizeGlyph()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922"; // restore / maximize
        Root.Margin = maximized ? new Thickness(6) : new Thickness(0);
    }

    private void ToggleTheme()
    {
        _settings.Theme = ThemeManager.Name(ThemeManager.Toggle());
        _settings.Save();
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e) => ToggleTheme();

    // Minimize lewat Motion, bukan SystemCommands langsung: isinya memudar
    // dan turun sedikit dulu, lalu jendelanya benar-benar pergi tanpa
    // animasi Windows menimpanya. Taskbar dan Win+M masuk lewat jalan yang
    // sama, ditangkap hook WM_SYSCOMMAND di Motion.cs. Maximize sengaja
    // tetap milik Windows; menirunya sendiri berarti berkelahi dengan snap,
    // dan hasilnya selalu lebih buruk dari aslinya.
    private void OnMinimize(object sender, RoutedEventArgs e) => _windowMotion.Minimize();

    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string code }) SwitchLanguage(code);
    }

    internal void SwitchLanguage(string code, bool animate = true)
    {
        if (code == _languageTarget)
        {
            PaintLanguageButtons(); // klik bahasa yang sudah aktif: kembalikan centangnya
            return;
        }
        _languageTarget = code;
        PaintLanguageButtons();
        _languagePill.MoveTo(code == "en" ? 1 : 0, animate && IsLoaded);
        // Perintah view model tetap satu-satunya yang mengganti bahasa,
        // menyimpan pengaturan, dan membangun ulang daftar setup. Di sini
        // dia hanya dipanggil pada saat teksnya tidak terlihat, jadi tata
        // letak Inggris yang lebih panjang tidak pernah melompat di depan mata.
        _language.Request(() =>
            (code == "en" ? _viewModel.SetEnglishCommand : _viewModel.SetIndonesianCommand)
                .Execute(null),
            animate && IsLoaded);
    }

    private void PaintLanguageButtons()
    {
        // SetCurrentValue, bukan setter biasa: setter akan melepas binding
        // OneWay-nya dan tombolnya berhenti mengikuti view model.
        LangIdButton.SetCurrentValue(ToggleButton.IsCheckedProperty, _languageTarget == "id");
        LangEnButton.SetCurrentValue(ToggleButton.IsCheckedProperty, _languageTarget == "en");
    }

    // Untuk self-test.
    private void OnGuideToggle(object sender, RoutedEventArgs e) => _guide.Toggle();

    private void OnGuideClose(object sender, RoutedEventArgs e) => _guide.Close();

    internal GuidePanelMotion GuideMotion => _guide;

    internal LanguageTransition LanguageMotion => _language;
    internal SlidingPill PillMotion => _languagePill;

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
            case "lang":
                SwitchLanguage(_languageTarget == "en" ? "id" : "en");
                _language.SeekForDemo(t);
                _languagePill.SeekForDemo(t);
                break;
            case "guide":
                _guide.Open();
                _guide.SeekForDemo(t);
                break;
            case "close" or "minimize" or "restore":
                _windowMotion.DemoFreeze(kind, t);
                break;
        }
    }

    private void OnMaximizeRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void OnAbout(object sender, RoutedEventArgs e) =>
        new AboutWindow(_viewModel.L) { Owner = this }.ShowDialog();

    /// <summary>Membuka dialog Tentang tanpa modal. Hanya untuk tangkapan
    /// jendela sungguhan, yang perlu dialognya terlihat sambil prosesnya
    /// tetap bisa ditutup dari luar.</summary>
    public void ShowAbout() => new AboutWindow(_viewModel.L) { Owner = this }.Show();

    public ICommand ToggleThemeCommand => new RelayCommand(ToggleTheme);

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _settings.Maximized = WindowState == WindowState.Maximized;
        var bounds = _settings.Maximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
        if (bounds.Width > 200 && bounds.Height > 200)
        {
            // Pelebaran panel panduan bukan pilihan ukuran user. Tanpa ini
            // jendela yang ditutup selagi panduan terbuka membuka lagi
            // selebar dashboard plus panel yang sudah tidak ada, dan tiap
            // buka-tutup membuatnya makin lebar.
            _settings.WindowWidth = Math.Max(GuideLayout.DashboardMinimum,
                bounds.Width - _guide.SettingsWidening);
            _settings.WindowHeight = bounds.Height;
        }
        _settings.Save();
        // Ukuran jendelanya disimpan lebih dulu, dari batas sungguhan;
        // animasi tutup hanya menggerakkan isinya, jadi tidak ada ukuran
        // tengah animasi yang bisa ikut tersimpan.
        if (_windowMotion.ShouldDelayClose()) e.Cancel = true;
        base.OnClosing(e);
    }
}
