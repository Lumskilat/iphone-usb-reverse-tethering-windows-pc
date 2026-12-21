using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using UsbShare;
using UsbShare.Core;

namespace UsbShareSetup;

/// <summary>
/// Titik masuknya, dan satu-satunya tempat yang memutuskan mode.
///
/// Kode keluar: 0 berhasil, 1 gagal, 2 dibatalkan atau UAC ditolak.
/// Mode senyap tidak membuka jendela sama sekali dan tidak punya kotak pesan,
/// termasuk saat driver gagal dicopot; log-nya yang bicara.
///
/// Uninstaller menyalin dirinya ke Temp lalu jalan dari sana. Itu bukan detail
/// kecil: uninstaller yang jalan dari folder aplikasi tidak bisa menghapus
/// exe-nya sendiri, jadi "bersih" akan meninggalkan persis satu file dan satu
/// folder. Salinan Temp itu menghapus dirinya sesudah prosesnya pergi.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var options = Options.Parse(args);

        // Bahasa: flag menang, lalu bahasa yang dipilih user di aplikasi
        // (penting untuk uninstaller, yang sebaiknya bicara bahasa yang sama
        // dengan aplikasi yang dia copot), lalu Indonesia.
        Strings.SetLanguage(options.Language ?? LanguageFromSettings() ?? "id");

        var defaultLog = options.LogPath is null
            ? Path.Combine(Path.GetTempPath(),
                options.Uninstall ? "USBShare-Uninstall.log" : "USBShare-Setup.log")
            : null;
        var log = new Log(options.LogPath ?? (options.Demo || options.SelfTest ? null : defaultLog));
        foreach (var unknown in options.Unknown) log.Write($"Argumen tidak dikenal, diabaikan: {unknown}");

        try
        {
            if (options.SelfTest) return SelfTest.Run(options);
            if (options.MakePayload) return Payload.MakeDelta(options, log);
            if (options.VerifyPayload) return Payload.Verify(log);

            // Demo dan self-test tidak pernah meminta UAC dan tidak menulis
            // apa pun. Sisanya elevasi sekali, di awal, sebelum jendela apa
            // pun muncul — bukan di tengah wizard sesudah orang memilih folder.
            if (!options.Demo && !Elevation.IsElevated())
            {
                var relaunched = RelaunchElevated(args, log);
                if (relaunched is not null) return relaunched.Value;
                if (options.Silent)
                {
                    log.Write("Hak administrator ditolak; mode senyap berhenti tanpa menyentuh apa pun.");
                    return 2;
                }
                return RunWindow(options, log, null, Strings.T("ErrorAdmin"));
            }

            if (options.Uninstall && !options.Demo && !options.FromTemp)
                return HandOverToTempCopy(options, log);

            if (options.WaitPid > 0) WaitForProcess(options.WaitPid, log);

            var payload = options.Uninstall ? TryPayload(log) : TryPayload(log);
            var exit = options.Silent
                ? RunSilent(options, log, payload)
                : RunWindow(options, log, payload,
                    !options.Uninstall && !options.Demo && payload is null
                        ? Strings.T("ErrorNoPayload")
                        : null);

            // Salinan Temp uninstaller menghapus dirinya, ekstraksi .NET-nya,
            // dan log bawaannya kalau bersih. Log yang diminta sendiri lewat
            // /LOG= tidak disentuh, dan log kegagalan tetap tinggal supaya ada
            // yang bisa dibaca.
            if (options.FromTemp && exit == 0)
                Engine.ScheduleSelfDeletion(options.LogPath is null ? defaultLog : null);
            else if (options.FromTemp)
                Engine.ScheduleSelfDeletion(null);
            return exit;
        }
        catch (Exception ex)
        {
            log.Write($"GAGAL: {ex}");
            return 1;
        }
    }

    private static Payload? TryPayload(Log log)
    {
        try { return Payload.OpenEmbedded(); }
        catch (Exception ex)
        {
            log.Write($"Payload tidak terbaca: {ex.Message}");
            return null;
        }
    }

    private static int RunSilent(Options options, Log log, Payload? payload)
    {
        try
        {
            if (options.Uninstall)
            {
                var directory = options.AppDir ?? Engine.FindExisting()?.Directory
                                ?? Engine.DefaultDirectory;
                var version = payload?.Info.Version
                              ?? Engine.FindExisting()?.Version
                              ?? "1.5.0";
                var removeDriver = Engine.ShouldRemoveDriver(
                    Engine.DriverInstalled(), silent: true, options.RemoveDriver, userSaidYes: false);
                var result = Engine.Uninstall(directory, version, removeDriver, silent: true, log);
                if (result.DriverFailed)
                    log.Write($"Driver tidak selesai dicopot (kode {result.DriverCode}); " +
                              "USB Share tetap terhapus bersih.");
                return 0;
            }

            if (payload is null)
            {
                log.Write("Setup ini tidak membawa payload.");
                return 1;
            }
            var target = options.Directory ?? Engine.FindExisting()?.Directory ?? Engine.DefaultDirectory;
            Engine.Install(payload, target, options.StartMenu, options.DesktopIcon, log);
            return 0;
        }
        catch (Exception ex)
        {
            log.Write($"GAGAL: {ex.Message}");
            return 1;
        }
    }

    private static int RunWindow(Options options, Log log, Payload? payload, string? startupError)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        // Tema mengikuti Windows. Setup tidak menyimpan pilihan tema sendiri:
        // dia dibuka dua kali dalam hidup sebuah PC, dan file pengaturan baru
        // justru akan jadi jejak yang harus dibersihkan uninstaller.
        var theme = ThemeManager.Parse(options.Theme) ?? ThemeManager.DetectWindowsTheme();
        app.Resources.MergedDictionaries.Add(ThemeManager.LoadDictionary(theme));
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("Styles.xaml", UriKind.Relative),
        });
        ThemeManager.Apply(theme);

        var window = new SetupWindow(options, log, payload, startupError);
        app.Run(window);
        return window.Result;
    }

    /// <summary>
    /// Menjalankan ulang diri sendiri sebagai administrator. Mengembalikan
    /// kode keluar proses anaknya untuk mode senyap, 0 untuk interaktif yang
    /// jendelanya sudah diambil alih anaknya, atau null kalau UAC ditolak.
    /// </summary>
    private static int? RelaunchElevated(string[] args, Log log)
    {
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!,
                string.Join(' ', args.Select(a => a.Contains(' ') ? Options.Quote(a) : a)))
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            using var child = Process.Start(info);
            if (child is null) return null;
            // Ditunggu, supaya script yang memanggil /VERYSILENT mendapat kode
            // keluar yang berarti, bukan 0 dari proses yang cuma meneruskan.
            child.WaitForExit();
            return child.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            log.Write("Permintaan administrator ditolak user.");
            return null;
        }
        catch (Exception ex)
        {
            log.Write($"Elevasi gagal: {ex.Message}");
            return null;
        }
    }

    private static int HandOverToTempCopy(Options options, Log log)
    {
        var self = Environment.ProcessPath!;
        var appDir = options.AppDir
                     ?? Path.GetDirectoryName(self)
                     ?? Engine.DefaultDirectory;
        var copy = Path.Combine(Path.GetTempPath(),
            $"USBShare-Uninstall-{Guid.NewGuid().ToString("N")[..8]}.exe");
        File.Copy(self, copy, true);
        log.Write($"Uninstaller jalan dari salinan Temp {copy}, supaya dia bisa menghapus foldernya sendiri.");
        var child = Process.Start(new ProcessStartInfo(copy,
            options.ToTempUninstallArguments(appDir, Environment.ProcessId))
        {
            UseShellExecute = false,
        });
        // Proses ini harus pergi sekarang: dia tinggal di folder yang akan
        // dihapus. Salinan Temp menunggu pid ini sebelum mulai, jadi tidak ada
        // balapan. Akibatnya perintah uninstall kembali sebelum kerjanya
        // selesai, persis seperti Inno dulu; log-nya yang menandai selesai.
        return child is null ? 1 : 0;
    }

    private static void WaitForProcess(int pid, Log log)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.WaitForExit(30_000))
                log.Write($"Proses asal {pid} tidak pergi dalam 30 detik; diteruskan saja.");
        }
        catch (ArgumentException)
        {
            // Sudah pergi, yang memang kita mau.
        }
    }

    private static string? LanguageFromSettings()
    {
        try
        {
            var file = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UsbShare", "settings.json");
            if (!File.Exists(file)) return null;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return json.RootElement.TryGetProperty("Language", out var value)
                ? Options.NormalizeLanguage(value.GetString())
                : null;
        }
        catch
        {
            return null;
        }
    }
}
