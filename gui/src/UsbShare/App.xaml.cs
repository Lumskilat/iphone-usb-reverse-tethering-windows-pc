using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using UsbShare.Core;
using UsbShare.ViewModels;

namespace UsbShare;

/// <summary>
/// Memilih mode, lalu mengurus elevasi.
///
/// Elevasinya di sini, bukan di manifest, dan bedanya menentukan apakah
/// aplikasi ini bisa diuji otomatis. Manifest requireAdministrator membuat
/// Windows memunculkan UAC untuk setiap jalan, termasuk --selftest di script
/// build dan --screenshot lewat SSH, dan keduanya akan menggantung menunggu
/// klik yang tidak pernah datang.
///
/// Untuk jalan interaktif, aplikasi menjalankan ulang dirinya sendiri dengan
/// Verb=RunAs lalu keluar. UAC-nya muncul sekali per buka aplikasi, dan
/// karena engine PowerShell mewarisi token GUI, sambung ulang sesudah reset
/// iOS tidak pernah meminta persetujuan lagi. Itu seluruh alasannya GUI yang
/// dielevasi, bukan tiap panggilan engine.
/// </summary>
public partial class App : Application
{
    // Dipegang selama jendela hidup supaya installer dan uninstaller tahu
    // aplikasinya sedang jalan, dan tidak meninggalkan .exe yang terkunci.
    // Mode selftest, screenshot, dan helper tidak membuatnya.
    private static Mutex? _guiMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        // --iphone-mode dan --extract-engine sudah dijawab Program.Main
        // sebelum WPF dimuat; yang sampai ke sini memang butuh jendela,
        // atau butuh mengukur jendela seperti self-test dan screenshot.
        if (Has(args, "--selftest"))
        {
            // Environment.Exit wajib: Shutdown(kode) dari OnStartup teruji
            // mengembalikan 0 biarpun kodenya 1.
            Environment.Exit(SelfTest.Run(args));
            return;
        }

        if (args.Any(a => a.StartsWith("--screenshot", StringComparison.OrdinalIgnoreCase) ||
                          a.StartsWith("--demo-screenshot", StringComparison.OrdinalIgnoreCase)))
        {
            Environment.Exit(Screenshot.Run(args));
            return;
        }

        _guiMutex = new Mutex(initiallyOwned: false, "Local\\UsbShare-Gui");
        var demo = Has(args, "--demo");
        var settings = Settings.Load();

        // Bahasa dan tema bisa ditimpa dari baris perintah, terutama supaya
        // demo bisa dibuka dalam kombinasi tertentu.
        if (Value(args, "--lang=") is { } language) settings.Language = language;
        // Demo saja: ukuran dan tempat yang pasti untuk tangkapan jendela
        // sungguhan, supaya frame tengah animasi bisa dibandingkan dan
        // tepi kanan layar bisa difoto tanpa menyeret jendela user. Demo
        // tidak pernah menyimpan pengaturan, jadi ini tidak meninggalkan
        // ukuran buatan di pengaturan sungguhan.
        if (demo && Value(args, "--width=") is { } widthText &&
            double.TryParse(widthText, out var demoWidth))
        {
            settings.WindowWidth = demoWidth;
            settings.Maximized = false;
        }
        if (demo && Value(args, "--height=") is { } heightText &&
            double.TryParse(heightText, out var demoHeight))
            settings.WindowHeight = demoHeight;
        var loc = new Loc();
        loc.SetLanguage(settings.Language);

        var elevated = IsElevated();
        if (!demo && !elevated)
        {
            if (TryRelaunchElevated(args))
            {
                Shutdown();
                return;
            }
            // User menolak, atau Windows tidak mengizinkan. Aplikasi tetap
            // terbuka dalam keadaan terbatas dengan penjelasan, karena
            // jendela yang hilang tanpa kata adalah jawaban terburuk.
            MessageBox.Show(loc["UacDeclinedBody"], loc["UacDeclinedTitle"],
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        DispatcherUnhandledException += (_, eventArgs) =>
        {
            MessageBox.Show(eventArgs.Exception.Message, loc["ErrorTitle"],
                MessageBoxButton.OK, MessageBoxImage.Error);
            eventArgs.Handled = true;
        };

        ThemeManager.Apply(ThemeManager.Parse(Value(args, "--theme=")) ??
                           ThemeManager.Parse(settings.Theme) ??
                           ThemeManager.DetectWindowsTheme());

        var viewModel = new MainViewModel(settings, demo, elevated || demo);
        if (demo) viewModel.LoadDemo(Value(args, "--state="));
        if (demo && Has(args, "--update-demo")) viewModel.ShowDemoUpdate();
        var window = new MainWindow(viewModel, settings) { DemoMotion = demo ? Value(args, "--motion=") : null };
        if (demo && Value(args, "--pos=") is { } pos)
        {
            var parts = pos.Split(',');
            if (parts.Length == 2 && double.TryParse(parts[0], out var x) &&
                double.TryParse(parts[1], out var y))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = x;
                window.Top = y;
            }
        }
        window.Show();
        // Hanya untuk memeriksa dialognya di layar sungguhan tanpa klik.
        if (Has(args, "--about")) window.ShowAbout();
        viewModel.Initialize();
    }

    public static bool IsElevated() => Elevation.IsElevated();

    /// <summary>True kalau proses administrator berhasil dimulai.</summary>
    private static bool TryRelaunchElevated(string[] args)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = string.Join(" ", args.Select(Quote)),
                UseShellExecute = true, // wajib untuk Verb
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return true;
        }
        catch (Win32Exception)
        {
            return false; // 1223: user memilih Tidak
        }
        catch
        {
            return false;
        }
    }

    private static string Quote(string arg) =>
        arg.Contains(' ') ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;

    private static bool Has(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    public static string? Value(string[] args, string prefix) =>
        args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ?[prefix.Length..];
}
