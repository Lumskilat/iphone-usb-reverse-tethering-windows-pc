using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using UsbShare.ViewModels;

namespace UsbShare;

/// <summary>
/// Merender jendela utama jadi PNG tanpa pernah menampilkannya, di atas
/// wallpaper contoh yang diburamkan seperti akrilik Windows. Bagian
/// wallpaper dan akrilik simulasinya warisan kit glass apa adanya.
///
///   USBShare.exe --demo --lang=id --theme=gelap --screenshot=keluar.png
///   USBShare.exe --demo --lang=en --theme=gelap --screenshot=keluar.png
///   USBShare.exe --demo --lang=id --theme=terang --screenshot=keluar.png
///   USBShare.exe --demo --lang=en --theme=terang --state=awal --screenshot=keluar.png
///
/// Keadaan "awal" adalah keadaan aplikasi baru dibuka dengan nama perangkat
/// sungguhan yang panjang dan separuh baris masih kosong. Dia wajib ikut
/// dirender: demo terhubung dengan nama pendek itulah yang membuat bug
/// tata letak 1.0.0 lolos sampai ke layar user.
///
/// Demo adalah default di sini: screenshot tanpa data hanya membuktikan
/// panel kosong bisa digambar, dan tidak menangkap binding yang putus.
/// Mode ini tidak menyentuh engine, tidak membaca adapter, dan tidak
/// meminta administrator.
///
/// Batasnya tetap sama seperti kit: wallpaper di gambar itu buatan. Di layar
/// sungguhan yang diburamkan adalah wallpaper user sendiri, jadi gambar ini
/// jujur soal tata letak dan keterbacaan, bukan soal warna akhirnya.
/// </summary>
public static class Screenshot
{
    private const int Margin = 48;

    public static int Run(string[] args)
    {
        var path = App.Value(args, "--screenshot=") ??
                   App.Value(args, "--demo-screenshot=") ??
                   System.IO.Path.Combine(System.IO.Path.GetTempPath(), "usbshare.png");
        var width = ReadInt(args, "--width=", 1120);
        var height = ReadInt(args, "--height=", 780);
        var scale = ReadInt(args, "--scale=", 2);
        var theme = ThemeManager.Parse(App.Value(args, "--theme=")) ?? GlassTheme.Gelap;
        var plain = args.Any(a => a.Equals("--tanpa-wallpaper", StringComparison.OrdinalIgnoreCase));

        try
        {
            ThemeManager.Apply(theme);

            // Pengaturan sekali pakai: screenshot tidak boleh membaca atau
            // mengubah pilihan user yang sebenarnya.
            var settings = new Settings
            {
                WindowWidth = width,
                WindowHeight = height,
                Language = App.Value(args, "--lang=") ?? "id",
                Theme = ThemeManager.Name(theme),
            };
            var viewModel = new MainViewModel(settings, demo: true, elevated: true);
            viewModel.LoadDemo(App.Value(args, "--state="));

            var window = new MainWindow(viewModel, settings);
            var root = (FrameworkElement)window.Content;
            // Melepas isi jendela memutus warisan dari jendelanya: DataContext
            // hilang sehingga semua binding kosong, dan warna teks kembali
            // hitam. Ini kejadian beneran di kit glass, jadi yang diwariskan
            // dipasang ulang eksplisit sebelum dilepas.
            root.DataContext = viewModel;
            root.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            TextElement.SetFontFamily(root,
                (FontFamily)System.Windows.Application.Current.Resources["AppFont"]);
            TextElement.SetFontSize(root, 14);
            window.Content = null;

            FrameworkElement scene;
            int sceneWidth, sceneHeight;
            if (plain)
            {
                scene = root;
                sceneWidth = width;
                sceneHeight = height;
            }
            else
            {
                sceneWidth = width + Margin * 2;
                sceneHeight = height + Margin * 2;
                scene = Compose(root, width, height, sceneWidth, sceneHeight, scale, theme);
            }

            scene.Measure(new Size(sceneWidth, sceneHeight));
            scene.Arrange(new Rect(0, 0, sceneWidth, sceneHeight));
            scene.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            window.ScrollLogToEnd();
            scene.UpdateLayout();

            var bitmap = new RenderTargetBitmap(sceneWidth * scale, sceneHeight * scale,
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(scene);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using (var stream = File.Create(path)) encoder.Save(stream);
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(path + ".error.txt", ex.ToString()); } catch { }
            return 1;
        }
    }

    /// <summary>Wallpaper tajam di luar, akrilik simulasi di dalam persegi jendela.</summary>
    private static FrameworkElement Compose(FrameworkElement root, int width, int height,
        int sceneWidth, int sceneHeight, int scale, GlassTheme theme)
    {
        var wallpaper = Render(Wallpaper(sceneWidth, sceneHeight), sceneWidth, sceneHeight, scale);
        var blurred = Blur(wallpaper, sceneWidth, sceneHeight, scale);

        var canvas = new Canvas { Width = sceneWidth, Height = sceneHeight };
        canvas.Children.Add(new Image
        {
            Source = wallpaper,
            Width = sceneWidth,
            Height = sceneHeight,
            Stretch = Stretch.Fill,
        });

        // Bayangan jendela. Tanpa ini pratinjaunya terlihat seperti potongan
        // gambar, bukan jendela yang melayang di atas desktop.
        var shadow = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(14),
            Background = Brushes.Black,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 46, ShadowDepth = 12,
                Direction = 270, Opacity = 0.5,
            },
        };
        Canvas.SetLeft(shadow, Margin);
        Canvas.SetTop(shadow, Margin);
        canvas.Children.Add(shadow);

        var windowArea = new Grid
        {
            Width = width,
            Height = height,
            // Sudut membulat jendela Windows 11. Border WPF tidak memotong
            // anaknya mengikuti sudut, jadi Clip-nya dipasang eksplisit.
            Clip = new RectangleGeometry(new Rect(0, 0, width, height), 14, 14),
        };

        // Wallpaper yang sama, diburamkan, digeser supaya sejajar dengan
        // versi tajamnya di luar jendela. Kalau tidak sejajar, otaknya
        // langsung membaca gambar ini sebagai tempelan.
        windowArea.Children.Add(new Image
        {
            Source = blurred,
            Width = sceneWidth,
            Height = sceneHeight,
            Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-Margin, -Margin, 0, 0),
        });

        // Tint akrilik DWM. Ini lapis yang paling menentukan keterbacaan,
        // dan juga yang paling tidak bisa kita ketahui persis nilainya,
        // jadi angkanya dipilih di tengah, bukan yang paling dramatis.
        windowArea.Children.Add(new Rectangle
        {
            Fill = new SolidColorBrush(theme == GlassTheme.Gelap
                ? Color.FromArgb(0x73, 0x0E, 0x14, 0x20)
                : Color.FromArgb(0x8C, 0xF0, 0xF4, 0xFA)),
        });
        windowArea.Children.Add(new Rectangle { Fill = NoiseBrush(), IsHitTestVisible = false });
        windowArea.Children.Add(root);
        windowArea.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(theme == GlassTheme.Gelap
                ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)),
            IsHitTestVisible = false,
        });

        Canvas.SetLeft(windowArea, Margin);
        Canvas.SetTop(windowArea, Margin);
        canvas.Children.Add(windowArea);
        return canvas;
    }

    private static RenderTargetBitmap Render(Visual visual, int width, int height, int scale)
    {
        var bitmap = new RenderTargetBitmap(width * scale, height * scale,
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static RenderTargetBitmap Blur(BitmapSource source, int width, int height, int scale)
    {
        var image = new Image
        {
            Source = source,
            Width = width,
            Height = height,
            Stretch = Stretch.Fill,
            Effect = new BlurEffect { Radius = 42, KernelType = KernelType.Gaussian },
        };
        image.Measure(new Size(width, height));
        image.Arrange(new Rect(0, 0, width, height));
        image.UpdateLayout();
        return Render(image, width, height, scale);
    }

    /// <summary>Butiran halus akrilik. Kaca tanpa butiran terlihat seperti plastik.</summary>
    private static ImageBrush NoiseBrush()
    {
        const int size = 128;
        var pixels = new byte[size * size * 4];
        var random = new Random(42);
        for (var i = 0; i < size * size; i++)
        {
            var value = (byte)random.Next(0, 256);
            pixels[i * 4] = value;
            pixels[i * 4 + 1] = value;
            pixels[i * 4 + 2] = value;
            pixels[i * 4 + 3] = 13; // sekitar 5 persen, lebih dari ini jadi kotor
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        return new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
        };
    }

    /// <summary>
    /// Wallpaper contoh: senja aurora di atas gunung dan danau. Sengaja
    /// berwarna kuat dan punya detail tajam, karena wallpaper polos akan
    /// membuat kaca seburuk apa pun terlihat baik-baik saja.
    /// </summary>
    private static DrawingVisual Wallpaper(int w, int h)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();

        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1) };
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x0B, 0x14, 0x3D), 0));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x2A, 0x1E, 0x63), 0.34));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(0x6D, 0x2A, 0x6E), 0.58));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(0xC2, 0x4B, 0x6B), 0.76));
        sky.GradientStops.Add(new GradientStop(Color.FromRgb(0xF2, 0x8C, 0x5C), 0.9));
        dc.DrawRectangle(sky, null, new Rect(0, 0, w, h));

        // Bintang, hanya di langit atas.
        var random = new Random(7);
        for (var i = 0; i < 260; i++)
        {
            var y = random.NextDouble() * h * 0.5;
            var alpha = (byte)(200 * (1 - y / (h * 0.55)) + 30);
            var r = random.NextDouble() < 0.12 ? 1.7 : 1.0;
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF)), null,
                new Point(random.NextDouble() * w, y), r, r);
        }

        // Pita aurora.
        Aurora(dc, w, h, 0.10, Color.FromArgb(0x59, 0x2D, 0xD4, 0xBF), 90);
        Aurora(dc, w, h, 0.20, Color.FromArgb(0x40, 0x38, 0xBD, 0xF8), 70);
        Aurora(dc, w, h, 0.30, Color.FromArgb(0x33, 0xA7, 0x8B, 0xFA), 60);

        // Matahari rendah di kanan, dengan cahayanya.
        var sun = new Point(w * 0.76, h * 0.72);
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0xFF, 0xC9, 0x7A), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0xF5, 0x8C, 0x5C), 0.4));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xF5, 0x8C, 0x5C), 1));
        dc.DrawEllipse(glow, null, sun, w * 0.30, w * 0.30);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xDF, 0xA8)), null, sun, 46, 46);

        // Gunung tiga lapis.
        Mountains(dc, w, h, 0.66, 0.10, Color.FromRgb(0x3A, 0x2C, 0x5E), 3);
        Mountains(dc, w, h, 0.74, 0.13, Color.FromRgb(0x23, 0x1D, 0x44), 11);
        Mountains(dc, w, h, 0.82, 0.10, Color.FromRgb(0x12, 0x14, 0x2E), 19);

        // Danau di bawah, memantulkan senjanya.
        var lakeTop = h * 0.86;
        var lake = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        lake.GradientStops.Add(new GradientStop(Color.FromRgb(0x7A, 0x3D, 0x63), 0));
        lake.GradientStops.Add(new GradientStop(Color.FromRgb(0x1B, 0x1E, 0x45), 0.55));
        lake.GradientStops.Add(new GradientStop(Color.FromRgb(0x0A, 0x0E, 0x28), 1));
        dc.DrawRectangle(lake, null, new Rect(0, lakeTop, w, h - lakeTop));
        for (var i = 0; i < 90; i++)
        {
            var y = lakeTop + random.NextDouble() * (h - lakeTop);
            var x = w * 0.76 + (random.NextDouble() - 0.5) * w * 0.42 * ((y - lakeTop) / (h - lakeTop) + 0.25);
            var len = 14 + random.NextDouble() * 70;
            var alpha = (byte)random.Next(50, 170);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xB4, 0x7A)), null,
                new Rect(x - len / 2, y, len, 2.2));
        }

        return visual;
    }

    private static void Aurora(DrawingContext dc, int w, int h, double baseY, Color color, double thickness)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(-40, h * (baseY + 0.10)), true, true);
            ctx.BezierTo(new Point(w * 0.28, h * (baseY - 0.06)),
                new Point(w * 0.52, h * (baseY + 0.14)),
                new Point(w + 40, h * (baseY - 0.02)), true, false);
            ctx.LineTo(new Point(w + 40, h * (baseY - 0.02) + thickness), true, false);
            ctx.BezierTo(new Point(w * 0.52, h * (baseY + 0.14) + thickness),
                new Point(w * 0.28, h * (baseY - 0.06) + thickness),
                new Point(-40, h * (baseY + 0.10) + thickness), true, false);
        }
        geometry.Freeze();

        // Pita yang tepinya tajam terlihat seperti stiker; gradien vertikal
        // yang memudar di dua sisi membuatnya terbaca sebagai cahaya.
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0));
        brush.GradientStops.Add(new GradientStop(color, 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        dc.DrawGeometry(brush, null, geometry);
    }

    private static void Mountains(DrawingContext dc, int w, int h, double baseY, double amplitude,
        Color color, int seed)
    {
        var random = new Random(seed);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(-20, h), true, true);
            var x = -20.0;
            while (x < w + 20)
            {
                var peakX = x + 60 + random.NextDouble() * 150;
                var peakY = h * (baseY - amplitude * (0.35 + random.NextDouble() * 0.85));
                ctx.LineTo(new Point(peakX, peakY), true, false);
                x = peakX + 50 + random.NextDouble() * 130;
                ctx.LineTo(new Point(x, h * (baseY + random.NextDouble() * 0.03)), true, false);
            }
            ctx.LineTo(new Point(w + 20, h), true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(new SolidColorBrush(color), null, geometry);
    }

    private static int ReadInt(string[] args, string prefix, int fallback)
    {
        var raw = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
        return int.TryParse(raw, out var value) && value > 0 ? value : fallback;
    }
}
