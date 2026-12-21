using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace UsbShare;

/// <summary>
/// Seluruh gerakan USB Share dan setup-nya, di satu file yang ditautkan ke
/// kedua project persis seperti GlassBackdrop dan Styles. Setup tidak punya
/// salinan durasi atau easing-nya sendiri, jadi kedua jendela tidak bisa
/// pelan-pelan berbeda rasa.
///
/// Aturan gerakannya, dan ini keputusan selera yang disengaja:
///
/// 1. Gerakan hanya menjawab sesuatu yang baru saja dilakukan orangnya.
///    Tidak ada animasi dekoratif yang jalan sendiri, tidak ada denyut,
///    tidak ada kilau berkala. Jendela yang diam harus benar-benar diam.
/// 2. Pendek dan melambat di akhir. Halaman 270 ms, bahasa 260 ms, jendela
///    pergi 170 ms. Easing-nya keluar (quartic untuk perpindahan tempat,
///    cubic untuk pudar), jadi sebagian besar perjalanan selesai cepat lalu
///    mendarat lembut. Itu yang membedakan terasa mahal dari terasa lambat:
///    kliknya dijawab seketika, mendaratnya yang dihaluskan.
/// 3. Jaraknya kecil. Halaman masuk dari 28 piksel, bukan dari tepi jendela;
///    yang lama pergi 15 piksel ke arah berlawanan. Sapuan selebar jendela
///    pada wizard 800 piksel adalah cara tercepat membuat orang pusing.
/// 4. Klik berikutnya tidak pernah menunggu animasi. Transisi yang sedang
///    jalan diselesaikan seketika ke keadaan akhirnya, baru yang baru mulai
///    dari keadaan yang bersih itu, jadi klik cepat beruntun tidak pernah
///    meninggalkan tumpukan halaman atau halaman kosong.
/// 5. Pengaturan Windows menang. Animasi mati, transparansi mati, atau high
///    contrast menyala berarti semuanya seketika, tanpa kecuali dan tanpa
///    mengubah pengaturan PC siapa pun.
///
/// Mesinnya Tween kecil buatan sendiri di atas CompositionTarget.Rendering,
/// bukan Storyboard. Alasannya praktis: Storyboard WPF menyembunyikan
/// jamnya, jadi transisi yang harus dibatalkan, diselesaikan, atau
/// dibekukan di tengah untuk tangkapan layar jadi sulit dibuktikan.
/// Tween di sini menerima waktu dari jam sungguhan saat jalan, dan menerima
/// nilai t langsung saat diuji atau difoto, lewat jalur kode yang sama.
/// </summary>
public static class Motion
{
    public const double PageMs = 270;
    public const double LanguageMs = 260;
    public const double PillMs = 260;
    public const double HoverInMs = 130;
    public const double HoverOutMs = 170;
    public const double PressMs = 70;
    public const double ReleaseMs = 150;
    public const double ProgressMs = 230;
    public const double WindowOutMs = 170;
    public const double WindowMinimizeMs = 180;
    public const double WindowInMs = 220;

    /// <summary>Sejauh apa halaman baru masuk, dan halaman lama pergi.</summary>
    public const double PageEnterX = 28;
    public const double PageExitX = 15;

    // --- Reduced motion ----------------------------------------------------

    /// <summary>Hanya untuk self-test dan mode demo: memaksa keadaan tanpa
    /// menyentuh pengaturan PC. Null berarti baca Windows sungguhan.</summary>
    internal static bool? ReducedOverride { get; set; }

    internal static bool Reduced => ReducedOverride ?? DecideReduced(
        SystemParameters.ClientAreaAnimation,
        MinAnimateEnabled,
        GlassBackdrop.TransparencyEnabled,
        SystemParameters.HighContrast);

    /// <summary>
    /// Fungsi murni supaya self-test bisa memeriksa semua kombinasinya tanpa
    /// desktop, persis pola GlassBackdrop.DecideTier.
    ///
    /// Dua saklar animasi diperiksa karena Windows punya dua jalan ke sana.
    /// SystemParameters.ClientAreaAnimation adalah SPI_GETCLIENTAREAANIMATION,
    /// yang dimatikan "Animation effects" di Settings, Accessibility, Visual
    /// effects. MinAnimate di Control Panel\Desktop\WindowMetrics adalah
    /// saklar lama "Animate windows when minimizing and maximizing" di
    /// Performance Options, dan orang yang mematikannya di sana jelas tidak
    /// mau jendelanya beranimasi walau saklar barunya masih menyala.
    /// Transparansi mati ikut menghitung karena kaca pekat adalah mode yang
    /// dipilih orang demi keterbacaan dan ketenangan, dan high contrast
    /// memang menang atas segalanya.
    /// </summary>
    internal static bool DecideReduced(bool clientAreaAnimation, bool minAnimate,
        bool transparencyEnabled, bool highContrast) =>
        highContrast || !transparencyEnabled || !clientAreaAnimation || !minAnimate;

    private static bool MinAnimateEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Control Panel\Desktop\WindowMetrics");
                // String "1"/"0". Nilai yang tidak ada berarti bawaan Windows,
                // yaitu menyala. Hanya membaca, tidak pernah menulis.
                return key?.GetValue("MinAnimate") is not string value || value != "0";
            }
            catch
            {
                return true;
            }
        }
    }

    // --- Easing --------------------------------------------------------------
    // Semua menerima dan mengembalikan 0..1. Keluar cubic untuk tempat:
    // lebih dari separuh perjalanan selesai di sepertiga pertama waktu,
    // sisanya pendaratan. Quartic dicoba lebih dulu dan terlalu rakus di
    // depan; di tengah waktu gerakannya sudah 94 persen selesai, jadi
    // separuh belakangnya hanya menunggu. Masuk quad untuk pergi, cukup
    // untuk berakselerasi tanpa membuat kliknya terasa tidak dijawab.

    internal static double Clamp01(double t) => t < 0 ? 0 : t > 1 ? 1 : t;
    internal static double EaseOutQuart(double t) { t = Clamp01(t); var u = 1 - t; return 1 - u * u * u * u; }
    internal static double EaseOutCubic(double t) { t = Clamp01(t); var u = 1 - t; return 1 - u * u * u; }
    internal static double EaseInCubic(double t) { t = Clamp01(t); return t * t * t; }
    internal static double EaseOutQuad(double t) { t = Clamp01(t); return 1 - (1 - t) * (1 - t); }
    internal static double EaseInQuad(double t) { t = Clamp01(t); return t * t; }
    internal static double EaseInOutCubic(double t)
    {
        t = Clamp01(t);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }
    internal static double Lerp(double from, double to, double t) => from + (to - from) * t;

    // --- Tombol: hover dan pressed -------------------------------------------
    //
    // Gaya di Styles.xaml menyediakan lapisnya (HoverLayer dan PressLayer,
    // keduanya mulai transparan), kode di sini yang menggerakkannya. Dibagi
    // begitu karena Storyboard di dalam ControlTemplate tidak bisa membaca
    // pengaturan reduced motion, dan hover yang tetap beranimasi sesudah
    // user mematikan animasi Windows adalah persis hal yang tidak boleh
    // terjadi. Handler-nya kelas, sekali daftar untuk semua tombol, dan
    // tombol tanpa lapis (saklar, kotak centang) dilewati tanpa biaya.

    /// <summary>Skala saat ditekan. 1 berarti tombolnya tidak menyusut;
    /// tombol caption sengaja 1 karena sasaran klik jendela harus terasa
    /// pasti, bukan kenyal.</summary>
    public static readonly DependencyProperty PressScaleProperty =
        DependencyProperty.RegisterAttached("PressScale", typeof(double), typeof(Motion),
            new PropertyMetadata(1.0));

    public static double GetPressScale(DependencyObject element) =>
        (double)element.GetValue(PressScaleProperty);

    public static void SetPressScale(DependencyObject element, double value) =>
        element.SetValue(PressScaleProperty, value);

    private static bool _buttonsInstalled;

    internal static void InstallButtonMotion()
    {
        if (_buttonsInstalled) return;
        _buttonsInstalled = true;
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseEnterEvent,
            new MouseEventHandler((s, _) => { if (s is ButtonBase b && b.IsEnabled) FadeLayer(b, "HoverLayer", 1, HoverInMs); }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseLeaveEvent,
            new MouseEventHandler((s, _) =>
            {
                if (s is not ButtonBase b) return;
                FadeLayer(b, "HoverLayer", 0, HoverOutMs);
                Release(b);
            }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((s, _) => { if (s is ButtonBase b && b.IsEnabled) Press(b); }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler((s, _) => { if (s is ButtonBase b) Release(b); }));
        // Spasi pada tombol yang fokus juga penekanan, dan dia tidak lewat mouse.
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewKeyDownEvent,
            new KeyEventHandler((s, e) =>
            {
                if (s is ButtonBase b && b.IsEnabled && e.Key == Key.Space && !e.IsRepeat) Press(b);
            }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewKeyUpEvent,
            new KeyEventHandler((s, e) => { if (s is ButtonBase b && e.Key == Key.Space) Release(b); }));
    }

    private static FrameworkElement? Layer(ButtonBase button, string name) =>
        button.Template?.FindName(name, button) as FrameworkElement;

    private static void FadeLayer(ButtonBase button, string name, double to, double ms)
    {
        if (Layer(button, name) is { } layer) FadeTo(layer, name, to, ms);
    }

    private static void Press(ButtonBase button)
    {
        FadeLayer(button, "PressLayer", 1, PressMs);
        var scale = GetPressScale(button);
        if (scale < 1) ScaleTo(button, scale, PressMs, EaseOutCubic);
    }

    private static void Release(ButtonBase button)
    {
        FadeLayer(button, "PressLayer", 0, ReleaseMs);
        if (GetPressScale(button) < 1) ScaleTo(button, 1, ReleaseMs, EaseOutQuart);
    }

    // Tween kecil per elemen per saluran. Hover yang dibalik di tengah jalan
    // mulai dari opasitas yang sedang terlihat, bukan dari ujung, jadi mouse
    // yang ragu-ragu di tepi tombol tidak membuatnya berkedip.
    private static readonly ConditionalWeakTable<FrameworkElement, Dictionary<string, Tween>> Channels = new();

    internal static void FadeTo(FrameworkElement element, string channel, double to, double ms)
    {
        var from = element.Opacity;
        if (Reduced || Math.Abs(from - to) < 0.001)
        {
            StopChannel(element, channel);
            element.Opacity = to;
            return;
        }
        RunChannel(element, channel, new Tween(ms,
            t => element.Opacity = Lerp(from, to, EaseOutCubic(t))));
    }

    private static void ScaleTo(FrameworkElement element, double to, double ms, Func<double, double> ease)
    {
        if (element.RenderTransform is not ScaleTransform transform)
        {
            transform = new ScaleTransform(1, 1);
            element.RenderTransform = transform;
            element.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        var from = transform.ScaleX;
        if (Reduced || Math.Abs(from - to) < 0.0005)
        {
            StopChannel(element, "scale");
            transform.ScaleX = transform.ScaleY = to;
            return;
        }
        RunChannel(element, "scale", new Tween(ms, t =>
        {
            var value = Lerp(from, to, ease(t));
            transform.ScaleX = transform.ScaleY = value;
        }));
    }

    private static void RunChannel(FrameworkElement element, string channel, Tween tween)
    {
        var map = Channels.GetOrCreateValue(element);
        if (map.TryGetValue(channel, out var old)) old.Cancel();
        map[channel] = tween;
        tween.Start();
    }

    private static void StopChannel(FrameworkElement element, string channel)
    {
        if (Channels.TryGetValue(element, out var map) && map.TryGetValue(channel, out var old))
            old.Cancel();
    }
}

/// <summary>
/// Satu animasi berdurasi tetap. Waktu datang dari Stopwatch dan tick-nya
/// dari CompositionTarget.Rendering, jadi gerakannya mengikuti frame yang
/// benar-benar digambar WPF, bukan timer 15 milidetik yang bergoyang.
/// DispatcherTimer 50 ms ikut sebagai jaring: jendela yang tertutup jendela
/// lain tidak selalu mendapat frame, dan animasi tutup yang tidak pernah
/// selesai berarti jendela yang tidak bisa ditutup.
///
/// Seek membekukan animasi di satu nilai t lewat jalur Apply yang sama.
/// Itu yang dipakai mode demo untuk tangkapan frame tengah transisi, dan
/// self-test untuk memeriksa arah gerakan tanpa menunggu jam.
/// </summary>
internal sealed class Tween
{
    private readonly double _ms;
    private readonly Action<double> _apply;
    private readonly Action? _completed;
    private readonly Stopwatch _clock = new();
    private DispatcherTimer? _safety;
    private bool _running;
    private bool _finished;

    public Tween(double ms, Action<double> apply, Action? completed = null)
    {
        _ms = Math.Max(1, ms);
        _apply = apply;
        _completed = completed;
    }

    public bool IsRunning => _running;

    public void Start()
    {
        if (_running || _finished) return;
        _running = true;
        _apply(0);
        _clock.Restart();
        CompositionTarget.Rendering += OnRendering;
        _safety = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _safety.Tick += (_, _) => Tick();
        _safety.Start();
    }

    private void OnRendering(object? sender, EventArgs e) => Tick();

    private void Tick()
    {
        if (!_running) return;
        var t = _clock.Elapsed.TotalMilliseconds / _ms;
        if (t >= 1) Finish();
        else _apply(t);
    }

    private void Detach()
    {
        CompositionTarget.Rendering -= OnRendering;
        _safety?.Stop();
        _safety = null;
        _running = false;
    }

    /// <summary>Berhenti di tempat, tanpa menyelesaikan. Pemanggil yang
    /// bertanggung jawab atas keadaan akhirnya.</summary>
    public void Cancel() => Detach();

    /// <summary>Mengakhiri sekarang juga: keadaan akhir dipasang dan
    /// callback-nya jalan, persis seperti kalau waktunya habis sendiri.</summary>
    public void Finish()
    {
        if (_finished) return;
        Detach();
        _finished = true;
        _apply(1);
        _completed?.Invoke();
    }

    /// <summary>Membekukan di t tertentu. Tidak menyelesaikan apa pun.</summary>
    public void Seek(double t)
    {
        Detach();
        _apply(Motion.Clamp01(t));
    }
}

/// <summary>
/// Pergantian halaman wizard. Semua halaman tinggal di sel Grid yang sama,
/// jadi yang lama dan yang baru bisa terlihat bersamaan selama 270 ms itu;
/// di luar itu tepat satu yang Visible, dan itu janji yang dijaga kelas ini,
/// bukan harapan pemanggilnya.
///
/// Bentuk gerakannya: halaman baru masuk dari kanan kalau maju, dari kiri
/// kalau mundur, sejauh 28 piksel dengan easing cubic keluar. Yang lama
/// bergeser 15 piksel ke arah berlawanan dan pudarnya selesai di 42 persen
/// waktu, sementara yang baru baru mulai muncul di 10 persen dan naik
/// lebih pelan. Kurva yang saling menghindar itu hasil melihat frame
/// tengahnya sungguhan, bukan tebakan: versi pertama memudarkan yang lama
/// sampai 62 persen, dan pada seperempat jalan judul sambutan masih terbaca
/// jelas di belakang teks lisensi. Sekarang tidak ada saat di mana dua
/// halaman sama-sama cukup kuat untuk dibaca, dan celah singkat di mana
/// keduanya redup itulah yang membuatnya terasa tenang, bukan ramai.
///
/// Klik cepat: transisi yang sedang jalan diselesaikan seketika dulu. Cara
/// lain yang kelihatan lebih halus, meneruskan dari posisi tengah, berarti
/// klik ketiga menampilkan tiga halaman sekaligus. Menyelesaikan dulu juga
/// terasa lebih responsif, karena kliknya tidak pernah terasa ditahan.
/// </summary>
internal sealed class PageTransitions
{
    private readonly IReadOnlyList<FrameworkElement> _pages;
    private Tween? _tween;
    private FrameworkElement? _leaving;

    public PageTransitions(IReadOnlyList<FrameworkElement> pages)
    {
        _pages = pages;
        foreach (var page in pages)
            if (page.RenderTransform is not TranslateTransform)
                page.RenderTransform = new TranslateTransform();
    }

    public FrameworkElement? Current { get; private set; }
    public bool IsAnimating => _tween is { IsRunning: true };

    /// <summary>Berapa halaman yang sedang Visible. Dipakai self-test.</summary>
    public int VisibleCount => _pages.Count(p => p.Visibility == Visibility.Visible);

    public void SnapTo(FrameworkElement page)
    {
        _tween?.Cancel();
        _tween = null;
        _leaving = null;
        Current = page;
        Settle();
    }

    /// <summary>
    /// Pindah ke halaman ini. Arah +1 maju (yang baru dari kanan), -1 mundur
    /// (dari kiri), 0 hanya pudar untuk halaman yang bukan langkah, misalnya
    /// halaman gagal: menggeser pesan kesalahan masuk dari kanan terbaca
    /// seperti dia langkah berikutnya, padahal bukan.
    /// </summary>
    public void TransitionTo(FrameworkElement page, int direction, bool animate = true)
    {
        if (ReferenceEquals(page, Current) && IsAnimating) return; // sudah menuju ke sana
        _tween?.Finish(); // klik cepat: yang lama selesai sekarang, bukan ditumpuk
        _tween = null;

        var leaving = Current;
        if (!animate || Motion.Reduced || leaving is null || ReferenceEquals(leaving, page))
        {
            SnapTo(page);
            return;
        }

        Current = page;
        _leaving = leaving;
        foreach (var other in _pages)
            if (!ReferenceEquals(other, page) && !ReferenceEquals(other, leaving))
                other.Visibility = Visibility.Collapsed;

        leaving.Visibility = Visibility.Visible;
        leaving.IsHitTestVisible = false; // yang pergi tidak boleh menerima klik lagi
        Panel.SetZIndex(leaving, 0);
        page.Visibility = Visibility.Visible;
        page.IsHitTestVisible = true; // yang baru hidup seketika, tidak menunggu mendarat
        Panel.SetZIndex(page, 1);

        var sign = Math.Sign(direction);
        _tween = new Tween(Motion.PageMs, t =>
        {
            var move = Motion.EaseOutCubic(t);
            Transform(page).X = sign * Motion.PageEnterX * (1 - move);
            Transform(leaving).X = -sign * Motion.PageExitX * move;
            page.Opacity = Motion.EaseOutQuad((t - 0.10) / 0.90);
            leaving.Opacity = 1 - Motion.EaseOutCubic(t / 0.42);
        }, () =>
        {
            _tween = null;
            _leaving = null;
            Settle();
        });
        _tween.Start();
    }

    private void Settle()
    {
        foreach (var page in _pages)
        {
            var active = ReferenceEquals(page, Current);
            page.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            page.Opacity = 1;
            page.IsHitTestVisible = true;
            Transform(page).X = 0;
            Panel.SetZIndex(page, 0);
        }
    }

    internal static TranslateTransform Transform(FrameworkElement page) =>
        (TranslateTransform)page.RenderTransform;

    /// <summary>Membekukan transisi yang sedang jalan di t, untuk demo dan tes.</summary>
    public void SeekForDemo(double t)
    {
        if (_tween is null) return;
        if (t >= 1) _tween.Finish();
        else _tween.Seek(t);
    }

    public void FinishNow() => _tween?.Finish();
    public FrameworkElement? Leaving => _leaving;
}

/// <summary>
/// Pergantian bahasa: teks pudar keluar, diganti saat tidak terlihat, lalu
/// masuk lagi. Mengganti tepat di opasitas nol adalah seluruh triknya, karena
/// tata letak Inggris dan Indonesia panjangnya berbeda dan lompatan tata
/// letak yang terjadi saat tidak ada yang melihat bukan lompatan sama sekali.
///
/// Yang dipudarkan dipilih pemanggil: isi halaman, kaki, dan teks judul.
/// Pil bahasa dan tombol jendela sengaja tidak ikut, karena pil-nya sedang
/// bergeser dan tombol tutup yang ikut memudar terbaca seperti jendelanya
/// mau pergi.
///
/// Klik bahasa beruntun: sebelum teksnya diganti, klik baru hanya mengganti
/// tujuan yang menunggu, jadi ID-EN-ID yang cepat tidak pernah menampilkan
/// Inggris sekejap. Sesudah diganti, klik baru memulai pudar keluar lagi
/// dari opasitas yang sedang terlihat.
/// </summary>
internal sealed class LanguageTransition
{
    private const double SwapAt = 0.365; // 95 ms keluar, 165 ms masuk
    private readonly IReadOnlyList<FrameworkElement> _elements;
    private Tween? _tween;
    private Action? _pendingSwap;
    private bool _swapped = true;

    public LanguageTransition(IReadOnlyList<FrameworkElement> elements) => _elements = elements;

    public bool IsAnimating => _tween is { IsRunning: true };
    public double Opacity => _elements.Count > 0 ? _elements[0].Opacity : 1;

    public void Request(Action swap, bool animate = true)
    {
        if (!animate || Motion.Reduced)
        {
            _tween?.Cancel();
            _tween = null;
            _pendingSwap = null;
            _swapped = true;
            swap();
            SetOpacity(1);
            return;
        }

        if (IsAnimating && !_swapped)
        {
            _pendingSwap = swap; // belum diganti: cukup ubah tujuannya
            return;
        }

        _tween?.Cancel();
        _pendingSwap = swap;
        _swapped = false;
        var from = Opacity;
        _tween = new Tween(Motion.LanguageMs, t =>
        {
            if (t < SwapAt)
            {
                SetOpacity(Motion.Lerp(from, 0, Motion.EaseInQuad(t / SwapAt)));
                return;
            }
            if (!_swapped)
            {
                _swapped = true;
                var pending = _pendingSwap;
                _pendingSwap = null;
                pending?.Invoke();
            }
            SetOpacity(Motion.EaseOutCubic((t - SwapAt) / (1 - SwapAt)));
        }, () =>
        {
            _tween = null;
            SetOpacity(1);
        });
        _tween.Start();
    }

    private void SetOpacity(double value)
    {
        foreach (var element in _elements) element.Opacity = value;
    }

    public void SeekForDemo(double t)
    {
        if (_tween is null) return;
        if (t >= 1) _tween.Finish();
        else _tween.Seek(t);
    }

    public void FinishNow() => _tween?.Finish();
}

/// <summary>
/// Pil yang bergeser di belakang pemilih bahasa. Dulu latar aktifnya pindah
/// dari satu tombol ke tombol lain dalam satu frame, dan itu terbaca sebagai
/// kedipan, bukan pilihan yang bergerak. Sekarang satu Border tinggal di
/// belakang keduanya dan berjalan ke tombol yang dipilih sambil menyesuaikan
/// lebarnya, karena "ID" dan "EN" tidak persis sama lebar.
///
/// Posisinya diukur dari tombol sungguhan, bukan dihitung dari padding yang
/// ditulis ulang di sini. Kalau tata letaknya belum ada (jendela belum
/// di-layout), pilihannya diingat dan dipasang saat ukuran datang, jadi
/// render offscreen untuk screenshot juga mendapat pil di tempat yang benar.
/// </summary>
internal sealed class SlidingPill
{
    private readonly FrameworkElement _thumb;
    private readonly IReadOnlyList<FrameworkElement> _options;
    private readonly TranslateTransform _transform = new();
    private Tween? _tween;

    public SlidingPill(FrameworkElement thumb, IReadOnlyList<FrameworkElement> options)
    {
        _thumb = thumb;
        _options = options;
        _thumb.RenderTransform = _transform;
        if (_thumb.Parent is FrameworkElement container)
            container.SizeChanged += (_, _) => { if (!IsAnimating) Snap(); };
    }

    public int Index { get; private set; }
    public bool IsAnimating => _tween is { IsRunning: true };
    public double ThumbX => _transform.X;
    public double ThumbWidth => _thumb.Width;

    private bool TryMeasure(int index, out double x, out double width)
    {
        x = 0;
        width = 0;
        if (index < 0 || index >= _options.Count) return false;
        var option = _options[index];
        if (option.ActualWidth <= 0 || _thumb.Parent is not FrameworkElement container) return false;
        x = option.TranslatePoint(new Point(0, 0), container).X;
        width = option.ActualWidth;
        return true;
    }

    public void Snap()
    {
        if (!TryMeasure(Index, out var x, out var width)) return;
        _transform.X = x;
        _thumb.Width = width;
    }

    public void MoveTo(int index, bool animate = true)
    {
        Index = index;
        if (!TryMeasure(index, out var toX, out var toWidth)) return; // SizeChanged yang memasang
        _tween?.Cancel();
        _tween = null;
        if (!animate || Motion.Reduced || _thumb.Width <= 0 || double.IsNaN(_thumb.Width))
        {
            _transform.X = toX;
            _thumb.Width = toWidth;
            return;
        }
        var fromX = _transform.X;
        var fromWidth = _thumb.Width;
        if (Math.Abs(fromX - toX) < 0.5 && Math.Abs(fromWidth - toWidth) < 0.5)
        {
            _transform.X = toX;
            _thumb.Width = toWidth;
            return;
        }
        _tween = new Tween(Motion.PillMs, t =>
        {
            var eased = Motion.EaseInOutCubic(t);
            _transform.X = Motion.Lerp(fromX, toX, eased);
            _thumb.Width = Motion.Lerp(fromWidth, toWidth, eased);
        }, () => _tween = null);
        _tween.Start();
    }

    public void SeekForDemo(double t)
    {
        if (_tween is null) return;
        if (t >= 1) _tween.Finish();
        else _tween.Seek(t);
    }
}

/// <summary>
/// Jendela yang pergi dan kembali: minimize, tutup, dan pulih dari minimize.
///
/// Yang digerakkan adalah isi jendelanya, bukan jendelanya, dan itu hasil
/// pengujian, bukan kemalasan. Alpha jendela utuh lewat WS_EX_LAYERED
/// diabaikan DWM pada jendela yang memakai backdrop akrilik (diuji di PC
/// user 2026-12-21: tangkapan pada alpha 255, 150, dan 70 identik byte demi
/// byte), dan menyusutkan HWND sungguhan berarti tata letaknya dihitung ulang
/// tiap frame, teks membungkus ulang di tengah animasi, dan MinWidth menolak
/// menyusut sama sekali di ukuran minimum. Jadi tint dan isinya memudar ke
/// akriliknya sementara isinya menyusut sedikit ke arah yang masuk akal:
/// turun 14 piksel untuk minimize, karena taskbar di bawah, dan hampir diam
/// untuk tutup. Akrilik, bayangan, sudut membulat, dan tombol caption-nya
/// tidak disentuh sama sekali, jadi frame DWM dari bawah yang pernah jadi bug
/// tombol dobel tetap persis seperti yang terbukti.
///
/// Animasi Windows sendiri dimatikan untuk jendela ini tepat sebelum dia
/// pergi, lewat DWMWA_TRANSITIONS_FORCEDISABLED, dan dinyalakan lagi sesudah
/// dia kembali. Tanpa itu minimize jadi dua animasi berturutan: isinya
/// memudar, lalu panel kaca kosong terbang ke taskbar. Maximize dan snap
/// tidak ikut berubah, karena saklarnya hanya mati selama jendelanya pergi.
/// </summary>
internal sealed class WindowMotion
{
    private const int DwmwaTransitionsForcedisabled = 3;
    private const int WmSyscommand = 0x0112;
    private const int ScMinimize = 0xF020;

    private readonly Window _window;
    private readonly FrameworkElement _root;
    private readonly FrameworkElement _content;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _shift = new();
    private Tween? _tween;
    private bool _closeApproved;
    private bool _closing;
    private bool _performing;   // minimize yang kita perintahkan sendiri sesudah animasi
    private bool _frozenForDemo;
    private double _opacity = 1;
    private double _scaleValue = 1;
    private double _y;

    public WindowMotion(Window window, FrameworkElement root, FrameworkElement content)
    {
        _window = window;
        _root = root;
        _content = content;
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_shift);
        _content.RenderTransform = group;
        _content.RenderTransformOrigin = new Point(0.5, 0.5);

        _window.SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(_window) is HwndSource source)
                source.AddHook(OnWindowMessage);
        };
        _window.StateChanged += OnStateChanged;
    }

    private bool CanAnimate => !Motion.Reduced && _window.IsLoaded && _window.IsVisible &&
                               _window.WindowState != WindowState.Minimized &&
                               !Environment.HasShutdownStarted;

    // --- Minimize ------------------------------------------------------------

    /// <summary>
    /// Tombol minimize kita, dan juga jalan masuk minimize dari taskbar,
    /// Win+M, dan Win+Panah bawah lewat hook di bawah. Semuanya mendapat
    /// gerakan yang sama, karena jendela yang beranimasi hanya kalau
    /// tombolnya yang diklik terasa belum selesai.
    /// </summary>
    public void Minimize()
    {
        if (_window.WindowState == WindowState.Minimized) return;
        if (!CanAnimate)
        {
            _window.WindowState = WindowState.Minimized;
            return;
        }
        AnimateTo(opacity: 0, scale: 0.972, y: 14, Motion.WindowMinimizeMs, Motion.EaseInQuad, () =>
        {
            SetDwmTransitions(enabled: false);
            _performing = true;
            try { _window.WindowState = WindowState.Minimized; }
            finally { _performing = false; }
            // Isinya sengaja ditinggal dalam keadaan pudar dan turun. Frame
            // pertama saat dia kembali karena itu sudah benar, tanpa kedipan
            // satu frame penuh sebelum animasi masuknya sempat mulai.
        });
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam,
        ref bool handled)
    {
        if (message == WmSyscommand && ((int)wParam & 0xFFF0) == ScMinimize &&
            !_performing && CanAnimate && !_closing)
        {
            handled = true;
            Minimize();
        }
        return IntPtr.Zero;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (_window.WindowState == WindowState.Minimized)
        {
            // Minimize yang tidak lewat kita (reduced motion, atau jalan yang
            // tidak mengirim WM_SYSCOMMAND) tetap disiapkan untuk kembali
            // dengan halus, kecuali user memang mematikan animasi.
            if (!Motion.Reduced && _opacity > 0.99)
            {
                SetDwmTransitions(enabled: false);
                Apply(0, 0.972, 14);
            }
            return;
        }

        if (_opacity > 0.99 || _closing) return; // maximize dan restore biasa, bukan urusan kita
        if (Motion.Reduced)
        {
            Apply(1, 1, 0);
            SetDwmTransitions(enabled: true);
            return;
        }
        AnimateTo(1, 1, 0, Motion.WindowInMs, Motion.EaseOutCubic,
            () => SetDwmTransitions(enabled: true));
    }

    // --- Tutup ---------------------------------------------------------------

    /// <summary>
    /// Dipanggil dari OnClosing, sesudah pengaman jendelanya sendiri.
    /// Mengembalikan true kalau penutupan ini harus ditahan dulu karena
    /// animasinya sedang jalan; animasi itu yang menutup jendelanya
    /// sungguhan saat selesai. Urutannya yang menjaga instalasi: setup
    /// memeriksa kesibukannya lebih dulu dan tidak pernah sampai ke sini
    /// selagi mesinnya jalan, jadi tidak ada jalan bagi animasi untuk
    /// melewati pengaman itu.
    /// </summary>
    public bool ShouldDelayClose()
    {
        if (_closeApproved || _frozenForDemo) return false;
        if (_closing) return true; // sudah pergi, klik tutup kedua tidak memulai ulang
        if (!CanAnimate) return false;
        _closing = true;
        AnimateTo(opacity: 0, scale: 0.985, y: 4, Motion.WindowOutMs, Motion.EaseInQuad, () =>
        {
            _closeApproved = true;
            SetDwmTransitions(enabled: false);
            _window.Close();
        });
        return true;
    }

    // --- Mesinnya --------------------------------------------------------------

    private void AnimateTo(double opacity, double scale, double y, double ms,
        Func<double, double> ease, Action completed)
    {
        _tween?.Cancel();
        var fromOpacity = _opacity;
        var fromScale = _scaleValue;
        var fromY = _y;
        _tween = new Tween(ms, t =>
        {
            // Pudarnya memakai kurva yang sama dengan gerakannya supaya
            // keduanya mendarat bersamaan, bukan salah satu menunggu.
            var eased = ease(t);
            Apply(Motion.Lerp(fromOpacity, opacity, eased),
                  Motion.Lerp(fromScale, scale, eased),
                  Motion.Lerp(fromY, y, eased));
        }, () =>
        {
            _tween = null;
            completed();
        });
        _tween.Start();
    }

    private void Apply(double opacity, double scale, double y)
    {
        _opacity = opacity;
        _scaleValue = scale;
        _y = y;
        _root.Opacity = opacity;
        _scale.ScaleX = _scale.ScaleY = scale;
        _shift.Y = y;
    }

    /// <summary>Untuk mode demo: mainkan gerakan pergi atau kembali lalu
    /// bekukan di t, tanpa benar-benar menutup atau me-minimize apa pun.</summary>
    public void DemoFreeze(string kind, double t)
    {
        _frozenForDemo = true;
        if (kind == "restore")
        {
            Apply(0, 0.972, 14);
            AnimateTo(1, 1, 0, Motion.WindowInMs, Motion.EaseOutCubic, () => { });
        }
        else if (kind == "minimize")
        {
            AnimateTo(0, 0.972, 14, Motion.WindowMinimizeMs, Motion.EaseInQuad, () => { });
        }
        else
        {
            AnimateTo(0, 0.985, 4, Motion.WindowOutMs, Motion.EaseInQuad, () => { });
        }
        _tween?.Seek(t);
    }

    private void SetDwmTransitions(bool enabled)
    {
        try
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle == IntPtr.Zero) return;
            var disabled = enabled ? 0 : 1;
            DwmSetWindowAttribute(handle, DwmwaTransitionsForcedisabled, ref disabled, sizeof(int));
        }
        catch
        {
            // DWM yang menolak hanya berarti animasi Windows ikut jalan.
            // Itu kurang rapi, bukan alasan gagal menutup jendela.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>
/// Bilah kemajuan yang mengejar angka sungguhan, bukan melompat ke sana.
/// Engine melaporkan byte yang sudah ditulis dalam potongan yang tidak rata,
/// dan bilah yang menempel persis pada laporan itu bergerak tersendat walau
/// kerjanya sendiri mulus. Yang ditampilkan karena itu mengejar sasarannya
/// dalam 230 ms dan selalu sampai ke angka yang dilaporkan; dia tidak pernah
/// mendahului kerja sungguhan dan tidak pernah mengarang kemajuan.
/// </summary>
internal sealed class ProgressChase
{
    private readonly Action<double> _apply;
    private Tween? _tween;

    public ProgressChase(Action<double> apply) => _apply = apply;

    public double Displayed { get; private set; }
    public double Target { get; private set; }

    public void Set(double fraction, bool animate = true)
    {
        fraction = Motion.Clamp01(fraction);
        Target = fraction;
        // Mundur berarti operasi baru. Mengejar mundur terbaca seperti
        // kerjanya dibatalkan pelan-pelan, jadi itu dipasang seketika.
        if (!animate || Motion.Reduced || fraction < Displayed)
        {
            _tween?.Cancel();
            _tween = null;
            Displayed = fraction;
            _apply(Displayed);
            return;
        }
        _tween?.Cancel();
        var from = Displayed;
        _tween = new Tween(Motion.ProgressMs, t =>
        {
            Displayed = Motion.Lerp(from, fraction, Motion.EaseOutCubic(t));
            _apply(Displayed);
        }, () => _tween = null);
        _tween.Start();
    }

    public void FinishNow() => _tween?.Finish();
}
