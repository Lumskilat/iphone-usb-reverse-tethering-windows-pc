using System.Globalization;
using System.Windows;
using System.Windows.Media;
using UsbShare.Core;

namespace UsbShare.Controls;

/// <summary>
/// Grafik lalu lintas dua arah, digambar sendiri.
///
/// Library chart akan membawa puluhan megabita dan wajahnya sendiri untuk
/// dua garis. Yang dibutuhkan di sini cuma: area unduh di bawah garisnya,
/// garis unggah di atasnya, tiga garis bantu, dan skala yang tidak melompat.
///
/// Soal skala: naiknya langsung, turunnya pelan. Skala yang mengikuti
/// puncak jendela persis akan menyusut mendadak tiap kali lonjakan lama
/// keluar dari jendela, dan grafiknya terlihat seperti berdenyut padahal
/// lalu lintasnya tenang. Lantai 256 KB/s menjaga derau DHCP dan keepalive
/// tidak membesar jadi gunung.
/// </summary>
public sealed class TrafficGraph : FrameworkElement
{
    private const double FloorScale = 256 * 1024;
    private double _displayMax = FloorScale;

    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(nameof(Points), typeof(IEnumerable<StatsPoint>),
            typeof(TrafficGraph),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<StatsPoint>? Points
    {
        get => (IEnumerable<StatsPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public TrafficGraph()
    {
        // Brush diambil dari kamus tema saat menggambar, jadi ganti tema
        // hanya perlu gambar ulang.
        ThemeManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => ThemeManager.Changed -= InvalidateVisual;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 40 || height < 40) return;

        var points = Points?.ToList() ?? new List<StatsPoint>();
        var gridBrush = Brush("ChartGridBrush", Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF));
        var labelBrush = Brush("MutedBrush", Colors.Gray);
        var downBrush = Brush("ChartDownBrush", Color.FromRgb(0x2D, 0xD4, 0xBF));
        var upBrush = Brush("ChartUpBrush", Color.FromRgb(0xF5, 0x9E, 0x0B));
        var fillBrush = Brush("ChartDownFillBrush", Color.FromArgb(0x33, 0x2D, 0xD4, 0xBF));

        // Ruang label di kiri supaya angka skala tidak menimpa garisnya.
        const double labelWidth = 62;
        var plotLeft = labelWidth;
        var plotWidth = Math.Max(10, width - plotLeft - 4);
        var plotTop = 8.0;
        var plotHeight = Math.Max(10, height - plotTop - 6);

        var target = FloorScale;
        foreach (var point in points)
            target = Math.Max(target, Math.Max(point.DownloadRate, point.UploadRate) * 1.15);

        if (target > _displayMax) _displayMax = target;               // naik: sekarang
        else _displayMax = Math.Max(target, _displayMax * 0.88);      // turun: pelan

        // Tanpa data tidak ada kisi sama sekali. Teks keadaan kosong yang
        // ditumpuk di atas garis kisi terbaca seperti teks yang dicoret.
        if (points.Count < 2) return;

        var gridPen = new Pen(gridBrush, 1);
        gridPen.Freeze();
        for (var i = 0; i <= 3; i++)
        {
            var y = plotTop + plotHeight - plotHeight * i / 3.0;
            dc.DrawLine(gridPen, new Point(plotLeft, y), new Point(plotLeft + plotWidth, y));
            if (i == 0) continue;
            var text = Text(Format.Rate(_displayMax * i / 3.0), labelBrush);
            dc.DrawText(text, new Point(plotLeft - text.Width - 8, y - text.Height / 2));
        }

        // Jendela selalu selebar riwayat penuh, dan titik terbaru menempel
        // di kanan. Tanpa itu, grafik muda akan melebar tiap detik dan
        // bentuknya berubah tanpa lalu lintasnya berubah.
        double X(int index)
        {
            var slot = StatsTracker.HistoryLength - points.Count + index;
            return plotLeft + plotWidth * slot / (StatsTracker.HistoryLength - 1.0);
        }

        double Y(double rate) =>
            plotTop + plotHeight - plotHeight * Math.Min(1.0, rate / _displayMax);

        // Area unduh dulu, garisnya belakangan, unggah paling atas.
        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(X(0), plotTop + plotHeight), true, true);
            for (var i = 0; i < points.Count; i++)
                ctx.LineTo(new Point(X(i), Y(points[i].DownloadRate)), false, false);
            ctx.LineTo(new Point(X(points.Count - 1), plotTop + plotHeight), false, false);
        }
        area.Freeze();
        dc.DrawGeometry(fillBrush, null, area);

        DrawLine(dc, points, p => p.DownloadRate, downBrush, 2.2, X, Y);
        DrawLine(dc, points, p => p.UploadRate, upBrush, 1.8, X, Y);

        // Titik di ujung kanan: mata perlu tahu mana yang "sekarang".
        var last = points[points.Count - 1];
        dc.DrawEllipse(downBrush, null,
            new Point(X(points.Count - 1), Y(last.DownloadRate)), 3.4, 3.4);
        dc.DrawEllipse(upBrush, null,
            new Point(X(points.Count - 1), Y(last.UploadRate)), 3.0, 3.0);
    }

    private static void DrawLine(DrawingContext dc, List<StatsPoint> points,
        Func<StatsPoint, double> value, Brush brush, double thickness,
        Func<int, double> x, Func<double, double> y)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(x(0), y(value(points[0]))), false, false);
            for (var i = 1; i < points.Count; i++)
                ctx.LineTo(new Point(x(i), y(value(points[i]))), true, false);
        }
        geometry.Freeze();
        var pen = new Pen(brush, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private Brush Brush(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private FormattedText Text(string text, Brush brush) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI"), 10.5, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
