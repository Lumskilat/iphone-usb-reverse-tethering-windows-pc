using System.Diagnostics;
using System.IO;
using System.Text;

namespace UsbShare.Core;

public sealed class EngineRunResult
{
    public int ExitCode { get; set; } = -1;
    public Probe? Probe { get; set; }
    public string? ProbeJson { get; set; }
    public bool TimedOut { get; set; }
    public bool Cancelled { get; set; }
    public bool Success => ExitCode == 0 && !TimedOut && !Cancelled;
}

/// <summary>
/// Satu-satunya tempat GUI menyentuh engine PowerShell.
///
/// Pembagian kerjanya tegas: urutan mode switch, registry usbccgp, dan ICS
/// semuanya milik USB-Share.ps1, yang sudah membuktikan urutan itu di
/// perangkat sungguhan. GUI tidak menulis ulang satu langkah pun dari sana.
/// Yang dilakukan file ini hanya menemukan script-nya, menjalankannya tanpa
/// jendela konsol, mengalirkan baris @@EVENT@@ ke log, dan membunuhnya kalau
/// dia menggantung atau user menekan Berhenti.
///
/// Karena GUI sudah berjalan sebagai administrator (lihat App.xaml.cs),
/// proses engine mewarisi token yang sama. Itulah sebabnya sambung ulang
/// tidak pernah memunculkan UAC lagi.
/// </summary>
public sealed class EngineClient
{
    public const string EngineFileName = "USB-Share.ps1";
    public const string SetupFileName = "Setup.ps1";
    public const string UninstallFileName = "Uninstall.ps1";

    public EngineClient(string? enginePath = null)
    {
        (EnginePath, Source) = enginePath is not null
            ? (enginePath, "eksplisit")
            : Resolve();
    }

    /// <summary>
    /// Urutan pencariannya, dan alasan tiap langkahnya:
    ///
    /// 1. USBSHARE_ENGINE_DIR, hanya kalau orang memasangnya sendiri. Ini jalan
    ///    keluar untuk menguji script hasil editan dengan .exe portable, dan
    ///    dia eksplisit justru supaya tidak ada yang terjadi diam-diam.
    /// 2. Engine bawaan, untuk build portable dan setup. Build itu tidak pernah
    ///    melirik folder di sekitarnya, jadi .exe yang disalin ke dalam folder
    ///    project tetap menjalankan engine yang seversi dengannya.
    /// 3. Pencarian naik folder, hanya untuk build dev yang memang tidak
    ///    membawa bundel. Di sanalah cara kerja lama tinggal, utuh.
    /// </summary>
    public static (string? Path, string Source) Resolve()
    {
        if (Environment.GetEnvironmentVariable("USBSHARE_ENGINE_DIR") is { Length: > 0 } dir)
        {
            var candidate = Path.Combine(dir, EngineFileName);
            if (File.Exists(candidate)) return (candidate, "USBSHARE_ENGINE_DIR");
        }
        if (EngineBundle.IsBundled)
        {
            var extracted = EngineBundle.EnsureExtracted();
            return extracted is null
                ? (null, "bawaan (gagal dikeluarkan)")
                : (Path.Combine(extracted, EngineFileName), "bawaan");
        }
        return (FindEngine(), "folder project");
    }

    public string? EnginePath { get; }

    /// <summary>"bawaan", "folder project", atau nama penimpanya. Masuk log dan
    /// diagnostik, karena "engine mana yang barusan jalan" adalah pertanyaan
    /// pertama tiap laporan masalah.</summary>
    public string Source { get; }

    public string? EngineDirectory =>
        EnginePath is null ? null : Path.GetDirectoryName(EnginePath);

    public string? SetupPath => Sibling(SetupFileName);
    public string? UninstallPath => Sibling(UninstallFileName);

    private string? Sibling(string name)
    {
        if (EngineDirectory is null) return null;
        var path = Path.Combine(EngineDirectory, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Di samping .exe dulu, lalu naik sampai tujuh folder induk. Itu menutup
    /// tata letak yang wajar semuanya: .exe di folder project, di gui\dist\…,
    /// atau di src\UsbShare\bin\Debug\net10.0-windows\ saat dikembangkan.
    /// </summary>
    public static string? FindEngine(string? startDirectory = null)
    {
        var directory = startDirectory ?? AppContext.BaseDirectory;
        for (var depth = 0; depth <= 7 && !string.IsNullOrEmpty(directory); depth++)
        {
            var candidate = Path.Combine(directory, EngineFileName);
            if (File.Exists(candidate)) return candidate;
            directory = Path.GetDirectoryName(directory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        return null;
    }

    public Task<EngineRunResult> ProbeAsync(bool full, Action<EngineEvent>? onEvent,
        CancellationToken token) =>
        RunAsync(full ? new[] { "probe", "-Full" } : new[] { "probe" },
            onEvent, full ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(20), token);

    public Task<EngineRunResult> OnAsync(Action<EngineEvent>? onEvent, CancellationToken token) =>
        RunAsync(new[] { "on", "-NoWait" }, onEvent, TimeSpan.FromMinutes(4), token);

    public Task<EngineRunResult> IcsAsync(Action<EngineEvent>? onEvent, CancellationToken token) =>
        RunAsync(new[] { "ics" }, onEvent, TimeSpan.FromMinutes(2), token);

    public Task<EngineRunResult> OffAsync(Action<EngineEvent>? onEvent, CancellationToken token) =>
        RunAsync(new[] { "off" }, onEvent, TimeSpan.FromMinutes(2), token);

    /// <summary>
    /// Menjalankan satu perintah engine. Perintahnya selalu argumen pertama
    /// sesudah -File karena dia parameter Position 0 di script; switch
    /// seperti -NoWait, -Full, dan -GuiEvents menyusul di belakangnya.
    /// </summary>
    public async Task<EngineRunResult> RunAsync(string[] command, Action<EngineEvent>? onEvent,
        TimeSpan timeout, CancellationToken token)
    {
        var result = new EngineRunResult();
        if (EnginePath is null) return result;

        var arguments = new StringBuilder();
        arguments.Append("-NoProfile -ExecutionPolicy Bypass -File ");
        arguments.Append('"').Append(EnginePath).Append('"');
        foreach (var part in command) arguments.Append(' ').Append(part);
        arguments.Append(" -GuiEvents");
        return await RunPowerShellAsync(arguments.ToString(), onEvent, timeout, token);
    }

    /// <summary>
    /// Menjalankan Setup.ps1 atau Uninstall.ps1 dengan keluarannya mengalir
    /// ke log yang sama. Keduanya tetap mesinnya: logika driver dan registry
    /// tidak ditulis ulang di C#.
    ///
    /// Stdin dialihkan dengan sengaja. Kedua script mengakhiri dirinya dengan
    /// "press any key" hanya kalau stdin bukan alihan, jadi tanpa ini proses
    /// tersembunyi itu akan menggantung selamanya menunggu tombol yang tidak
    /// bisa ditekan siapa pun. GUI juga harus sudah administrator; kalau
    /// tidak, script-nya mengelevasi dirinya ke proses baru dan seluruh
    /// keluarannya hilang dari sini, jadi pemanggil wajib memeriksa itu dulu.
    /// </summary>
    public async Task<EngineRunResult> RunScriptAsync(string scriptPath, string extraArguments,
        Action<EngineEvent>? onEvent, TimeSpan timeout, CancellationToken token)
    {
        var arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\" " +
                        extraArguments;
        return await RunPowerShellAsync(arguments, onEvent, timeout, token, plainLevel: "INFO");
    }

    private async Task<EngineRunResult> RunPowerShellAsync(string argumentLine,
        Action<EngineEvent>? onEvent, TimeSpan timeout, CancellationToken token,
        string plainLevel = "DBG")
    {
        var result = new EngineRunResult();
        var arguments = argumentLine;

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = arguments,
            WorkingDirectory = EngineDirectory ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        // Engine memilih helper mode iPhone dari sini dulu, jadi GUI yang
        // sedang jalan inilah yang dipakai walau .exe-nya di gui\dist dan
        // salinan lama masih duduk di folder project. Tanpa baris ini,
        // "tanpa Python" bisa diam-diam berarti helper versi kemarin.
        if (Environment.ProcessPath is { } self)
            startInfo.Environment["USBSHARE_EXE"] = self;

        using var process = new Process { StartInfo = startInfo };

        void Handle(string? line, bool isError)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (EngineProtocol.TryParseEvent(line, out var engineEvent) && engineEvent is not null)
            {
                onEvent?.Invoke(engineEvent);
                return;
            }
            if (EngineProtocol.TryParseProbe(line, out var probe) && probe is not null)
            {
                result.Probe = probe;
                result.ProbeJson = line.Trim();
                return;
            }
            // Keluaran PowerShell biasa. Bukan log terstruktur, tapi saat
            // sesuatu gagal justru baris-baris inilah yang menjelaskan.
            onEvent?.Invoke(new EngineEvent
            {
                Level = isError ? "WARN" : plainLevel,
                Message = line.Trim(),
                Time = DateTimeOffset.Now,
            });
        }

        process.OutputDataReceived += (_, e) => Handle(e.Data, isError: false);
        process.ErrorDataReceived += (_, e) => Handle(e.Data, isError: true);

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            onEvent?.Invoke(new EngineEvent
            {
                Level = "ERR",
                Message = "powershell.exe: " + ex.Message,
                Time = DateTimeOffset.Now,
            });
            return result;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            // WaitForExit tanpa argumen memastikan handler baris terakhir
            // selesai; tanpa ini event penutup engine kadang hilang.
            process.WaitForExit();
            result.ExitCode = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = token.IsCancellationRequested;
            result.TimedOut = !result.Cancelled;
            try
            {
                // Seluruh pohonnya: engine memanggil python, dan python yang
                // tertinggal memegang perangkat USB-nya.
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Sudah keluar sendiri di antara dua pemeriksaan itu.
            }
            try { process.WaitForExit(5000); } catch { }
        }

        return result;
    }

    /// <summary>
    /// Membuka Setup.ps1 di konsol PowerShell yang terlihat. Setup memasang
    /// driver dan menulis banyak hal yang layak dibaca user, jadi dia tidak
    /// disembunyikan di belakang log GUI. Hanya dipanggil dari klik user.
    /// </summary>
    public bool LaunchSetup(bool alreadyElevated)
    {
        var setup = SetupPath;
        if (setup is null) return false;

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -NoExit -File \"" + setup + "\"",
            WorkingDirectory = EngineDirectory ?? AppContext.BaseDirectory,
            UseShellExecute = true,
        };
        // GUI biasanya sudah administrator dan konsolnya mewarisi itu.
        // Kalau tidak, minta elevasi untuk konsol ini saja.
        if (!alreadyElevated) startInfo.Verb = "runas";

        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false; // termasuk user menolak UAC konsol setup
        }
    }
}
