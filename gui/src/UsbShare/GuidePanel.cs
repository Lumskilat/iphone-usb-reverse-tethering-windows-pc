using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace UsbShare;

/// <summary>
/// Rencana satu pelebaran jendela untuk panel panduan. Semua angkanya dalam
/// DIP, satuan yang sama dengan Window.Left dan Width, jadi DPI tidak pernah
/// ikut campur di sini: area kerjanya yang dikonversi dari piksel fisik
/// sebelum masuk, di GuidePanelMotion.WorkAreaFor.
/// </summary>
internal sealed record GuidePlan(
    double PanelWidth, double WindowWidth, double WindowLeft,
    double WidenedBy, double LeftShift)
{
    public double DashboardWidth => WindowWidth - PanelWidth;
}

/// <summary>
/// Keputusan ukuran panel panduan, murni dan tanpa jendela, persis pola
/// GlassBackdrop.DecideTier dan Motion.DecideReduced. Self-test bisa
/// memainkan layar besar, tepi kanan, layar kecil, dan jendela maximized
/// tanpa desktop, dan itu memang satu-satunya cara membuktikan tepi layar
/// tanpa menyeret jendela user ke sana.
///
/// Aturannya, sesuai rancangan user: ruang baru itu buat panel, dashboard
/// tidak membayarnya. Jendela melebar selebar panel dan dashboard tetap
/// persis selebar sebelumnya. Tiga keadaan memaksa kompromi, dan urutan
/// korbannya disengaja:
///
/// 1. Dekat tepi kanan, jendelanya yang geser ke kiri secukupnya selama
///    animasi, bukan panelnya yang dipotong. Pergeserannya diingat, jadi
///    menutup panel mengembalikan jendela sejauh itu juga, bukan melompat
///    ke tempat lama kalau user sempat menyeretnya.
/// 2. Layar yang tidak cukup lebar untuk dashboard utuh plus panel penuh:
///    panel menyempit dulu sampai 280, dan baru sesudah itu dashboard
///    menyusut, dengan lantai 880 yang memang lebar minimum jendelanya.
///    Di bawah 1160 area kerja (880 + 280) keduanya tidak bisa dipenuhi
///    sekaligus, jadi jendelanya mengambil seluruh area kerja, panel tetap
///    280 supaya panduannya tetap terbaca, dan dashboard menerima sisanya.
///    Itu lebih jujur daripada jendela yang menjorok keluar layar, dan
///    halamannya memang sudah bisa bergulir.
/// 3. Maximized tidak bisa melebar sama sekali. Lebar jendela dan tempatnya
///    tidak disentuh; panel mengambil ruangnya dari dashboard, yang di
///    layar maximized mana pun masih jauh di atas minimumnya, dan ukuran
///    pulih (restore) user tetap persis seperti sebelumnya.
/// </summary>
internal static class GuideLayout
{
    public const double PreferredPanel = 392;
    public const double MinimumPanel = 280;
    public const double DashboardMinimum = 880;

    public static GuidePlan PlanOpen(double windowWidth, double windowLeft,
        Rect work, bool maximized)
    {
        if (maximized)
        {
            // Jendelanya sudah selebar area kerja. Panel penuh kalau
            // dashboard masih di atas minimumnya, kalau tidak panel yang
            // menyempit sampai batas bawahnya.
            var panel = Math.Clamp(windowWidth - DashboardMinimum,
                MinimumPanel, PreferredPanel);
            return new GuidePlan(panel, windowWidth, windowLeft, 0, 0);
        }

        var wanted = PreferredPanel;
        var dashboard = windowWidth;
        if (dashboard + wanted > work.Width)
            wanted = Math.Max(MinimumPanel, work.Width - dashboard);
        if (dashboard + wanted > work.Width)
            dashboard = work.Width - wanted;

        var total = dashboard + wanted;
        var left = ClampLeft(windowLeft, total, work);
        return new GuidePlan(wanted, total, left, total - windowWidth,
            left - windowLeft);
    }

    /// <summary>
    /// Tujuan saat panel ditutup dari keadaan jendela yang sekarang, bukan
    /// dari ingatan tempat dia dibuka. User yang sempat memperbesar atau
    /// menyeret jendela selagi panduan terbuka tidak kehilangan keduanya:
    /// yang diambil kembali hanya pelebaran yang panel ini tambahkan, dan
    /// pergeseran tepi kanannya dibalik sejauh dia tadi menggeser.
    /// </summary>
    public static (double Width, double Left) PlanClose(double windowWidth,
        double windowLeft, double widenedBy, double leftShift, Rect work,
        bool maximized)
    {
        if (maximized) return (windowWidth, windowLeft);
        var width = Math.Max(200, windowWidth - widenedBy);
        return (width, ClampLeft(windowLeft - leftShift, width, work));
    }

    /// <summary>Kiri yang menjaga seluruh jendela di dalam area kerja.
    /// Jendela yang lebih lebar dari area kerjanya menempel di kiri, karena
    /// title bar dan tombol tutupnya ada di sana.</summary>
    public static double ClampLeft(double left, double width, Rect work) =>
        width >= work.Width
            ? work.Left
            : Math.Clamp(left, work.Left, work.Right - width);
}

/// <summary>
/// Panel "Cara install driver": jendelanya yang melebar ke kanan, bukan
/// dialog, bukan overlay, bukan halaman pengganti.
///
/// Tata letaknya dua kolom di bawah title bar. Kolom dashboard berbintang
/// dan kolom panel lebarnya yang dianimasikan, jadi selama lebar jendela
/// dan kolom panel bergerak di frame yang sama dengan jumlah yang sama,
/// dashboard tidak bergerak satu piksel pun. Title bar tinggal di luar grid
/// itu dan selebar jendela, jadi pil bahasa dan satu set tombol caption
/// selalu berakhir di pojok kanan atas yang baru, tanpa kode khusus.
///
/// Panelnya sendiri dipasang selebar tujuan akhirnya sejak frame pertama dan
/// rata kiri di kolomnya, jadi yang terlihat adalah jendela yang membuka
/// tirai, bukan teks yang membungkus ulang tiap frame. Isinya masuk dengan
/// pudar plus geser 18 piksel, sedikit lebih kecil dari halaman setup karena
/// jendelanya sendiri sudah bergerak banyak. 285 ms, cubic keluar: di kelas
/// yang sama dengan halaman setup 270 dan bahasa 260, sedikit lebih lama
/// hanya karena perjalanannya 392 piksel, bukan 28.
///
/// Klik cepat beruntun membalik animasi dari tempat dia sedang berada.
/// Halaman wizard menyelesaikan transisi lama seketika karena tiga halaman
/// tidak boleh terlihat bersamaan, tapi di sini keadaannya cuma empat angka
/// (lebar jendela, tempatnya, lebar kolom, opasitas isi), jadi membalik dari
/// tengah aman dan jauh lebih enak daripada jendela yang melompat ke lebar
/// penuh dulu baru menutup. Tujuan buka dan tutupnya diingat, jadi bolak-balik
/// secepat apa pun selalu mendarat di dua keadaan yang sama persis.
///
/// Reduced motion dan high contrast jadi seketika, lewat Motion.Reduced yang
/// sama dengan animasi lain. Tidak ada jalur khusus dan tidak ada keadaan
/// tengah yang tertinggal.
/// </summary>
internal sealed class GuidePanelMotion
{
    public const double DurationMs = 285;
    private const double ContentEnterX = 18;

    private readonly Window _window;
    private readonly ColumnDefinition _column;
    private readonly FrameworkElement _panel;
    private readonly FrameworkElement _content;
    private readonly TranslateTransform _contentShift = new();
    private readonly Action<bool> _stateChanged;

    private Tween? _tween;
    private double _panelTarget = GuideLayout.PreferredPanel;
    private double _widenedBy;
    private double _leftShift;
    private (double Width, double Left)? _openBounds;
    private (double Width, double Left)? _closedBounds;

    public GuidePanelMotion(Window window, ColumnDefinition column,
        FrameworkElement panel, FrameworkElement content,
        Action<bool> stateChanged)
    {
        _window = window;
        _column = column;
        _panel = panel;
        _content = content;
        _stateChanged = stateChanged;
        _content.RenderTransform = _contentShift;
    }

    public bool IsOpen { get; private set; }
        /// <summary>Animasi yang dibekukan untuk tangkapan tetap dihitung
    /// sedang jalan, jadi membaliknya berperilaku sama seperti membalik
    /// animasi sungguhan di tengah.</summary>
    public bool IsAnimating => _tween is not null;
    public double PanelColumnWidth => _column.Width.Value;
    public double PanelTarget => _panelTarget;

    /// <summary>Hanya untuk self-test: area kerja buatan, supaya tepi layar
    /// bisa dimainkan tanpa layar. Null berarti monitor sungguhan.</summary>
    internal Rect? WorkAreaOverride { get; set; }

    /// <summary>
    /// Berapa lebar jendela yang milik panel, untuk penyimpanan pengaturan.
    /// Jendela yang ditutup selagi panduan terbuka harus membuka lagi
    /// selebar dashboard-nya, bukan selebar dashboard plus panel yang sudah
    /// tidak ada. Nol kalau panelnya tertutup atau dibuka saat maximized,
    /// karena dalam dua keadaan itu lebar pulihnya memang tidak berubah.
    /// </summary>
    public double SettingsWidening => IsOpen ? _widenedBy : 0;

    public void Toggle() { if (IsOpen) Close(); else Open(); }

    public void Open(bool animate = true)
    {
        if (IsOpen) return;
        IsOpen = true;
        _stateChanged(true);

        var maximized = _window.WindowState == WindowState.Maximized;
        if (!IsAnimating || _openBounds is null)
        {
            // Pembukaan segar. Lebar yang dipakai lebar sungguhan di layar:
            // jendela maximized melaporkan lebar pulihnya di Width, dan
            // merencanakan panel dari angka itu akan salah di dua-duanya.
            var width = maximized && _window.ActualWidth > 0
                ? _window.ActualWidth : _window.Width;
            var left = SafeLeft();
            var plan = GuideLayout.PlanOpen(width, left, WorkArea(), maximized);
            _panelTarget = plan.PanelWidth;
            _widenedBy = plan.WidenedBy;
            _leftShift = plan.LeftShift;
            _closedBounds = (width, left);
            _openBounds = (plan.WindowWidth, plan.WindowLeft);
            // Lebar panelnya tujuan akhir sejak awal, dikurangi margin kanan
            // 18 yang sama dengan margin dashboard. Kolomnya yang membuka
            // tirainya; teksnya tidak pernah membungkus ulang.
            _panel.Width = _panelTarget - 18;
        }

        _panel.Visibility = Visibility.Visible;
        var target = _openBounds!.Value;
        Run(animate, _panelTarget, target, opacity: 1, shift: 0, maximized,
            () =>
            {
                // Dashboard tidak boleh bisa diperas di bawah minimumnya
                // dengan menyeret tepi jendela selagi panel terbuka. Dipasang
                // sesudah animasi, karena MinWidth yang naik lebih dulu akan
                // membuat jendelanya melompat.
                if (_window.WindowState != WindowState.Maximized)
                    _window.MinWidth = Math.Min(
                        GuideLayout.DashboardMinimum + _panelTarget,
                        Math.Max(GuideLayout.DashboardMinimum, _window.Width));
            });
    }

    public void Close(bool animate = true)
    {
        if (!IsOpen) return;
        IsOpen = false;
        _stateChanged(false);
        _window.MinWidth = GuideLayout.DashboardMinimum;

        var maximized = _window.WindowState == WindowState.Maximized;
        if (!IsAnimating)
        {
            // Dari keadaan sekarang, bukan dari ingatan: perubahan ukuran
            // dan seretan user selagi panel terbuka ikut terbawa.
            var width = maximized && _window.ActualWidth > 0
                ? _window.ActualWidth : _window.Width;
            var left = SafeLeft();
            _openBounds = (width, left);
            _closedBounds = GuideLayout.PlanClose(width, left, _widenedBy,
                _leftShift, WorkArea(), maximized);
            if (maximized && _widenedBy > 0 &&
                _window.RestoreBounds.Width > 200)
            {
                // Panel dibuka saat jendela normal, lalu jendelanya
                // dimaksimalkan. Lebar pulihnya masih memuat pelebaran
                // panel, jadi diambil kembali di sini; kalau tidak, memulihkan
                // jendela nanti memberi dashboard yang tiba-tiba lebih lebar.
                _window.Width = _window.RestoreBounds.Width - _widenedBy;
            }
        }

        var target = _closedBounds ?? (_window.Width, SafeLeft());
        Run(animate, 0, target, opacity: 0, shift: ContentEnterX * 0.66,
            maximized, () =>
            {
                _panel.Visibility = Visibility.Collapsed;
                _content.Opacity = 0;
                _contentShift.X = ContentEnterX;
                _openBounds = null;
                _closedBounds = null;
                _widenedBy = 0;
                _leftShift = 0;
            });
    }

    private void Run(bool animate, double columnTo,
        (double Width, double Left) boundsTo, double opacity, double shift,
        bool maximized, Action completed)
    {
        // Animasi lama berhenti di tempat dan yang baru mulai dari angka
        // yang sedang terlihat. Inilah yang membuat klik beruntun membalik
        // arah dengan halus, bukan melompat ke ujung dulu.
        _tween?.Cancel();
        _tween = null;

        var columnFrom = _column.Width.Value;
        var widthFrom = _window.Width;
        var leftFrom = SafeLeft();
        var opacityFrom = _content.Opacity;
        var shiftFrom = _contentShift.X;
        var opening = columnTo > columnFrom;

        void Apply(double t)
        {
            var move = Motion.EaseOutCubic(t);
            _column.Width = new GridLength(Motion.Lerp(columnFrom, columnTo, move));
            if (!maximized)
            {
                // Lebar dan tempat di frame yang sama dengan kolomnya. Kalau
                // keduanya beda frame, dashboard berkedip menyusut lalu
                // kembali, dan itu terlihat jelas di atas akrilik.
                _window.Width = Motion.Lerp(widthFrom, boundsTo.Width, move);
                _window.Left = Motion.Lerp(leftFrom, boundsTo.Left, move);
            }
            // Isinya menyusul sedikit di belakang tirainya saat membuka, dan
            // pergi lebih dulu saat menutup. Tanpa jeda itu teksnya terlihat
            // terpotong tepi jendela di frame-frame awal.
            var content = opening
                ? Motion.EaseOutCubic((t - 0.08) / 0.92)
                : Motion.EaseOutCubic(t / 0.72);
            _content.Opacity = Motion.Lerp(opacityFrom, opacity, content);
            _contentShift.X = Motion.Lerp(shiftFrom, shift, content);
        }

        if (!animate || Motion.Reduced)
        {
            Apply(1);
            completed();
            return;
        }

        _tween = new Tween(DurationMs, Apply, () =>
        {
            _tween = null;
            completed();
        });
        _tween.Start();
    }

    private double SafeLeft() => double.IsNaN(_window.Left) ? 0 : _window.Left;

    /// <summary>Membekukan animasi yang sedang jalan di t, untuk demo dan tes.</summary>
    public void SeekForDemo(double t)
    {
        if (_tween is null) return;
        if (t >= 1) _tween.Finish();
        else _tween.Seek(t);
    }

    public void FinishNow() => _tween?.Finish();

    // --- Area kerja monitor yang sedang memegang jendela --------------------
    //
    // SystemParameters.WorkArea hanya tahu monitor utama, dan jendela di
    // monitor kedua yang direncanakan dari area kerja monitor pertama akan
    // melompat pulang. Jadi monitornya ditanya dari handle jendela, lalu
    // perseginya yang dalam piksel fisik dikonversi ke DIP lewat transform
    // jendela itu sendiri. Konversi itulah seluruh urusan DPI di fitur ini:
    // sesudahnya semua angka DIP dan panel 392 tetap 392 di skala berapa pun.

    private Rect WorkArea()
    {
        if (WorkAreaOverride is { } forced) return forced;
        try
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle != IntPtr.Zero)
            {
                var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    var physical = new Rect(info.Work.Left, info.Work.Top,
                        info.Work.Right - info.Work.Left,
                        info.Work.Bottom - info.Work.Top);
                    var source = PresentationSource.FromVisual(_window);
                    if (source?.CompositionTarget is { } target)
                    {
                        var m = target.TransformFromDevice;
                        return new Rect(m.Transform(physical.TopLeft),
                            m.Transform(physical.BottomRight));
                    }
                    return physical;
                }
            }
        }
        catch
        {
            // Area kerja utama adalah jaring yang masuk akal, bukan alasan
            // untuk tidak membuka panduannya.
        }
        return SystemParameters.WorkArea;
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
