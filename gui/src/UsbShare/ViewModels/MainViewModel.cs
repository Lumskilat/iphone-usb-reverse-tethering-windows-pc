using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using UsbShare.Core;

namespace UsbShare.ViewModels;

/// <summary>Satu baris daftar setup.</summary>
public sealed class SetupItem
{
    public string Label { get; set; } = "";
    public string Glyph { get; set; } = "";

    /// <summary>"ok", "bad", atau "unknown". Warnanya dipilih XAML dari kamus
    /// tema, bukan dari sini: brush tetap di view model membuat hijau terang
    /// yang enak di kaca gelap jadi pucat di kaca terang.</summary>
    public string State { get; set; } = "unknown";
    public string Note { get; set; } = "";
}

/// <summary>
/// Orkestrasi dan tampilan. Keputusan ada di WatchdogMachine, urutan driver
/// ada di engine PowerShell, angka ada di StatsTracker; file ini yang
/// mempertemukan ketiganya dengan jam dan layar.
///
/// Irama kerjanya dua laju yang berbeda jauh. Probe engine bisa makan
/// beberapa detik (PnP, COM untuk ICS), jadi dia jalan tiap tiga detik saat
/// sesi aktif dan sepuluh detik saat diam, tidak pernah bertumpuk, dan
/// dilewati selama operasi engine berjalan. Counter byte dibaca .NET
/// langsung tiap detik, karena itu murah dan grafik butuh kelancaran.
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    private static readonly Brush GreenBrush = Frozen(0x22, 0xC5, 0x5E);
    private static readonly Brush AmberBrush = Frozen(0xF5, 0x9E, 0x0B);
    private static readonly Brush RedBrush = Frozen(0xEF, 0x44, 0x44);
    private static readonly Brush BlueBrush = Frozen(0x38, 0xBD, 0xF8);
    private static readonly Brush GrayBrush = Frozen(0x8B, 0x98, 0xA9);

    private readonly Settings _settings;
    private readonly EngineClient _engine = new();
    private readonly WatchdogMachine _machine = new();
    private readonly StatsTracker _stats = new();
    private readonly LogService _logFile;
    private readonly bool _demo;
    private readonly bool _elevated;

    private Probe? _probe;
    private string? _probeJson;
    private DateTimeOffset? _sessionStarted;
    private DateTimeOffset _nextProbe = DateTimeOffset.MinValue;
    private DateTimeOffset _lastProbeComplaint = DateTimeOffset.MinValue;
    private bool _probeRunning;
    private bool _operationRunning;
    private bool _stopping;
    private bool _driverRunning;
    private bool _driverUninstalling;
    // Diatur sinkron di OnEngineEvent saat engine/Setup mengirim token
    // USBSHARE_REBOOT_REQUIRED, dibaca sesudah operasinya selesai.
    private bool _rebootRequired;
    private CancellationTokenSource? _operationCancel;
    private Task? _operationTask;
    private string _setupSignature = "";
    private List<StatsPoint> _graphPoints = new();
    private DispatcherTimer? _timer;

    // Tahap engine yang sedang jalan, plus jamnya. Inilah yang membuat
    // "menghubungkan" bergerak: subteks menyebut apa yang sedang ditunggu
    // dan berapa lama operasi ini sudah jalan, jadi penantian Windows yang
    // panjang terbaca sebagai penantian, bukan aplikasi yang menggantung.
    private string? _stage;
    private DateTimeOffset? _operationStarted;
    private DateTimeOffset? _connectStarted;
    private bool _connectWasRecovery;

    public MainViewModel(Settings settings, bool demo = false, bool elevated = true)
    {
        _settings = settings;
        _demo = demo;
        if (demo) settings.Transient = true; // demo tidak pernah menulis pengaturan user
        _elevated = elevated;
        _logFile = new LogService(demo ? null : AppPaths.LogDirectory);
        _machine.AutoReconnect = settings.AutoReconnect;
        L.SetLanguage(settings.Language);

        ToggleSessionCommand = new RelayCommand(() => _ = ToggleSessionAsync());
        InstallDriverCommand = new RelayCommand(() => _ = DriverAsync(uninstall: false));
        UninstallDriverCommand = new RelayCommand(() => _ = DriverAsync(uninstall: true));
        DiagnosticsCommand = new RelayCommand(() => _ = DiagnosticsAsync());
        CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);
        CopyLogCommand = new RelayCommand(CopyLog);
        ExportLogCommand = new RelayCommand(ExportLog);
        ClearLogCommand = new RelayCommand(() => LogEntries.Clear());
        ToggleLogCommand = new RelayCommand(() => LogExpanded = !LogExpanded);
        SetIndonesianCommand = new RelayCommand(() => SetLanguage("id"));
        SetEnglishCommand = new RelayCommand(() => SetLanguage("en"));
        SetDarkCommand = new RelayCommand(() => SetTheme(dark: true));
        SetLightCommand = new RelayCommand(() => SetTheme(dark: false));
        CheckUpdateCommand = new RelayCommand(() => _ = CheckUpdateAsync(manual: true));
        OpenUpdateCommand = new RelayCommand(OpenUpdate);
        DismissUpdateCommand = new RelayCommand(() => UpdatePopupVisible = false);

        ThemeManager.Changed += () =>
        {
            OnPropertyChanged(nameof(IsDark));
            OnPropertyChanged(nameof(IsLight));
        };
    }

    public Loc L { get; } = new();
    public ObservableCollection<LogEntry> LogEntries { get; } = new();
    public ObservableCollection<SetupItem> SetupItems { get; } = new();

    public RelayCommand ToggleSessionCommand { get; }
    public RelayCommand InstallDriverCommand { get; }
    public RelayCommand UninstallDriverCommand { get; }
    public RelayCommand DiagnosticsCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }
    public RelayCommand CopyLogCommand { get; }
    public RelayCommand ExportLogCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand ToggleLogCommand { get; }
    public RelayCommand SetIndonesianCommand { get; }
    public RelayCommand SetEnglishCommand { get; }
    public RelayCommand SetDarkCommand { get; }
    public RelayCommand SetLightCommand { get; }
    public RelayCommand CheckUpdateCommand { get; }
    public RelayCommand OpenUpdateCommand { get; }
    public RelayCommand DismissUpdateCommand { get; }

    // --- Keadaan besar --------------------------------------------------------

    public bool SessionActive => _machine.SessionActive;
    public Visibility StartVisibility => SessionActive ? Visibility.Collapsed : Visibility.Visible;
    public Visibility StopVisibility => SessionActive ? Visibility.Visible : Visibility.Collapsed;
    public bool CanStart => _demo || (_elevated && _engine.EnginePath is not null && !_stopping && !_driverRunning);

    public string StateText => _stopping ? L["Stopping"] : L[_machine.State switch
    {
        SessionState.WaitingPhone => "StateWaitingPhone",
        SessionState.Connecting => "StateConnecting",
        SessionState.Connected => "StateConnected",
        SessionState.SuspectDrop => "StateSuspectDrop",
        SessionState.Recovering => "StateRecovering",
        SessionState.Backoff => "StateBackoff",
        SessionState.Problem => "StateProblem",
        _ => "StateIdle",
    }];

    public string SubText
    {
        get
        {
            if (!_demo && _engine.EnginePath is null) return L["SubEngineMissing"];
            if (!_demo && !_elevated && !SessionActive) return L["SubNotElevated"];

            var cause = Capitalize(L.Cause(_machine.Cause));
            // Tahap yang hidup mengalahkan kalimat keadaan: dia yang tahu
            // apa yang sedang ditunggu sekarang ini.
            if (StageText() is { } stage) return stage;
            return _machine.State switch
            {
                SessionState.WaitingPhone => L["SubWaitingPhone"],
                SessionState.Connecting => L["SubConnecting"],
                SessionState.Connected => L.Format("SubConnected",
                    _probe?.Uplink ?? "?", _probe?.Lease?.Ip ?? L["ValueNoLease"]),
                SessionState.SuspectDrop => L.Format("SubSuspectDrop", L.Cause(_machine.Cause)),
                SessionState.Recovering => L.Format("SubRecovering", cause),
                SessionState.Backoff => L.Format("SubBackoff", SecondsUntilRetry()),
                SessionState.Problem when _machine.Cause == DropCause.UplinkLost =>
                    L["SubProblemUplink"],
                SessionState.Problem when !_settings.AutoReconnect =>
                    L.Format("SubProblemAutoOff", cause),
                SessionState.Problem => L.Format("SubProblem", cause),
                _ => _probe?.Phone.Present == true ? L["SubIdlePhone"] : L["SubIdle"],
            };
        }
    }

    public Brush StatusBrush => _machine.State switch
    {
        SessionState.Connected => GreenBrush,
        SessionState.SuspectDrop => AmberBrush,
        SessionState.Connecting or SessionState.Recovering => BlueBrush,
        SessionState.WaitingPhone or SessionState.Backoff => AmberBrush,
        SessionState.Problem => RedBrush,
        _ => GrayBrush,
    };

    // --- Rincian sambungan ----------------------------------------------------

    public string PhoneText => _probe?.Phone.Present == true
        ? _probe.Phone.Name ?? "iPhone"
        : L["ValuePhoneAbsent"];

    public string AdapterText
    {
        get
        {
            var adapter = _probe?.Adapter;
            if (adapter is null || !adapter.Present) return L["ValueAdapterAbsent"];
            var name = adapter.Name ?? "USB";
            return adapter.IsUp ? name : name + " (" + (adapter.Status ?? "?") + ")";
        }
    }

    public string PhoneIpText => _probe?.Lease?.Ip ??
        (_probe?.Adapter.IsUp == true ? L["ValueNoLease"] : L["ValueNoAddress"]);

    public string UplinkText => _probe?.Uplink ?? L["ValueNoUplink"];

    public string DurationText => _sessionStarted is { } started
        ? Format.Duration(DateTimeOffset.Now - started)
        : L["ValueNotStarted"];

    // Bendera untuk gaya, bukan untuk logika: nilai yang belum ada tampil
    // redup miring di XAML, jadi "belum muncul" dan "belum mulai" terbaca
    // sebagai keadaan yang disengaja, bukan data yang hilang. Tanda pisah
    // sendirian ("—") tidak dipakai lagi untuk itu, karena dia tidak
    // mengatakan apa yang sedang ditunggu.
    public bool PhonePresent => _probe?.Phone.Present == true;
    public bool AdapterPresent => _probe?.Adapter.Present == true;
    public bool HasPhoneIp => _probe?.Lease?.Ip is not null;
    public bool HasUplink => !string.IsNullOrWhiteSpace(_probe?.Uplink);
    public bool HasSession => _sessionStarted is not null;

    // --- Statistik ------------------------------------------------------------

    public string DownloadRateText => Format.Rate(_stats.DownloadRate);
    public string UploadRateText => Format.Rate(_stats.UploadRate);
    public string DownloadTotalText => Format.Bytes(_stats.DownloadTotal);
    public string UploadTotalText => Format.Bytes(_stats.UploadTotal);
    public string PeakDownloadText => Format.Rate(_stats.PeakDownloadRate);
    public string PeakUploadText => Format.Rate(_stats.PeakUploadRate);
    public string ReconnectText => _machine.ReconnectCount.ToString();

    public List<StatsPoint> GraphPoints
    {
        get => _graphPoints;
        private set
        {
            if (Set(ref _graphPoints, value))
                OnPropertyChanged(nameof(GraphEmptyVisibility));
        }
    }

    public Visibility GraphEmptyVisibility =>
        _graphPoints.Count < 2 ? Visibility.Visible : Visibility.Collapsed;

    // --- Setup dan pengaturan -------------------------------------------------

    public string SetupSummary => _driverRunning
        ? L[_driverUninstalling ? "DriverBusyUninstall" : "DriverBusyInstall"]
        : _probe?.Setup.LooksComplete == true ? L["SetupOk"] : L["SetupIncomplete"];

    // Tombol driver mengikuti probe, bukan ingatan tombol terakhir. Setup.ps1
    // memang idempotent dari kodenya: unduhan dilewati kalau install-filter
    // sudah ada, filter hanya dipasang kalau layanan atau UpperFilters belum
    // ada, driver hanya disalin kalau hilang atau layanannya tidak jalan, dan
    // nilai registry ditulis ke nilai yang sama. Jadi tombol yang sama boleh
    // jadi "Pasang ulang / perbaiki" saat driver sudah ada, yang juga jalan
    // keluar untuk AppleLowerFilter yang kembali lewat Windows Update.
    public string DriverInstallText => _probe?.Setup.LibusbService == true
        ? L["DriverRepair"] : L["DriverInstall"];
    public bool DriverBusy => _driverRunning;
    private bool DriverIdle => !SessionActive && !_operationRunning && !_stopping && !_driverRunning;
    public bool CanInstallDriver => _demo ? !SessionActive
        : DriverIdle && _elevated && _engine.SetupPath is not null;
    public bool CanUninstallDriver => _demo ? !SessionActive && _probe?.Setup.LibusbService == true
        : DriverIdle && _elevated && _engine.UninstallPath is not null &&
          _probe?.Setup.LibusbService == true;

    public bool AutoReconnect
    {
        get => _settings.AutoReconnect;
        set
        {
            if (_settings.AutoReconnect == value) return;
            _settings.AutoReconnect = value;
            _machine.AutoReconnect = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SubText));
        }
    }

    public bool AutoStart
    {
        get => _settings.AutoStart;
        set
        {
            if (_settings.AutoStart == value) return;
            _settings.AutoStart = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool LogExpanded
    {
        get => _settings.LogExpanded;
        set
        {
            if (_settings.LogExpanded == value) return;
            _settings.LogExpanded = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(LogBodyVisibility));
            OnPropertyChanged(nameof(LogToggleText));
        }
    }

    public Visibility LogBodyVisibility =>
        _settings.LogExpanded ? Visibility.Visible : Visibility.Collapsed;

    public string LogToggleText => _settings.LogExpanded ? L["LogHide"] : L["LogShow"];

    public bool AutoScroll
    {
        get => _settings.LogAutoScroll;
        set
        {
            if (_settings.LogAutoScroll == value) return;
            _settings.LogAutoScroll = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool IsIndonesian => L.IsIndonesian;
    public bool IsEnglish => !L.IsIndonesian;
    public bool IsDark => ThemeManager.IsDark;
    public bool IsLight => !ThemeManager.IsDark;

    // --- Jalannya aplikasi ----------------------------------------------------

    /// <summary>Dipanggil App sesudah jendela tampil. Demo tidak punya jam.</summary>
    public void Initialize()
    {
        if (_demo) return;

        AddLog(_engine.EnginePath is null ? "ERR" : "INFO",
            _engine.EnginePath is not null
                ? L.Format("NoteEngineFound", _engine.EnginePath) + "  (" + _engine.Source + ")"
                : EngineBundle.Error is { } bundleError
                    ? L.Format("NoteEngineBundleFail", bundleError)
                    : L["NoteEngineMissing"]);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        if (_settings.AutoStart && CanStart) StartSession();

        // Cek update diam-diam, paling sering sekali sehari, dan tidak
        // pernah menghalangi apa pun: dia jalan di latar dan kegagalan
        // jaringan berarti tidak ada popup, bukan pesan error.
        if (UpdateChecker.ShouldAutoCheck(_settings.AutoUpdateCheck,
                _settings.LastUpdateCheckUtc, DateTime.UtcNow))
            _ = CheckUpdateAsync(manual: false);
    }

    private void Tick()
    {
        var now = DateTimeOffset.Now;
        SampleStats(now);
        OnPropertyChanged(nameof(DurationText));
        // Hitung mundur backoff dan umur tahap hidup di subteks, jadi dia
        // ikut diperbarui tiap detik.
        if (_machine.State is SessionState.Backoff or SessionState.Problem ||
            _stage is not null)
            OnPropertyChanged(nameof(SubText));

        if (!_probeRunning && !_operationRunning && !_stopping && !_driverRunning &&
            _engine.EnginePath is not null && now >= _nextProbe)
        {
            _ = ProbeOnceAsync(full: false);
        }
    }

    private void SampleStats(DateTimeOffset now)
    {
        if (!SessionActive) return;
        var adapter = _probe?.Adapter;
        if (adapter is not null && adapter.Present &&
            NetworkSampler.TryRead(adapter, out var sent, out var received, out var identity))
        {
            _stats.Sample(identity, sent, received, now);
        }
        else
        {
            _stats.SampleMissing(now);
        }
        GraphPoints = _stats.History.ToList();
        RefreshStats();
    }

    private async Task ProbeOnceAsync(bool full)
    {
        _probeRunning = true;
        try
        {
            // Baris DBG dari probe rutin dibuang: probe jalan tiap tiga detik,
            // dan keluaran PowerShell yang berulang akan menenggelamkan log
            // yang sebenarnya penting. Operasi tetap menampilkan semuanya.
            var result = await _engine.ProbeAsync(full,
                e => { if (full || e.Level != "DBG") OnEngineEvent(e); },
                CancellationToken.None);

            var now = DateTimeOffset.Now;
            if (result.Probe is { } probe)
            {
                // libusb0.dll hanya benar-benar dimuat probe penuh. Tanpa
                // baris ini, probe rutin berikutnya akan mengembalikan daftar
                // setup ke "belum diperiksa" tiga detik sesudah diagnostik
                // membuktikannya.
                if (probe.Setup.NativeLoads is null && _probe?.Setup.NativeLoads is { } known)
                    probe.Setup.NativeLoads = known;
                _probe = probe;
                _probeJson = result.ProbeJson;
                RebuildSetupItems();

                if (SessionActive && !_operationRunning && !_stopping)
                    ApplyDecision(_machine.Step(probe, now));
            }
            else if (now - _lastProbeComplaint > TimeSpan.FromSeconds(30))
            {
                _lastProbeComplaint = now;
                AddLog("WARN", L.Format("NoteProbeFailed",
                    result.TimedOut ? "timeout" : "exit " + result.ExitCode));
            }
        }
        catch (Exception ex)
        {
            AddLog("ERR", "probe: " + ex.Message);
        }
        finally
        {
            _probeRunning = false;
            _nextProbe = DateTimeOffset.Now.AddSeconds(SessionActive ? 3 : 10);
            Refresh();
        }
    }

    private void ApplyDecision(WatchdogDecision decision)
    {
        foreach (var note in decision.Notes)
        {
            var args = note.Args
                .Select(a => a == WatchdogNote.CauseToken ? L.Cause(note.Cause) : a)
                .Cast<object>()
                .ToArray();
            AddLog(note.Level, L.Format(note.Key, args));
        }

        if (_machine.State == SessionState.Connected && _connectStarted is { } since)
        {
            _connectStarted = null;
            AddLog("INFO", L.Format(_connectWasRecovery ? "NoteTimingRecovering" : "NoteTimingConnecting",
                ((DateTimeOffset.Now - since).TotalSeconds).ToString("0.0",
                    System.Globalization.CultureInfo.InvariantCulture)));
        }
        if (decision.Action != WatchdogAction.None && !_demo)
            _operationTask = RunOperationAsync(decision.Action);
        Refresh();
    }

    private async Task RunOperationAsync(WatchdogAction action)
    {
        _operationRunning = true;
        _rebootRequired = false;
        _operationCancel = new CancellationTokenSource();
        _operationStarted = DateTimeOffset.Now;
        // Pemulihan menghitung waktunya sendiri; koneksi pertama dihitung
        // sejak Mulai ditekan, jadi jamnya tidak ditimpa di sini.
        if (_machine.State == SessionState.Recovering)
        {
            _connectStarted = _operationStarted;
            _connectWasRecovery = true;
        }
        SetStage("engine-start");
        Refresh();
        var confirmed = false;
        try
        {
            var result = action == WatchdogAction.RunFullOn
                ? await _engine.OnAsync(OnEngineEvent, _operationCancel.Token)
                : await _engine.IcsAsync(OnEngineEvent, _operationCancel.Token);

            // Kalau user menekan Berhenti di tengah operasi, pembatalannya
            // bukan kegagalan pemulihan dan mesin tidak perlu menghukumnya
            // dengan backoff. StopSessionAsync yang mengambil alih.
            if (!_stopping)
            {
                // Menunggu restart bukan kegagalan biasa: watchdog yang
                // mengulang dengan backoff hanya akan menabrak penolakan
                // Windows yang sama, jadi sesinya berhenti bersih.
                ApplyDecision(!result.Success && _rebootRequired
                    ? _machine.NotifyRebootRequired()
                    : _machine.NotifyOperationResult(result.Success, DateTimeOffset.Now));
                // Engine mengirim probe penutup dari proses yang sama, tempat
                // modulnya sudah termuat. Memakai potret itu menghemat satu
                // powershell.exe utuh, dan user mendengar "terhubung" dari
                // bukti yang sama segarnya.
                if (result.Success && result.Probe is { } probe)
                {
                    if (probe.Setup.NativeLoads is null && _probe?.Setup.NativeLoads is { } known)
                        probe.Setup.NativeLoads = known;
                    _probe = probe;
                    _probeJson = result.ProbeJson;
                    RebuildSetupItems();
                    ApplyDecision(_machine.Step(probe, DateTimeOffset.Now));
                    confirmed = true;
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stopping)
            {
                AddLog("ERR", ex.Message);
                ApplyDecision(_machine.NotifyOperationResult(false, DateTimeOffset.Now));
            }
        }
        finally
        {
            _operationRunning = false;
            _operationCancel?.Dispose();
            _operationCancel = null;
            _operationStarted = null;
            if (!_stopping) SetStage(null);
            Refresh();
        }

        // Engine lama tidak mengirim probe penutup, dan kegagalan juga tidak.
        // Probe-nya jalan sekarang juga, bukan dijadwalkan ke tick berikutnya:
        // jam tick itu satu detik, dan menunggu gilirannya adalah jeda murni.
        if (!confirmed && !_stopping && !_probeRunning && _engine.EnginePath is not null)
            await ProbeOnceAsync(full: false);
        else
            _nextProbe = DateTimeOffset.Now.AddSeconds(SessionActive ? 3 : 10);
    }

    private async Task ToggleSessionAsync()
    {
        if (SessionActive) await StopSessionAsync();
        else if (CanStart) StartSession();
    }

    private void StartSession()
    {
        _stats.Reset();
        GraphPoints = new List<StatsPoint>();
        _sessionStarted = DateTimeOffset.Now;
        _connectStarted = _sessionStarted;
        _connectWasRecovery = false;
        _machine.AutoReconnect = _settings.AutoReconnect;
        ApplyDecision(_machine.Start(DateTimeOffset.Now));

        var now = DateTimeOffset.Now;
        if (CanStartFromCachedProbe(_probe, _probeRunning, now) && _probe is { } cached)
        {
            AddLog("INFO", L.Format("NoteCachedProbe",
                Math.Max(0, (int)(now - cached.Timestamp).TotalSeconds)));
            ApplyDecision(_machine.Step(cached, now));
            return;
        }
        // Probe sekarang, bukan pada tick berikutnya. Tick-nya satu detik,
        // jadi menjadwalkannya ke sana menambahkan sampai sedetik penantian
        // yang tidak menunggu apa pun. Probe yang kebetulan sedang jalan
        // dibiarkan: dia segar, dan hasilnya masuk mesin begitu selesai.
        if (!_probeRunning && _engine.EnginePath is not null) _ = ProbeOnceAsync(full: false);
        else _nextProbe = DateTimeOffset.MinValue;
    }

    private async Task StopSessionAsync()
    {
        if (_stopping) return;
        _stopping = true;
        var stopStarted = DateTimeOffset.Now;
        _operationStarted = stopStarted;
        AddLog("STEP", L["NoteStopping"]);
        Refresh();
        try
        {
            // Probe yang sedang jalan sengaja tidak ditunggu. Dia read-only
            // dan engine tidak memberinya mutex sama sekali, persis supaya
            // GUI boleh mem-poll selama apa pun jalan; versi lama tetap
            // menunggunya selesai, jadi menekan Berhenti sesaat sesudah probe
            // mulai berarti membayar seluruh probe itu lebih dulu. Hasilnya
            // aman: ProbeOnceAsync tidak memasukkan potret ke mesin selama
            // _stopping menyala.
            //
            // Operasi yang mengubah keadaan lain ceritanya. Menjalankan "off"
            // bersamaan dengan "on" yang masih menulis registry adalah cara
            // mendapatkan keadaan yang tidak dikenal siapa pun.
            if (_operationTask is not null && _operationRunning)
            {
                SetStage("cancel-operation");
                _operationCancel?.Cancel();
                try { await _operationTask; } catch { }
                _operationStarted = stopStarted; // jam berhenti tetap dari klik-nya
            }

            if (!_demo && _engine.EnginePath is not null)
            {
                _operationRunning = true;
                SetStage("engine-start");
                try
                {
                    var result = await _engine.OffAsync(OnEngineEvent, CancellationToken.None);
                    // "off" sekarang memverifikasi ICS mati dan index USB aman
                    // sebelum dia mengklaim apa pun, jadi exit yang buruk di
                    // sini berarti ada yang benar-benar tertinggal.
                    if (!result.Success)
                        AddLog("ERR", L.Format("NoteStopFailed",
                            result.TimedOut ? "timeout" : result.ExitCode.ToString()));
                }
                finally
                {
                    _operationRunning = false;
                }
            }
        }
        catch (Exception ex)
        {
            AddLog("ERR", ex.Message);
        }
        finally
        {
            _machine.Stop();
            _sessionStarted = null;
            _connectStarted = null;
            _operationStarted = null;
            _stopping = false;
            SetStage(null);
            _nextProbe = DateTimeOffset.Now.AddSeconds(1);
            AddLog("INFO", L["NoteStopped"]);
            AddLog("INFO", L.Format("NoteTimingStopping",
                ((DateTimeOffset.Now - stopStarted).TotalSeconds).ToString("0.0",
                    System.Globalization.CultureInfo.InvariantCulture)));
            Refresh();
        }
    }

    // --- Setup, diagnostik, log -----------------------------------------------

    /// <summary>
    /// Install dan uninstall driver, dengan Setup.ps1/Uninstall.ps1 sebagai
    /// mesinnya dan keluarannya mengalir ke log yang sama.
    ///
    /// Pengamannya berlapis karena kedua script mengubah driver: tombolnya
    /// mati selama sesi atau operasi lain jalan, GUI wajib sudah administrator
    /// (kalau tidak, script mengelevasi dirinya dan keluarannya hilang), dan
    /// konfirmasinya menyebut akibatnya sebelum apa pun disentuh. Install juga
    /// menuntut iPhone tercolok, karena Setup memasang filter ke perangkat
    /// yang sedang ada; tanpa iPhone dia hanya akan gagal di tengah.
    /// Uninstall tidak menuntut itu, script-nya memang membersihkan semua
    /// instance yang dikenal registry.
    /// </summary>
    private async Task DriverAsync(bool uninstall)
    {
        if (_demo) { AddLog("INFO", L["NoteDemo"]); return; }
        if (_driverRunning || _operationRunning || _stopping || SessionActive)
        {
            AddLog("WARN", L["NoteBusy"]);
            return;
        }
        if (!_elevated)
        {
            MessageBox.Show(L["DriverNeedsAdmin"], L["SetupConfirmTitle"],
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var script = uninstall ? _engine.UninstallPath : _engine.SetupPath;
        if (script is null)
        {
            MessageBox.Show(L[uninstall ? "UninstallMissing" : "SetupMissing"],
                L[uninstall ? "UninstallConfirmTitle" : "SetupConfirmTitle"],
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!uninstall && _probe?.Phone.Present != true)
        {
            MessageBox.Show(L["DriverNeedsPhone"], L["SetupConfirmTitle"],
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(
            L[uninstall ? "UninstallConfirmBody" : "SetupConfirmBody"],
            L[uninstall ? "UninstallConfirmTitle" : "SetupConfirmTitle"],
            MessageBoxButton.OKCancel,
            uninstall ? MessageBoxImage.Warning : MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
        {
            AddLog("INFO", L["NoteDriverCancelled"]);
            return;
        }

        _driverRunning = true;
        _rebootRequired = false;
        _driverUninstalling = uninstall;
        Refresh();
        try
        {
            // Probe yang sedang jalan ditunggu dulu: dia read-only, tapi
            // membaca keadaan driver di tengah pemasangan hanya menghasilkan
            // status setengah jadi di layar.
            for (var i = 0; i < 150 && _probeRunning; i++) await Task.Delay(200);
            AddLog("STEP", L[uninstall ? "NoteDriverUninstallStart" : "NoteDriverInstallStart"]);
            var result = await _engine.RunScriptAsync(script,
                uninstall ? "" : "-Native", OnEngineEvent,
                TimeSpan.FromMinutes(10), CancellationToken.None);
            if (result.Success)
                AddLog("OK", L[uninstall ? "NoteDriverUninstallOk" : "NoteDriverInstallOk"]);
            else if (_rebootRequired)
            {
                // Penjelasannya sudah masuk log dalam bahasa user saat
                // token-nya datang; pesan gagal generik yang menyuruh
                // cabut-colok dan mengulang hanya akan membingungkan.
            }
            else
                AddLog("ERR", L.Format(
                    uninstall ? "NoteDriverUninstallFail" : "NoteDriverInstallFail",
                    result.TimedOut ? "timeout" : result.ExitCode.ToString()));
        }
        catch (Exception ex)
        {
            AddLog("ERR", ex.Message);
        }
        finally
        {
            _driverRunning = false;
            _driverUninstalling = false;
            Refresh();
            // Status segar dari mesin, bukan dari harapan: probe penuh
            // sekalian membuktikan libusb0.dll masih bisa dimuat.
            await ProbeOnceAsync(full: true);
        }
    }

    private async Task DiagnosticsAsync()
    {
        if (_demo || _probeRunning || _operationRunning || _engine.EnginePath is null)
        {
            if (!_demo) AddLog("WARN", L["NoteBusy"]);
            return;
        }
        AddLog("STEP", L["NoteDiagnosticsRunning"]);
        await ProbeOnceAsync(full: true);
        if (_probe is { } probe)
        {
            AddLog("INFO", string.Format(
                "phone={0} adapter={1} ({2}) ics={3}/{4} uplink={5} lease={6} index={7} " +
                "libusb={8}/{9} native={10}/{11} files={12} driver={13}",
                probe.Phone.Present ? probe.Phone.Name ?? "yes" : "no",
                probe.Adapter.Name ?? "-", probe.Adapter.Status ?? "-",
                probe.Ics.PrivateOn, probe.Ics.PrivateName ?? "-",
                probe.Uplink ?? "-", probe.Lease?.Ip ?? "-", probe.ConfigIndex ?? "-",
                probe.Setup.LibusbService, probe.Setup.LibusbRunning,
                probe.Setup.NativeTool,
                probe.Setup.NativeLoads?.ToString() ?? "?", probe.Setup.Files,
                probe.Setup.DriverState));
        }
        AddLog("OK", L["NoteDiagnosticsDone"]);
    }

    private void CopyDiagnostics()
    {
        var builder = new StringBuilder();
        builder.AppendLine(L["DiagTitle"]);
        builder.AppendLine("USB Share " + AppPaths.Version + " | " + Environment.OSVersion +
                           " | .NET " + Environment.Version);
        builder.AppendLine("engine: " + (_engine.EnginePath ?? "-") + "  (" + _engine.Source + ")");
        builder.AppendLine("administrator: " + _elevated + " | state: " + _machine.State +
                           " | cause: " + _machine.Cause +
                           " | reconnects: " + _machine.ReconnectCount +
                           " | failures: " + _machine.ConsecutiveFailures);
        builder.AppendLine("traffic: down " + Format.Bytes(_stats.DownloadTotal) +
                           ", up " + Format.Bytes(_stats.UploadTotal));
        builder.AppendLine();
        builder.AppendLine("## " + L["DiagProbe"]);
        builder.AppendLine(_probeJson?.Replace(EngineProtocol.JsonPrefix, "").Trim() ??
                           (_probe is null
                               ? L["DiagNoProbe"]
                               : JsonSerializer.Serialize(_probe,
                                   new JsonSerializerOptions { WriteIndented = true })));
        builder.AppendLine();
        builder.AppendLine("## " + L["DiagLog"]);
        foreach (var entry in LogEntries.TakeLast(100)) builder.AppendLine(entry.Line);

        if (TryCopy(Redactor.Redact(builder.ToString()))) AddLog("OK", L["NoteDiagnosticsCopied"]);
    }

    private void CopyLog()
    {
        var text = string.Join(Environment.NewLine, LogEntries.Select(e => e.Line));
        if (TryCopy(Redactor.Redact(text))) AddLog("OK", L["NoteLogCopied"]);
    }

    private void ExportLog()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Log (*.log)|*.log|Text (*.txt)|*.txt",
            FileName = "usbshare-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".log",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName,
                Redactor.Redact(string.Join(Environment.NewLine, LogEntries.Select(e => e.Line))));
            AddLog("OK", L.Format("NoteLogExported", dialog.FileName));
        }
        catch (Exception ex)
        {
            AddLog("ERR", ex.Message);
        }
    }

    private static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch
        {
            return false; // clipboard dikunci aplikasi lain, bukan alasan crash
        }
    }


    // --- Update ---------------------------------------------------------------

    private UpdateInfo? _pendingUpdate;
    private bool _updateChecking;
    private bool _updatePopupVisible;
    private string _updateStatus = "";

    public bool AutoUpdateCheck
    {
        get => _settings.AutoUpdateCheck;
        set
        {
            if (_settings.AutoUpdateCheck == value) return;
            _settings.AutoUpdateCheck = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool UpdatePopupVisible
    {
        get => _updatePopupVisible;
        set { if (_updatePopupVisible != value) { _updatePopupVisible = value; OnPropertyChanged(); OnPropertyChanged(nameof(UpdatePopupVisibility)); } }
    }

    public Visibility UpdatePopupVisibility =>
        _updatePopupVisible ? Visibility.Visible : Visibility.Collapsed;

    public string UpdateTitle => _pendingUpdate is null ? ""
        : L.Format("UpdateAvailableTitle", _pendingUpdate.Version.ToString(3));
    public string UpdateNotes => _pendingUpdate?.Notes ?? "";
    public string UpdateStatus => _updateStatus;

    /// <summary>Demo popup untuk tangkapan jendela sungguhan; tidak ada
    /// jaringan dan tidak ada yang dibuka.</summary>
    public void ShowDemoUpdate()
    {
        _pendingUpdate = new UpdateInfo(new Version(1, 5, 3),
            L["UpdateDemoNotes"],
            "https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest");
        UpdatePopupVisible = true;
        OnPropertyChanged(nameof(UpdateTitle));
        OnPropertyChanged(nameof(UpdateNotes));
    }

    private async Task CheckUpdateAsync(bool manual)
    {
        if (_updateChecking || _demo) return;
        _updateChecking = true;
        if (manual) SetUpdateStatus(L["UpdateChecking"]);
        try
        {
            var result = await UpdateChecker.CheckAsync();
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            _settings.Save();
            if (result.Outcome == UpdateCheckOutcome.UpdateAvailable && result.Update is not null)
            {
                _pendingUpdate = result.Update;
                OnPropertyChanged(nameof(UpdateTitle));
                OnPropertyChanged(nameof(UpdateNotes));
                UpdatePopupVisible = true;
                SetUpdateStatus(L.Format("UpdateAvailableTitle", result.Update.Version.ToString(3)));
            }
            else if (manual)
            {
                // Tiga keadaan dibedakan apa adanya: GitHub menjawab dan
                // tidak ada yang baru, atau GitHub tidak terjangkau.
                // Cek otomatis tetap diam selain popup update.
                SetUpdateStatus(L[result.Outcome == UpdateCheckOutcome.UpToDate
                    ? "UpdateUpToDate" : "UpdateUnreachable"]);
            }
        }
        catch
        {
            if (manual) SetUpdateStatus(L["UpdateUnreachable"]);
        }
        finally { _updateChecking = false; }
    }

    private void SetUpdateStatus(string text)
    {
        _updateStatus = text;
        OnPropertyChanged(nameof(UpdateStatus));
    }

    private void OpenUpdate()
    {
        // Tautan divalidasi ulang tepat sebelum dibuka, bukan cuma saat
        // jawaban GitHub dibaca.
        if (_pendingUpdate is null || !UpdateChecker.IsSafeReleaseUrl(_pendingUpdate.Url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_pendingUpdate.Url) { UseShellExecute = true });
            UpdatePopupVisible = false;
        }
        catch
        {
            SetUpdateStatus(L["UpdateOpenFailed"]);
        }
    }

    // --- Bahasa, tema, log -----------------------------------------------------

    private void SetLanguage(string language)
    {
        L.SetLanguage(language);
        _settings.Language = L.Language;
        _settings.Save();
        _setupSignature = ""; // daftar setup membawa label, jadi dibangun ulang
        RebuildSetupItems();
        OnPropertyChanged(string.Empty); // semua teks turunan ikut berganti
    }

    private void SetTheme(bool dark)
    {
        ThemeManager.Apply(dark ? GlassTheme.Gelap : GlassTheme.Terang);
        _settings.Theme = ThemeManager.Name(ThemeManager.Current);
        _settings.Save();
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsLight));
    }

    private void OnEngineEvent(EngineEvent engineEvent)
    {
        // Token stabil dari engine/Setup, ditangkap sinkron di sini karena
        // hasil operasinya bisa tiba sebelum dispatcher sempat menggambar.
        if (engineEvent.Message.Contains("USBSHARE_REBOOT_REQUIRED", StringComparison.Ordinal))
            _rebootRequired = true;
        // Handler keluaran proses jalan di thread pool; koleksi yang
        // ter-binding hanya boleh disentuh dari UI thread.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (engineEvent.IsStage)
            {
                // Hanya "start" yang menggerakkan layar. Tahap berikutnya
                // mulai sesaat sesudah yang ini selesai, dan mengosongkan
                // subteks di antaranya hanya membuat teksnya berkedip.
                if (engineEvent.StageEvent == "start") SetStage(engineEvent.Stage);
                return;
            }
            AddLog(engineEvent.Level,
                engineEvent.Message.Contains("USBSHARE_REBOOT_REQUIRED", StringComparison.Ordinal)
                    ? L["NoteRebootRequired"]
                    : engineEvent.Message,
                engineEvent.Time);
        });
    }

    private void AddLog(string level, string message, DateTimeOffset? time = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        var entry = new LogEntry(time ?? DateTimeOffset.Now, level, message.Trim());
        LogEntries.Add(entry);
        while (LogEntries.Count > 1000) LogEntries.RemoveAt(0);
        _logFile.Write(entry);
    }

    private void RebuildSetupItems()
    {
        var setup = _probe?.Setup;
        var signature = setup is null
            ? "none" + L.Language
            : string.Join("|", setup.LibusbService, setup.LibusbRunning, setup.NativeTool,
                setup.NativeLoads?.ToString() ?? "?", setup.Files, L.Language);
        if (signature == _setupSignature) return;
        _setupSignature = signature;

        SetupItems.Clear();
        if (setup is null) return;
        SetupItems.Add(Item(L["SetupLibusbService"], setup.LibusbService));
        SetupItems.Add(Item(L["SetupLibusbRunning"], setup.LibusbRunning));
        SetupItems.Add(Item(L["SetupNative"], setup.NativeTool));
        SetupItems.Add(Item(L["SetupNativeLoads"], setup.NativeLoads));
        SetupItems.Add(Item(L["SetupFiles"], setup.Files));
        OnPropertyChanged(nameof(SetupSummary));

        SetupItem Item(string label, bool? ok) => new()
        {
            Label = label,
            Glyph = ok == true ? "✓" : ok == false ? "✕" : "?",
            State = ok == true ? "ok" : ok == false ? "bad" : "unknown",
            Note = ok is null ? L["SetupUnchecked"] : "",
        };
    }

    /// <summary>Kalimat tahap plus umur operasinya, atau null kalau tidak
    /// ada operasi yang jalan. Umurnya yang membuktikan aplikasi ini masih
    /// hidup saat Windows lama menjawab.</summary>
    private string? StageText()
    {
        if (L.Stage(_stage) is not { } text) return null;
        if (_operationStarted is not { } started) return text;
        var seconds = Math.Max(0, (int)(DateTimeOffset.Now - started).TotalSeconds);
        return seconds < 2 ? text : text + "  ·  " + L.Format("StageElapsed", seconds);
    }

    private void SetStage(string? stage)
    {
        _stage = stage;
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(StateText));
    }

    /// <summary>
    /// Apakah probe terakhir cukup segar untuk langsung memulai engine.
    ///
    /// Probe adalah powershell.exe baru, terukur sekitar 1,7 detik di PC ini
    /// dan hampir semuanya muatan modul panggilan pertama. Saat diam GUI
    /// sudah mem-probe tiap sepuluh detik, jadi menekan Mulai biasanya
    /// berarti iPhone barusan terlihat; mem-probe sekali lagi hanya untuk
    /// mendengar jawaban yang sama adalah waktu yang dibuang kode, bukan
    /// waktu Windows. Engine tetap mencari iPhone sendiri sebelum menyentuh
    /// apa pun, jadi potret yang kebetulan basi berakhir sebagai kegagalan
    /// cepat yang jujur, bukan tindakan atas perangkat yang salah.
    ///
    /// Jalur yang terlihat sehat sengaja tidak ikut: mengadopsi sesi yang
    /// sehat harus dibuktikan potret segar, karena kalau dia sebenarnya
    /// sudah putus, watchdog butuh tiga sampel buruk untuk menyadarinya.
    /// </summary>
    internal static bool CanStartFromCachedProbe(Probe? probe, bool probeRunning,
        DateTimeOffset now) =>
        probe is not null && !probeRunning && probe.Phone.Present && !probe.CoreHealthy &&
        now - probe.Timestamp is { } age && age >= TimeSpan.Zero && age <= TimeSpan.FromSeconds(15);

    private int SecondsUntilRetry() => _machine.RetryAt is { } retryAt
        ? Math.Max(0, (int)Math.Ceiling((retryAt - DateTimeOffset.Now).TotalSeconds))
        : 0;

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void RefreshStats()
    {
        OnPropertyChanged(nameof(DownloadRateText));
        OnPropertyChanged(nameof(UploadRateText));
        OnPropertyChanged(nameof(DownloadTotalText));
        OnPropertyChanged(nameof(UploadTotalText));
        OnPropertyChanged(nameof(PeakDownloadText));
        OnPropertyChanged(nameof(PeakUploadText));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(SessionActive));
        OnPropertyChanged(nameof(StartVisibility));
        OnPropertyChanged(nameof(StopVisibility));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(PhoneText));
        OnPropertyChanged(nameof(AdapterText));
        OnPropertyChanged(nameof(PhoneIpText));
        OnPropertyChanged(nameof(UplinkText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(PhonePresent));
        OnPropertyChanged(nameof(AdapterPresent));
        OnPropertyChanged(nameof(HasPhoneIp));
        OnPropertyChanged(nameof(HasUplink));
        OnPropertyChanged(nameof(HasSession));
        OnPropertyChanged(nameof(GraphEmptyVisibility));
        OnPropertyChanged(nameof(ReconnectText));
        OnPropertyChanged(nameof(SetupSummary));
        OnPropertyChanged(nameof(DriverInstallText));
        OnPropertyChanged(nameof(DriverBusy));
        OnPropertyChanged(nameof(CanInstallDriver));
        OnPropertyChanged(nameof(CanUninstallDriver));
        RefreshStats();
        RelayCommand.RaiseCanExecuteChanged();
    }

    // --- Demo ------------------------------------------------------------------

    /// <summary>
    /// Data contoh yang realistis, tanpa engine dan tanpa administrator.
    /// Keadaannya tidak dipalsukan dengan menulis properti: mesin watchdog
    /// sungguhan dijalankan melewati satu koneksi, satu gangguan sesaat, dan
    /// satu reset iOS yang dipulihkan. Karena itu hitungan sambung ulang dan
    /// baris log-nya adalah hasil logika yang sama dengan yang akan jalan di
    /// perangkat sungguhan, dan screenshot-nya ikut menguji logika itu.
    /// </summary>
    public void LoadDemo(string? state = null)
    {
        // Dua keadaan, dan yang kedua adalah alasan 1.0.1 ada. Demo lama
        // cuma punya sesi terhubung dengan nama pendek yang ramah ("Apple
        // iPhone", "Ethernet 3"), jadi tata letak yang menimpa label lolos
        // semua screenshot dan baru ketahuan di layar user, tempat nama
        // perangkatnya "Apple Mobile Device USB Composite Device" dan
        // separuh barisnya masih kosong. Keadaan "awal" di bawah adalah
        // keadaan screenshot itu persis, dan self-test mengukurnya.
        if (string.Equals(state, "awal", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "initial", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "idle", StringComparison.OrdinalIgnoreCase))
        {
            LoadDemoInitial();
            return;
        }

        if (string.Equals(state, "menghubungkan", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "connecting", StringComparison.OrdinalIgnoreCase))
        {
            LoadDemoConnecting();
            return;
        }

        var now = DateTimeOffset.Now;
        var start = now.AddMinutes(-37);
        _sessionStarted = start;
        _probe = DemoProbe();
        RebuildSetupItems();

        var healthy = DemoProbe();
        var vanished = DemoProbe();
        vanished.Adapter = new AdapterInfo { Present = false };
        vanished.Lease = null;

        void Feed(WatchdogDecision decision, DateTimeOffset at)
        {
            foreach (var note in decision.Notes)
            {
                var args = note.Args
                    .Select(a => a == WatchdogNote.CauseToken ? L.Cause(note.Cause) : a)
                    .Cast<object>().ToArray();
                AddLog(note.Level, L.Format(note.Key, args), at);
            }
        }

        AddLog("INFO", L["NoteDemo"], start);
        Feed(_machine.Start(start), start);
        Feed(_machine.Step(new Probe { Uplink = "Ethernet" }, start.AddSeconds(2)), start.AddSeconds(2));
        Feed(_machine.Step(vanished, start.AddSeconds(6)), start.AddSeconds(6));
        AddLog("STEP", "GET_MODE 3:3:3:0 — phone is in its initial mode", start.AddSeconds(9));
        AddLog("INFO", "configuration index 4 written, SET_MODE 3 accepted", start.AddSeconds(13));
        AddLog("INFO", "CDC-NCM adapter \"Apple Mobile Device Ethernet 3\" is up (UsbNcm), ifIndex 18", start.AddSeconds(19));
        AddLog("OK", "ICS: Ethernet -> Apple Mobile Device Ethernet 3, DHCP 192.168.137.0/24", start.AddSeconds(22));
        Feed(_machine.NotifyOperationResult(true, start.AddSeconds(23)), start.AddSeconds(23));
        Feed(_machine.Step(healthy, start.AddSeconds(26)), start.AddSeconds(26));

        // Gangguan sesaat: satu probe buruk, lalu sehat. Dulu ini mematikan sesi.
        var blip = start.AddMinutes(9);
        Feed(_machine.Step(vanished, blip), blip);
        Feed(_machine.Step(healthy, blip.AddSeconds(3)), blip.AddSeconds(3));

        // Reset iOS sungguhan, sekitar empat puluh detik sesudah sesuatu.
        var drop = start.AddMinutes(24);
        for (var i = 0; i <= 3; i++)
            Feed(_machine.Step(vanished, drop.AddSeconds(i * 3)), drop.AddSeconds(i * 3));
        AddLog("STEP", "GET_MODE 3:3:3:0 — iOS reset the connection", drop.AddSeconds(13));
        AddLog("INFO", "configuration index 4 written, SET_MODE 3 accepted", drop.AddSeconds(17));
        AddLog("OK", "ICS: Ethernet -> Apple Mobile Device Ethernet 3", drop.AddSeconds(24));
        Feed(_machine.NotifyOperationResult(true, drop.AddSeconds(25)), drop.AddSeconds(25));
        Feed(_machine.Step(healthy, drop.AddSeconds(28)), drop.AddSeconds(28));

        // Lalu lintas: 120 sampel yang menutupi sesi ini, dengan unduhan
        // yang bergelombang dan unggahan yang jauh lebih kecil, seperti
        // telepon yang sedang memutar video dan sesekali mengirim foto.
        var random = new Random(7);
        long sent = 0, received = 0;
        _stats.Sample("demo", 0, 0, start);
        for (var i = 1; i <= StatsTracker.HistoryLength; i++)
        {
            var wave = 0.55 + 0.45 * Math.Sin(i / 9.0) + 0.25 * Math.Sin(i / 3.7);
            var down = Math.Max(60_000, 3_400_000 * wave + random.Next(-500_000, 900_000));
            if (i is > 72 and < 80) down *= 2.6;      // satu unduhan besar
            if (i is > 40 and < 47) down *= 0.08;     // layar mati sebentar
            var up = Math.Max(12_000, down * 0.07 + random.Next(0, 140_000));
            if (i is > 96 and < 104) up += 1_500_000; // foto dikirim
            const double step = 18.5;
            sent += (long)(down * step);
            received += (long)(up * step);
            _stats.Sample("demo", sent, received, start.AddSeconds(i * step));
        }
        GraphPoints = _stats.History.ToList();
        Refresh();
    }

    /// <summary>Nama-namanya sengaja yang sungguhan dan panjang, bukan yang
    /// enak dilihat. Data contoh yang pendek adalah sebab bug tata letak
    /// 1.0.0 tidak pernah terlihat di screenshot.</summary>
    public const string DemoPhoneName = "Apple Mobile Device USB Composite Device";
    public const string DemoAdapterName = "Apple Mobile Device Ethernet 3";

    /// <summary>
    /// Keadaan saat aplikasi baru dibuka di PC user: iPhone tercolok dengan
    /// nama perangkat penuhnya, adapter USB belum ada, belum ada alamat,
    /// sumber internet Ethernet, sesi belum dimulai, setup hijau kecuali
    /// libusb0.dll yang belum dimuat, grafik masih kosong.
    /// </summary>
    private void LoadDemoInitial()
    {
        var now = DateTimeOffset.Now;
        _sessionStarted = null;
        _probe = new Probe
        {
            Timestamp = now,
            Phone = new PhoneInfo
            {
                Present = true, Name = DemoPhoneName, Status = "OK",
                Id = @"USB\VID_05AC&PID_12A8\00008110",
            },
            Adapter = new AdapterInfo { Present = false },
            Ics = new IcsInfo { PrivateOn = false },
            Uplink = "Ethernet",
            Lease = null,
            ConfigIndex = "3",
            Setup = new SetupInfo
            {
                LibusbService = true, LibusbRunning = true, NativeTool = true,
                NativeLoads = null, Files = true,
            },
        };
        RebuildSetupItems();
        GraphPoints = new List<StatsPoint>();

        AddLog("INFO", L["NoteDemo"], now.AddSeconds(-24));
        AddLog("INFO", L.Format("NoteEngineFound",
            _engine.EnginePath ??
            @"C:\USBShare\USB-Share.ps1"),
            now.AddSeconds(-23));
        AddLog("INFO", L.Format("NotePhoneAppeared", DemoPhoneName), now.AddSeconds(-19));
        Refresh();
    }

    /// <summary>
    /// Di tengah urutan koneksi, saat Windows yang ditunggu. Keadaan ini ada
    /// supaya teks tahap bisa dilihat dan diukur di screenshot: kalimatnya
    /// panjang, dan subteks yang membungkus buruk akan terlihat di sini,
    /// bukan pertama kali di layar user saat dia sedang menunggu.
    /// </summary>
    private void LoadDemoConnecting()
    {
        var now = DateTimeOffset.Now;
        _sessionStarted = now.AddSeconds(-9);
        _probe = DemoProbe();
        _probe.Adapter = new AdapterInfo { Present = false };
        _probe.Lease = null;
        _probe.Ics = new IcsInfo();
        RebuildSetupItems();

        void Feed(WatchdogDecision decision, DateTimeOffset at)
        {
            foreach (var note in decision.Notes)
            {
                var args = note.Args
                    .Select(x => x == WatchdogNote.CauseToken ? L.Cause(note.Cause) : x)
                    .Cast<object>().ToArray();
                AddLog(note.Level, L.Format(note.Key, args), at);
            }
        }
        Feed(_machine.Start(now.AddSeconds(-9)), now.AddSeconds(-9));
        Feed(_machine.Step(_probe, now.AddSeconds(-9)), now.AddSeconds(-9));
        AddLog("STEP", "1/3 reset phone to initial USB mode", now.AddSeconds(-8));
        AddLog("INFO", "timing: prepare 0.61s", now.AddSeconds(-8));
        AddLog("INFO", "GET_MODE 3:3:3:0", now.AddSeconds(-5));
        AddLog("INFO", "timing: reset-usb 2.84s", now.AddSeconds(-5));
        AddLog("OK", "switch accepted, phone is re-enumerating", now.AddSeconds(-4));
        _operationStarted = now.AddSeconds(-9);
        SetStage("wait-adapter");
        Refresh();
    }

    private static Probe DemoProbe() => new()
    {
        Timestamp = DateTimeOffset.Now,
        Phone = new PhoneInfo
        {
            Present = true, Name = DemoPhoneName, Status = "OK",
            Id = @"USB\VID_05AC&PID_12A8\00008110",
        },
        Adapter = new AdapterInfo
        {
            Present = true, Name = DemoAdapterName, Status = "Up",
            Guid = "{8F2C1A44-6B3D-4E21-9A77-1C5D0E9B2F10}",
            Mac = "02-1A-2B-3C-4D-5E", IfIndex = 18,
        },
        Ics = new IcsInfo
        {
            PrivateOn = true, PrivateName = DemoAdapterName, PublicName = "Ethernet",
        },
        Uplink = "Ethernet",
        Lease = new LeaseInfo { Ip = "192.168.137.180", Mac = "02-1A-2B-3C-4D-5E", State = "active" },
        ConfigIndex = "4",
        Setup = new SetupInfo
        {
            LibusbService = true, LibusbRunning = true, NativeTool = true,
            NativeLoads = true, Files = true,
        },
    };
}
