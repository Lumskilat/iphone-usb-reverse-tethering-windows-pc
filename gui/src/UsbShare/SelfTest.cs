using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;
using UsbShare.Core;
using UsbShare.ViewModels;

namespace UsbShare;

/// <summary>
/// Mode --selftest: membuktikan logikanya tanpa iPhone, tanpa administrator,
/// dan tanpa membuka jendela.
///
/// Bagian terpentingnya adalah simulasi watchdog dengan waktu buatan. Bug
/// yang sedang diperbaiki aplikasi ini (satu sampel gagal menyatakan putus,
/// ICS dimatikan, lalu menunggu kabel dicabut) tidak bisa dibuktikan sudah
/// hilang dengan membaca kode; dia harus dimainkan. Skenario di bawah
/// memainkan gangguan sesaat, reset iOS, cabutan sungguhan, adapter yang
/// berganti GUID, ICS yang lepas, Wi-Fi yang hilang, lease yang tak kunjung
/// datang, dan kegagalan berulang sampai backoff-nya mentok.
///
/// Yang tidak dibuktikan di sini, dan tidak boleh diklaim: engine sungguhan,
/// driver, ICS, blur akrilik, dan apakah jendelanya enak dipakai.
/// </summary>
public static class SelfTest
{
    private delegate void CheckFn(string name, bool ok, string detail = "");

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    public static int Run(string[] args)
    {
        AttachConsole(-1);

        var lines = new List<string>();
        void Log(string line)
        {
            lines.Add(line);
            try { Console.WriteLine(line); } catch { }
        }

        var logPath = App.Value(args, "--log=") ??
                      Path.Combine(Path.GetTempPath(), "usbshare-selftest.log");
        var failures = 0;
        void Check(string name, bool ok, string detail = "")
        {
            Log($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
            if (!ok) failures++;
        }

        try
        {
            Log($"Self-test USB Share {AppPaths.Version} - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Log($"Runtime: {Environment.Version} | OS: {Environment.OSVersion} | " +
                $"administrator: {App.IsElevated()} | engine: {EngineClient.Resolve().Path ?? "tidak ketemu"} ({EngineClient.Resolve().Source}) | bundel: {EngineBundle.ResourceNames().Length} file");
            Log($"Kaca: build {GlassBackdrop.WindowsBuild} | " +
                $"transparansi {(GlassBackdrop.TransparencyEnabled ? "menyala" : "MATI")} | " +
                $"tingkat {GlassBackdrop.DecideTier(GlassBackdrop.WindowsBuild, GlassBackdrop.TransparencyEnabled, System.Windows.SystemParameters.HighContrast)}");

            Watchdog(Check);
            Speed(Check);
            Parser(Check);
            Statistics(Check);
            Languages(Check);
            EngineLookup(Check);
            Bundle(Check);
            Credit(Check);
            NativeMode(Check);
            Themes(Check);
            Xaml(Check);
            VisualLayout(Check);
            MotionChecks(Check);
            GuideChecks(Check);
            RedactionChecks(Check);
            UpdateChecks(Check);

            if (args.Any(a => a.Equals("--gagal-sengaja", StringComparison.OrdinalIgnoreCase)))
                Check("kegagalan yang disengaja", false);

            Log(failures == 0 ? "SELFTEST LULUS" : $"SELFTEST GAGAL ({failures} cek gagal)");
            return failures == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log($"FAIL  exception: {ex.GetType().Name}: {ex.Message}");
            Log(ex.ToString());
            Log("SELFTEST GAGAL");
            return 1;
        }
        finally
        {
            try { File.WriteAllLines(logPath, lines); } catch { }
        }
    }

    // --- Potret buatan ---------------------------------------------------------

    private static readonly DateTimeOffset T0 =
        new(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(7));

    private static Probe Healthy() => new()
    {
        Phone = new PhoneInfo { Present = true, Name = "Apple iPhone", Status = "OK" },
        Adapter = new AdapterInfo
        {
            Present = true, Name = "Ethernet 3", Status = "Up",
            Guid = "{11111111-2222-3333-4444-555555555555}", IfIndex = 18,
        },
        Ics = new IcsInfo { PrivateOn = true, PrivateName = "Ethernet 3", PublicName = "Wi-Fi" },
        Uplink = "Wi-Fi",
        Lease = new LeaseInfo { Ip = "192.168.137.180", Mac = "02-1A-2B-3C-4D-5E", State = "active" },
        ConfigIndex = "4",
        Setup = new SetupInfo { LibusbService = true, LibusbRunning = true, NativeTool = true, NativeLoads = true, Files = true },
    };

    private static Probe Vanished()
    {
        var probe = Healthy();
        probe.Adapter = new AdapterInfo { Present = false };
        probe.Lease = null;
        return probe;
    }

    private static Probe Unplugged()
    {
        var probe = Vanished();
        probe.Phone = new PhoneInfo { Present = false };
        return probe;
    }

    /// <summary>Mesin yang sudah terhubung sehat pada T0+30 detik.</summary>
    private static WatchdogMachine ConnectedMachine(bool autoReconnect = true)
    {
        var machine = new WatchdogMachine { AutoReconnect = autoReconnect };
        machine.Start(T0);
        machine.Step(Vanished(), T0.AddSeconds(3));            // iPhone ada, belum ada adapter
        machine.NotifyOperationResult(true, T0.AddSeconds(25));
        machine.Step(Healthy(), T0.AddSeconds(28));
        return machine;
    }

    /// <summary>
    /// Memainkan probe buruk yang sama tiap tiga detik dan mengembalikan
    /// keputusan terakhir. Inilah irama probe sungguhan saat sesi aktif.
    /// </summary>
    private static WatchdogDecision Play(WatchdogMachine machine, Probe probe,
        DateTimeOffset from, int samples)
    {
        var decision = new WatchdogDecision();
        for (var i = 0; i < samples; i++)
            decision = machine.Step(probe, from.AddSeconds(i * 3));
        return decision;
    }

    // --- Watchdog --------------------------------------------------------------

    private static void Watchdog(CheckFn check)
    {
        var start = T0.AddMinutes(5);

        // Koneksi awal
        var machine = new WatchdogMachine();
        machine.Start(T0);
        var waiting = machine.Step(Unplugged(), T0.AddSeconds(3));
        check("tanpa iPhone sesi hanya menunggu",
            machine.State == SessionState.WaitingPhone && waiting.Action == WatchdogAction.None);
        var connecting = machine.Step(Vanished(), T0.AddSeconds(6));
        check("iPhone muncul menjalankan urutan penuh",
            connecting.Action == WatchdogAction.RunFullOn && machine.State == SessionState.Connecting);
        machine.NotifyOperationResult(true, T0.AddSeconds(28));
        check("engine berhasil belum berarti terhubung", machine.State == SessionState.Connecting);
        machine.Step(Healthy(), T0.AddSeconds(31));
        check("probe yang membuktikan koneksi", machine.State == SessionState.Connected);

        // Bug aslinya: satu sampel buruk tidak boleh menyatakan putus.
        var blip = ConnectedMachine();
        var first = blip.Step(Vanished(), start);
        check("satu sampel buruk tidak menyatakan putus dan tidak menyentuh apa pun",
            blip.State == SessionState.SuspectDrop && first.Action == WatchdogAction.None,
            $"keadaan {blip.State}");
        var second = blip.Step(Vanished(), start.AddSeconds(3));
        check("dua sampel buruk pun belum", second.Action == WatchdogAction.None &&
            blip.State == SessionState.SuspectDrop);
        var healed = blip.Step(Healthy(), start.AddSeconds(6));
        check("sampel sehat membatalkan kecurigaan dan mencatat gangguan sesaat",
            blip.State == SessionState.Connected && healed.Action == WatchdogAction.None &&
            healed.Notes.Any(n => n.Key == "NoteBlip"));

        // Tiga sampel tapi terlalu cepat juga belum cukup: probe yang
        // berdesakan tidak boleh memendekkan masa tenggang.
        var rushed = ConnectedMachine();
        Play(rushed, Vanished(), start, 3); // 0, 3, 6 detik
        check("tiga sampel dalam enam detik belum putus, tenggangnya delapan",
            rushed.State == SessionState.SuspectDrop);

        // Reset iOS: adapter hilang, iPhone tetap ada.
        var reset = ConnectedMachine();
        var drop = Play(reset, Vanished(), start, 4); // 0..9 detik
        check("reset iOS terkonfirmasi sesudah tenggang, obatnya urutan penuh",
            drop.Action == WatchdogAction.RunFullOn && reset.State == SessionState.Recovering &&
            reset.Cause == DropCause.AdapterVanished,
            $"sebab {reset.Cause}");
        check("putus terkonfirmasi mencatat sebabnya",
            drop.Notes.Any(n => n.Key == "NoteDropConfirmed" && n.Cause == DropCause.AdapterVanished));
        reset.NotifyOperationResult(true, start.AddSeconds(35));
        reset.Step(Healthy(), start.AddSeconds(38));
        check("pulih tanpa cabutan dan terhitung satu sambung ulang",
            reset.State == SessionState.Connected && reset.ReconnectCount == 1);

        // Cabut sungguhan.
        var unplugged = ConnectedMachine();
        var gone = Play(unplugged, Unplugged(), start, 4);
        check("cabutan sungguhan menunggu iPhone, tanpa menjalankan engine",
            unplugged.State == SessionState.WaitingPhone && gone.Action == WatchdogAction.None);
        var back = unplugged.Step(Vanished(), start.AddMinutes(3));
        check("dicolok lagi langsung menghubungkan lagi",
            back.Action == WatchdogAction.RunFullOn);

        // Adapter berganti GUID dan nama, ICS masih menempel ke yang lama.
        var renamed = ConnectedMachine();
        var other = Healthy();
        other.Adapter.Name = "Ethernet 4";
        other.Adapter.Guid = "{99999999-8888-7777-6666-555555555555}";
        var remedy = Play(renamed, other, start, 4);
        check("adapter berganti GUID cukup dipasangi ICS, bukan mode switch ulang",
            remedy.Action == WatchdogAction.RunIcsOnly &&
            renamed.Cause == DropCause.AdapterIdentityChanged,
            $"sebab {renamed.Cause}, aksi {remedy.Action}");

        // Identitas berganti tapi jalur utuh: diadopsi, bukan diganggu.
        var adopted = ConnectedMachine();
        var moved = Healthy();
        moved.Adapter.Name = "Ethernet 4";
        moved.Adapter.Guid = "{99999999-8888-7777-6666-555555555555}";
        moved.Ics.PrivateName = "Ethernet 4";
        var quiet = adopted.Step(moved, start);
        check("identitas baru dengan jalur utuh diadopsi tanpa gangguan",
            adopted.State == SessionState.Connected && quiet.Action == WatchdogAction.None &&
            quiet.Notes.Any(n => n.Key == "NoteAdapterAdopted"));

        // ICS saja yang lepas.
        var ics = ConnectedMachine();
        var noIcs = Healthy();
        noIcs.Ics = new IcsInfo { PrivateOn = false };
        var icsFix = Play(ics, noIcs, start, 4);
        check("ICS lepas obatnya ICS saja",
            icsFix.Action == WatchdogAction.RunIcsOnly && ics.Cause == DropCause.IcsLost);

        // Adapter ada tapi Down.
        var down = ConnectedMachine();
        var downProbe = Healthy();
        downProbe.Adapter.Status = "Disconnected";
        var downFix = Play(down, downProbe, start, 4);
        check("adapter Down obatnya urutan penuh",
            downFix.Action == WatchdogAction.RunFullOn && down.Cause == DropCause.AdapterDown);

        // PC kehilangan internetnya sendiri.
        var uplink = ConnectedMachine();
        var noUplink = Healthy();
        noUplink.Uplink = null;
        var uplinkDrop = Play(uplink, noUplink, start, 4);
        check("Wi-Fi PC hilang tidak membuat iPhone diutak-atik",
            uplink.State == SessionState.Problem && uplinkDrop.Action == WatchdogAction.None &&
            uplink.Cause == DropCause.UplinkLost);
        check("selama internet PC belum kembali, tetap diam",
            uplink.Step(noUplink, start.AddMinutes(2)).Action == WatchdogAction.None);
        var uplinkBack = Healthy();
        uplinkBack.Ics = new IcsInfo { PrivateOn = false };
        check("internet PC kembali, ICS dipasang ulang sendiri",
            uplink.Step(uplinkBack, start.AddMinutes(3)).Action == WatchdogAction.RunIcsOnly);

        // Lease DHCP tak kunjung datang.
        var lease = ConnectedMachine();
        var noLease = Healthy();
        noLease.Lease = null;
        lease.Step(noLease, start);
        lease.Step(noLease, start.AddSeconds(60));
        check("lease yang belum datang semenit bukan gangguan",
            lease.State == SessionState.Connected);
        var leaseFix = Play(lease, noLease, start.AddSeconds(95), 4);
        check("lease hilang terlalu lama memicu ICS ulang",
            leaseFix.Action == WatchdogAction.RunIcsOnly && lease.Cause == DropCause.LeaseLost,
            $"sebab {lease.Cause}");

        // Backoff naik lalu mentok, dan usahanya tidak pernah berhenti.
        var stubborn = new WatchdogMachine();
        stubborn.Start(T0);
        stubborn.Step(Vanished(), T0.AddSeconds(3));
        var delays = new List<double>();
        var at = T0.AddSeconds(30);
        var lastAction = WatchdogAction.None;
        for (var attempt = 0; attempt < 7; attempt++)
        {
            stubborn.NotifyOperationResult(false, at);
            if (stubborn.RetryAt is { } retryAt) delays.Add((retryAt - at).TotalSeconds);
            var early = stubborn.Step(Vanished(), at.AddSeconds(1));
            if (attempt == 0)
                check("sebelum jeda habis tidak ada percobaan baru",
                    early.Action == WatchdogAction.None && stubborn.State == SessionState.Backoff);
            at = stubborn.RetryAt ?? at.AddMinutes(1);
            lastAction = stubborn.Step(Vanished(), at).Action;
            at = at.AddSeconds(30);
        }
        check("backoff 5, 10, 20, 40, lalu mentok di 60",
            delays.SequenceEqual(new double[] { 5, 10, 20, 40, 60, 60, 60 }),
            string.Join(", ", delays));
        check("gagal berulang jadi Problem tapi tetap mencoba",
            lastAction == WatchdogAction.RunFullOn && stubborn.ConsecutiveFailures >= 5);

        // Engine bilang berhasil, jalurnya tidak pernah terbukti.
        var liar = new WatchdogMachine();
        liar.Start(T0);
        liar.Step(Vanished(), T0.AddSeconds(3));
        liar.NotifyOperationResult(true, T0.AddSeconds(25));
        liar.Step(Vanished(), T0.AddSeconds(40));
        check("adapter masih boleh menyusul sesudah engine selesai",
            liar.State == SessionState.Connecting);
        liar.Step(Vanished(), T0.AddSeconds(70));
        check("bukti yang tak kunjung datang dihitung gagal dan dijadwalkan ulang",
            liar.State == SessionState.Backoff && liar.RetryAt is not null);

        // Sambung ulang otomatis dimatikan user.
        var manual = ConnectedMachine(autoReconnect: false);
        var reported = Play(manual, Vanished(), start, 4);
        check("sambung ulang mati berarti dilaporkan saja",
            manual.State == SessionState.Problem && reported.Action == WatchdogAction.None &&
            reported.Notes.Any(n => n.Key == "NoteAutoReconnectOff"));
        check("dan tidak diam-diam mencoba belakangan",
            Play(manual, Vanished(), start.AddMinutes(10), 4).Action == WatchdogAction.None);

        // Windows menahan perangkat menunggu restart (2026-12-21, iPhone
        // sungguhan): backoff hanya mengulang penolakan yang sama.
        var held = new WatchdogMachine();
        held.Start(T0);
        held.Step(Vanished(), T0.AddSeconds(3));
        var reboot = held.NotifyRebootRequired();
        check("menunggu restart menghentikan sesi, bukan menjadwalkan percobaan lagi",
            held.State == SessionState.Idle && held.RetryAt is null &&
            reboot.Action == WatchdogAction.None &&
            reboot.Notes.Any(n => n.Key == "NoteRebootSessionStopped"));
        check("dan probe berikutnya tidak menghidupkan sesi itu sendiri",
            held.Step(Vanished(), T0.AddMinutes(5)).Action == WatchdogAction.None &&
            held.State == SessionState.Idle);
    }

    // --- Parser engine -----------------------------------------------------------

    // --- Kecepatan: tahap, probe yang dipakai ulang, penantian helper ---------
    // Engine PowerShell punya selftest-nya sendiri untuk deadline dan
    // polling-nya (USB-Share.ps1 selftest). Yang dibuktikan di sini bagian
    // GUI-nya: tahap terbaca dan punya kalimat di dua bahasa, dan probe
    // lama hanya dipakai ulang saat dia memang layak dipakai.

    private static void Speed(CheckFn check)
    {
        check("penanda tahap terbaca, dan baris log biasa bukan tahap",
            EngineProtocol.TryParseEvent(
                "@@EVENT@@ {\"type\":\"stage\",\"stage\":\"dhcp\",\"event\":\"start\",\"elapsedMs\":null,\"time\":\"2026-12-21T10:00:00+07:00\"}",
                out var stage) && stage is { IsStage: true, Stage: "dhcp", StageEvent: "start" } &&
            EngineProtocol.TryParseEvent(
                "@@EVENT@@ {\"type\":\"stage\",\"stage\":\"ics\",\"event\":\"done\",\"elapsedMs\":2410}",
                out var done) && done?.StageElapsedMs == 2410 &&
            EngineProtocol.TryParseEvent(
                "@@EVENT@@ {\"type\":\"log\",\"level\":\"INFO\",\"message\":\"timing: dhcp 2.41s\"}",
                out var log) && log is { IsStage: false });

        // Setiap kunci yang dikirim engine, plus dua yang dibuat GUI sendiri.
        var stages = new[]
        {
            "engine-start", "prepare", "reset-usb", "wait-filter", "repair-filter",
            "mode-switch", "wait-adapter", "ics", "bounce", "dhcp", "confirm",
            "cancel-operation", "stop-ics", "stop-index",
        };
        var id = new Loc();
        var en = new Loc(); en.SetLanguage("en");
        check("semua tahap punya kalimat Indonesia dan Inggris",
            stages.All(k => !string.IsNullOrWhiteSpace(id.Stage(k)) &&
                            !string.IsNullOrWhiteSpace(en.Stage(k)) &&
                            id.Stage(k) != en.Stage(k)),
            string.Join(",", stages.Where(k => id.Stage(k) is null || en.Stage(k) is null)));
        check("tahap tak dikenal tidak membocorkan kunci mentah ke layar",
            id.Stage("tahap-dari-masa-depan") is null && id.Stage(null) is null);

        Probe Potret(double umurDetik, bool phone = true, bool healthy = false) => new()
        {
            Timestamp = T0.AddSeconds(-umurDetik),
            Phone = new PhoneInfo { Present = phone },
            Adapter = healthy
                ? new AdapterInfo { Present = true, Name = "Ethernet 3", Status = "Up" }
                : new AdapterInfo(),
            Ics = healthy ? new IcsInfo { PrivateOn = true, PrivateName = "Ethernet 3" } : new IcsInfo(),
            Uplink = healthy ? "Ethernet" : null,
        };
        check("probe segar yang sudah melihat iPhone boleh langsung dipakai",
            MainViewModel.CanStartFromCachedProbe(Potret(4), false, T0));
        check("probe basi, tanpa iPhone, atau yang sedang digantikan probe baru tidak dipakai",
            !MainViewModel.CanStartFromCachedProbe(Potret(16), false, T0) &&
            !MainViewModel.CanStartFromCachedProbe(Potret(2, phone: false), false, T0) &&
            !MainViewModel.CanStartFromCachedProbe(Potret(2), true, T0) &&
            !MainViewModel.CanStartFromCachedProbe(null, false, T0) &&
            !MainViewModel.CanStartFromCachedProbe(Potret(-5), false, T0));
        check("jalur yang terlihat sehat tetap dibuktikan potret segar, bukan diadopsi dari ingatan",
            !MainViewModel.CanStartFromCachedProbe(Potret(2, healthy: true), false, T0));

        var tunggu = IphoneMode.Parse(new[] { "--iphone-mode", "get", "--wait=15", @"--dll=D:\x\libusb0.dll" });
        var liar = IphoneMode.Parse(new[] { "--iphone-mode", "get", "--wait=9999" });
        var setTunggu = IphoneMode.Parse(new[] { "--iphone-mode", "set", "3", "--wait=15" });
        check("--wait hanya untuk get, dan batasnya dijepit",
            tunggu.Verb == "get" && tunggu.WaitSeconds == 15 && tunggu.DllPath == @"D:\x\libusb0.dll" &&
            liar.WaitSeconds == 120 && setTunggu.WaitSeconds == 0 &&
            IphoneMode.Parse(new[] { "--iphone-mode", "get", "--wait=entah" }).WaitSeconds == 0);
    }

    private static void Parser(CheckFn check)
    {
        check("baris event terbaca",
            EngineProtocol.TryParseEvent(
                "@@EVENT@@ {\"type\":\"log\",\"level\":\"OK\",\"message\":\"ICS on\",\"time\":\"2026-12-20T10:00:00+07:00\"}",
                out var engineEvent) &&
            engineEvent is { Level: "OK", Message: "ICS on" });

        check("baris sampah PowerShell bukan event dan bukan probe",
            !EngineProtocol.TryParseEvent("WARNING: The names of some imported commands", out _) &&
            !EngineProtocol.TryParseProbe("", out _) &&
            !EngineProtocol.TryParseProbe(null, out _));

        check("JSON rusak ditolak tanpa exception",
            !EngineProtocol.TryParseEvent("@@EVENT@@ {\"level\":", out _) &&
            !EngineProtocol.TryParseProbe("@@JSON@@ bukan json", out _));

        check("tingkat log tak dikenal turun jadi INFO",
            EngineProtocol.TryParseEvent(
                "@@EVENT@@ {\"level\":\"FATAL\",\"message\":\"x\"}", out var odd) &&
            odd?.Level == "INFO");

        // Path Windows dan ID PnP penuh backslash; configIndex sebagai angka;
        // nativeLoads null; lease null. Semuanya bentuk yang wajar dari PowerShell.
        const string line =
            "@@JSON@@ {\"timestamp\":\"2026-12-20T10:00:00+07:00\"," +
            "\"phone\":{\"present\":true,\"name\":\"Apple iPhone\"," +
            "\"id\":\"USB\\\\VID_05AC&PID_12A8\\\\00008110\",\"status\":\"OK\",\"problem\":null}," +
            "\"adapter\":{\"present\":true,\"name\":\"Ethernet 3\"," +
            "\"guid\":\"{11111111-2222-3333-4444-555555555555}\",\"status\":\"Up\"," +
            "\"mac\":\"02-1A-2B-3C-4D-5E\",\"pnpId\":\"USB\\\\VID_05AC&CDC_0D&MI_02\",\"ifIndex\":18}," +
            "\"ics\":{\"privateOn\":true,\"privateName\":\"Ethernet 3\",\"publicName\":\"Wi-Fi\"}," +
            "\"uplink\":\"Wi-Fi\",\"lease\":null,\"configIndex\":4," +
            "\"setup\":{\"libusbService\":true,\"libusbRunning\":true,\"nativeTool\":true," +
            "\"nativeLoads\":null,\"python\":false,\"pyusb\":null,\"files\":true}}";

        var ok = EngineProtocol.TryParseProbe(line, out var probe);
        check("probe dengan backslash, null, dan angka terbaca utuh",
            ok && probe is not null &&
            probe.Phone.Id == @"USB\VID_05AC&PID_12A8\00008110" &&
            probe.Adapter.IfIndex == 18 && probe.Adapter.IsUp &&
            probe.Lease is null && probe.ConfigIndex == "4" &&
            probe.Setup.NativeLoads is null && probe.Setup.NativeTool && !probe.Setup.Python &&
            probe.CoreHealthy,
            probe?.Phone.Id ?? "null");

        check("nativeLoads null berarti belum diperiksa, dan Python bukan syarat lagi",
            probe is not null && probe.Setup.LooksComplete);

        check("probe kurang field tidak menjatuhkan apa pun",
            EngineProtocol.TryParseProbe("@@JSON@@ {\"phone\":{\"present\":false}}", out var thin) &&
            thin is not null && !thin.Adapter.Present && thin.Uplink is null);

        check("GUID dibandingkan tanpa peduli kurung kurawal",
            AdapterInfo.Normalize("{ABC-123}") == AdapterInfo.Normalize("abc-123"));
    }

    // --- Helper mode iPhone bawaan ---------------------------------------------
    // Yang bisa dibuktikan tanpa iPhone: penguraian argumen, pemetaan exit
    // code, dan tata letak struct libusb. Transfer sungguhannya butuh
    // perangkat, dan itu dikatakan apa adanya di laporan.

    private static void NativeMode(CheckFn check)
    {
        var get = IphoneMode.Parse(new[] { "--iphone-mode", "get" });
        var set = IphoneMode.Parse(new[] { "--iphone-mode", "set", "3", @"--dll=D:\x\libusb0.dll" });
        var odd = IphoneMode.Parse(new[] { "--iphone-mode", "set" });
        var none = IphoneMode.Parse(new[] { "--iphone-mode" });
        check("argumen helper native sama bentuknya dengan iphone_mode.py",
            get.Verb == "get" && set.Verb == "set" && set.Mode == 3 &&
            set.DllPath == @"D:\x\libusb0.dll" && odd.Verb == "get" && none.Verb == "get");
        check("SET_MODE hanya diterima kalau persis satu byte nol",
            IphoneMode.SetExitCode(1, new byte[] { 0 }) == 0 &&
            IphoneMode.SetExitCode(1, new byte[] { 1 }) == 3 &&
            IphoneMode.SetExitCode(0, new byte[] { 0 }) == 3 &&
            IphoneMode.SetExitCode(-5, new byte[] { 0 }) == 3);
        // lusb0_usb.h membungkus struct ini dengan pshpack1: descriptor 18
        // byte, dan vendor ID duduk 8 byte dari awal descriptor.
        check("tata letak struct libusb mengikuti pshpack1 header aslinya",
            Marshal.SizeOf<IphoneMode.UsbDeviceDescriptor>() == 18 &&
            Marshal.OffsetOf<IphoneMode.UsbDeviceDescriptor>(
                nameof(IphoneMode.UsbDeviceDescriptor.IdVendor)).ToInt32() == 8 &&
            Marshal.SizeOf<IphoneMode.UsbDevice>() ==
                IntPtr.Size * 2 + 512 + IntPtr.Size + 18 + IntPtr.Size * 2 + 2 + IntPtr.Size);
        check("keadaan driver dibedakan terpasang, sebagian, dan belum ada",
            new SetupInfo { LibusbService = true, LibusbRunning = true, Files = true }.DriverState == "installed" &&
            new SetupInfo { LibusbService = true, Files = true }.DriverState == "partial" &&
            new SetupInfo().DriverState == "missing");
    }

    // --- Statistik -----------------------------------------------------------------

    private static void Statistics(CheckFn check)
    {
        var stats = new StatsTracker();
        stats.Sample("a", 1_000_000, 500_000, T0);
        check("sampel pertama hanya garis dasar",
            stats.DownloadRate == 0 && stats.DownloadTotal == 0);

        // PC mengirim 3 MB dan menerima 300 KB dalam satu detik. Dari sudut
        // iPhone itu unduh 3 MB/s dan unggah 300 KB/s, bukan kebalikannya.
        stats.Sample("a", 4_000_000, 800_000, T0.AddSeconds(1));
        check("arahnya benar: kiriman PC adalah unduhan iPhone",
            stats.DownloadRate == 3_000_000 && stats.UploadRate == 300_000 &&
            stats.DownloadTotal == 3_000_000 && stats.UploadTotal == 300_000,
            $"turun {stats.DownloadRate:0}, naik {stats.UploadRate:0}");

        stats.Sample("a", 5_000_000, 900_000, T0.AddSeconds(3));
        check("kecepatan dibagi selang waktunya, puncak diingat",
            stats.DownloadRate == 500_000 && stats.PeakDownloadRate == 3_000_000);

        // Adapter lahir ulang: counter kembali kecil.
        stats.Sample("a", 40_000, 10_000, T0.AddSeconds(4));
        check("counter reset tidak menghasilkan negatif atau lonjakan palsu",
            stats.DownloadRate == 0 && stats.DownloadTotal == 4_000_000);
        stats.Sample("a", 1_040_000, 110_000, T0.AddSeconds(5));
        check("total sesi tetap bertambah dari akumulasi delta",
            stats.DownloadTotal == 5_000_000 && stats.DownloadRate == 1_000_000);

        // GUID berganti dengan counter yang kebetulan lebih besar: tanpa
        // garis dasar baru ini akan terbaca sebagai lonjakan raksasa.
        stats.Sample("b", 900_000_000, 90_000_000, T0.AddSeconds(6));
        check("GUID berganti berarti garis dasar baru",
            stats.DownloadRate == 0 && stats.DownloadTotal == 5_000_000 &&
            stats.PeakDownloadRate == 3_000_000);

        stats.SampleMissing(T0.AddSeconds(7));
        check("adapter hilang membuat kecepatan nol, total tetap",
            stats.DownloadRate == 0 && stats.DownloadTotal == 5_000_000);

        var long_ = new StatsTracker();
        for (var i = 0; i < 300; i++)
            long_.Sample("a", i * 1000L, i * 100L, T0.AddSeconds(i));
        check("riwayat grafik berhenti di 120 titik",
            long_.History.Count == StatsTracker.HistoryLength);

        check("pemformatan byte dan durasi",
            Format.Bytes(512) == "512 B" && Format.Rate(3_145_728) == "3.0 MB/s" &&
            Format.Duration(TimeSpan.FromMinutes(64.5)) == "1:04:30",
            $"{Format.Rate(3_145_728)}, {Format.Duration(TimeSpan.FromMinutes(64.5))}");
    }

    // --- Bahasa, engine, tema ------------------------------------------------------

    private static void Languages(CheckFn check)
    {
        var id = Loc.Indonesian.Keys.ToHashSet();
        var en = Loc.English.Keys.ToHashSet();
        check("kunci bahasa Indonesia dan Inggris sama persis",
            id.SetEquals(en),
            id.SetEquals(en)
                ? $"{id.Count} kunci"
                : $"hanya ID [{string.Join(", ", id.Except(en))}] hanya EN [{string.Join(", ", en.Except(id))}]");
        check("tidak ada teks kosong di kedua bahasa",
            Loc.Indonesian.Values.Concat(Loc.English.Values).All(v => !string.IsNullOrWhiteSpace(v)));

        // Placeholder harus sama, kalau tidak satu bahasa akan menampilkan
        // kurung kurawal mentah atau kehilangan angkanya.
        var mismatched = id.Where(key =>
            Count(Loc.Indonesian[key], "{0}") != Count(Loc.English[key], "{0}") ||
            Count(Loc.Indonesian[key], "{1}") != Count(Loc.English[key], "{1}")).ToList();
        check("placeholder kedua bahasa cocok", mismatched.Count == 0,
            string.Join(", ", mismatched));

        var loc = new Loc();
        var notified = false;
        loc.PropertyChanged += (_, e) => notified |= e.PropertyName == "Item[]";
        var before = loc["Start"];
        loc.SetLanguage("en");
        check("bahasa berganti saat jalan dan memberi tahu binding",
            before == "Mulai" && loc["Start"] == "Start" && notified);
        check("kunci tak dikenal menampilkan kuncinya, bukan kekosongan",
            loc["TidakAdaKunciIni"] == "TidakAdaKunciIni");

        static int Count(string text, string token) =>
            text.Split(token).Length - 1;
    }

    private static void EngineLookup(CheckFn check)
    {
        var root = Path.Combine(Path.GetTempPath(), "usbshare-lookup-" + Guid.NewGuid().ToString("N"));
        var deep = Path.Combine(root, "gui", "src", "UsbShare", "bin", "Debug");
        try
        {
            Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(root, EngineClient.EngineFileName), "# tes");
            check("engine ketemu dari folder build yang dalam",
                EngineClient.FindEngine(Path.Combine(root, "gui", "dist")) ==
                Path.Combine(root, EngineClient.EngineFileName));
            check("engine di samping exe menang lebih dulu",
                EngineClient.FindEngine(root) == Path.Combine(root, EngineClient.EngineFileName));
            check("engine ketemu dari bin Debug net10 yang dalam",
                EngineClient.FindEngine(Path.Combine(deep, "net10.0-windows")) ==
                Path.Combine(root, EngineClient.EngineFileName));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        check("data di %LOCALAPPDATA%, bukan di folder project",
            AppPaths.DataDirectory.Contains(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                StringComparison.OrdinalIgnoreCase), AppPaths.DataDirectory);
    }


    /// <summary>Engine bawaan: ekstraksi, hash, file rusak, dan balapan.
    /// Bagian sintetisnya jalan di build apa pun; bagian sungguhannya hanya
    /// punya isi di build portable/setup, dan di build dev dia justru
    /// membuktikan bundelnya memang tidak ada.</summary>
    private static void Bundle(CheckFn check)
    {
        var root = Path.Combine(Path.GetTempPath(), "usbshare-bundle-" + Guid.NewGuid().ToString("N"));
        var mutex = "Local\\UsbShare-SelfTest-" + Guid.NewGuid().ToString("N");
        var files = new Dictionary<string, byte[]>
        {
            ["USB-Share.ps1"] = System.Text.Encoding.UTF8.GetBytes("# engine tes\n"),
            ["libusb-win32/bin/amd64/libusb0.sys"] = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray(),
            ["LICENSE"] = System.Text.Encoding.UTF8.GetBytes("MIT\n"),
        };
        try
        {
            EngineBundle.ExtractTo(root, files, mutex);
            check("bundel dikeluarkan utuh termasuk subfoldernya",
                files.All(f => EngineBundle.HashMatches(
                    Path.Combine(root, f.Key.Replace('/', Path.DirectorySeparatorChar)), f.Value)));

            // Rusak dengan panjang sama persis, karena itu kerusakan yang
            // lolos kalau pemeriksaannya hanya ukuran dan tanggal.
            var script = Path.Combine(root, "USB-Share.ps1");
            var bytes = File.ReadAllBytes(script); bytes[2] ^= 0xFF; File.WriteAllBytes(script, bytes);
            File.Delete(Path.Combine(root, "LICENSE"));
            var untouched = Path.Combine(root, "libusb-win32", "bin", "amd64", "libusb0.sys");
            var stamp = File.GetLastWriteTimeUtc(untouched);
            EngineBundle.ExtractTo(root, files, mutex);
            check("file rusak seukuran dan file hilang ditulis ulang, yang utuh tidak disentuh",
                EngineBundle.HashMatches(script, files["USB-Share.ps1"]) &&
                File.Exists(Path.Combine(root, "LICENSE")) &&
                File.GetLastWriteTimeUtc(untouched) == stamp);

            // Delapan penulis bersamaan ke folder kosong yang sama. Tanpa mutex
            // mereka saling menimpa file sementara dan sebagian melempar
            // IOException; dengan mutex semuanya selesai dan isinya cocok.
            var race = Path.Combine(root, "balapan");
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.For(0, 8, _ =>
            {
                try { EngineBundle.ExtractTo(race, files, mutex + "-balapan"); }
                catch (Exception ex) { errors.Add(ex.GetType().Name); }
            });
            check("delapan instance bersamaan tidak balapan menulis",
                errors.IsEmpty && files.All(f => EngineBundle.HashMatches(
                    Path.Combine(race, f.Key.Replace('/', Path.DirectorySeparatorChar)), f.Value)) &&
                !Directory.GetFiles(race, "*.tmp", SearchOption.AllDirectories).Any(),
                errors.IsEmpty ? "" : string.Join(",", errors));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        if (!EngineBundle.IsBundled)
        {
            check("build dev tidak membawa bundel, engine tetap dari folder project",
                EngineClient.Resolve().Source is "folder project" or "USBSHARE_ENGINE_DIR");
            return;
        }

        var resources = EngineBundle.ReadResources();
        string[] wajib =
        {
            "USB-Share.ps1", "Setup.ps1", "Uninstall.ps1", "libusb0.dll", "LICENSE",
            "THIRD_PARTY_NOTICES.md", "libusb-win32/bin/libusb0.cat",
            "libusb-win32/bin/libusb0.inf", "libusb-win32/bin/amd64/install-filter.exe",
            "libusb-win32/bin/amd64/libusb0.sys", "libusb-win32/COPYING_GPL.txt",
            "libusb-win32/COPYING_LGPL.txt", "libusb-win32/AUTHORS.txt",
            "libusb-win32/libusb-win32-source-1.4.0.2.zip",
        };
        check("bundel berisi engine, paket driver amd64, lisensi, dan source libusb",
            wajib.All(w => resources.TryGetValue(w, out var b) && b.Length > 0) &&
            !resources.ContainsKey("Tweak.ps1") && !resources.ContainsKey("iphone_mode.py") &&
            !resources.Keys.Any(k => k.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)),
            $"{resources.Count} file, {resources.Values.Sum(b => b.Length) / 1024} KB");

        var resolved = EngineClient.Resolve();
        var engineDir = EngineBundle.EnsureExtracted();
        check("build portable memakai engine bawaannya di %LOCALAPPDATA%, bukan folder sekitarnya",
            resolved.Source == "bawaan" && engineDir is not null &&
            resolved.Path == Path.Combine(engineDir, EngineClient.EngineFileName) &&
            engineDir.StartsWith(AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(resolved.Path),
            resolved.Path ?? EngineBundle.Error ?? "-");
        check("engine yang dikeluarkan cocok hash-nya dengan bundel, DLL helper dari sana juga",
            engineDir is not null && resources.All(f => EngineBundle.HashMatches(
                Path.Combine(engineDir, f.Key.Replace('/', Path.DirectorySeparatorChar)), f.Value)) &&
            IphoneMode.FindDll() == Path.Combine(engineDir!, "libusb0.dll"));
    }

    /// <summary>
    /// Kredit dan lisensi, dijaga seperti logika lain. Ini bukan hiasan:
    /// aplikasi yang menyebut penulis fork-nya saja, atau yang baris hak
    /// cipta aslinya ikut berubah saat penulisnya ganti nama, adalah
    /// kesalahan yang tidak terlihat dari screenshot mana pun.
    ///
    /// Yang dijaga di sini ada empat. Baris Baksa persis seperti aslinya dan
    /// baris Lumskilat (modifications) ada di sampingnya, termasuk di LICENSE
    /// yang benar-benar tertanam di build portable. Kedua nama penulis asli
    /// disebut di tempat manusia membaca, di kedua bahasa. Tautan dialognya
    /// menunjuk repo yang benar, bukan sekadar tombol bertuliskan benar. Dan
    /// baris kaki kreditnya tidak membuat ukuran normal jadi bergulir.
    /// </summary>
    private static void Credit(CheckFn check)
    {
        check("baris hak cipta asli tidak diubah, baris modifikasi ada di sampingnya",
            Credits.LicenseLineOriginal == "Copyright (c) 2026 Baksa (0xbaksa)" &&
            Credits.LicenseLineFork == "Copyright (c) 2026 Lumskilat (modifications)" &&
            !Credits.LicenseLineOriginal.Contains("0xaander"),
            Credits.LicenseLineOriginal + " | " + Credits.LicenseLineFork);

        check("tautan kredit menunjuk repo asli, repo fork, Synacktiv, dan libusb-win32",
            Credits.OriginalRepoUrl ==
                "https://github.com/0xaander/iphone-usb-reverse-tethering-windows" &&
            Credits.ForkRepoUrl ==
                "https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc" &&
            Credits.SynacktivUrl.Contains("synacktiv.com") &&
            Credits.LibusbUrl == "https://github.com/mcuee/libusb-win32" &&
            Credits.Links.All(u => u.StartsWith("https://", StringComparison.Ordinal)));

        // Kedua bahasa harus menyebut kedua nama penulis asli, fork-nya, dan
        // dua kredit di bawahnya. Terjemahan yang kehilangan satu nama adalah
        // persis cara kredit hilang tanpa ada yang sadar.
        var wajib = new[] { "0xaander", "Baksa", "Lumskilat", "Synacktiv",
            "Florian Le Minoux", "libusb-win32", "MIT", "CDC-NCM" };
        foreach (var (nama, kamus) in new[] { ("Indonesia", Loc.Indonesian), ("Inggris", Loc.English) })
        {
            var teks = string.Join("\n", kamus
                .Where(kv => kv.Key.StartsWith("About", StringComparison.Ordinal) ||
                             kv.Key == "CreditFooter")
                .Select(kv => kv.Value));
            var hilang = wajib.Where(w => !teks.Contains(w, StringComparison.Ordinal)).ToList();
            check($"kredit bahasa {nama} menyebut penulis asli, fork, Synacktiv, dan libusb",
                hilang.Count == 0 && kamus["CreditFooter"].Contains("0xaander") &&
                kamus["CreditFooter"].Contains("Lumskilat"),
                hilang.Count == 0 ? kamus["CreditFooter"] : "hilang: " + string.Join(", ", hilang));
        }

        // Dialognya benar-benar dibuat dan di-layout di kedua bahasa. XAML
        // dialog yang rusak baru ketahuan saat user menekan Tentang, dan itu
        // terlambat.
        foreach (var bahasa in new[] { "id", "en" })
        {
            var loc = new Loc();
            loc.SetLanguage(bahasa);
            var dialog = new AboutWindow(loc);
            var root = (FrameworkElement)dialog.Content;
            root.Measure(new Size(620, double.PositiveInfinity));
            var wanted = root.DesiredSize.Height;
            root.Arrange(new Rect(0, 0, 620, Math.Min(860, wanted)));
            root.UpdateLayout();
            var lines = (TextBlock)dialog.FindName("LicenseLinesEl");
            var chrome = WindowChrome.GetWindowChrome(dialog);
            check($"dialog Tentang ({bahasa}) termuat, tautannya benar, kacanya hanya dari bawah",
                dialog.LinkUrls.SequenceEqual(Credits.Links) &&
                lines.Text.Contains(Credits.LicenseLineOriginal) &&
                lines.Text.Contains(Credits.LicenseLineFork) &&
                ((TextBlock)dialog.FindName("VersionEl")).Text.Contains(AppPaths.Version) &&
                ((TextBlock)dialog.FindName("OriginalBodyEl")).ActualHeight > 30 &&
                chrome is not null && chrome.GlassFrameThickness.Top == 0 &&
                chrome.GlassFrameThickness.Bottom >= 4000 &&
                // Dialog kredit yang bergulir menyembunyikan persis paragraf
                // lisensinya, dan tangkapan jendela sungguhan menunjukkan itu
                // kejadian sebelum cek ini ada.
                wanted <= 860 &&
                ((ScrollViewer)dialog.FindName("AboutScroll")).ScrollableHeight <= 0.5,
                $"isi {root.DesiredSize.Width:0}x{wanted:0} dari 860, " +
                $"{dialog.LinkUrls.Count} tautan");
            dialog.Close();
        }

        // Versi di metadata .exe dan versi yang aplikasi sebut harus sama.
        // Keduanya ditulis di tempat berbeda (.csproj dan AppPaths), dan
        // folder engine memakai yang kedua, jadi selisih di sini berarti
        // Properties .exe berbohong soal folder yang dia buat.
        var assembly = typeof(AppPaths).Assembly;
        // ProcessPath, bukan Assembly.Location: yang kedua kosong di
        // single-file (IL3000) dan .exe-nyalah yang mau diperiksa.
        var fileVersion = Environment.ProcessPath is { } exePath
            ? System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath).FileVersion
            : null;
        var product = assembly.GetName().Version?.ToString(3);
        check("versi aplikasi, assembly, dan metadata .exe sama",
            product == AppPaths.Version &&
            (fileVersion is null || fileVersion.StartsWith(AppPaths.Version, StringComparison.Ordinal)),
            $"aplikasi {AppPaths.Version}, assembly {product}, file {fileVersion ?? "-"}");

        // LICENSE dan notices yang benar-benar tertanam. Build dev tidak
        // membawa bundel, jadi di sana yang diperiksa file project-nya, yang
        // memang sumber yang akan ditanam saat publish.
        string? license = null, notices = null;
        var sumber = "bundel tertanam";
        if (EngineBundle.IsBundled)
        {
            var resources = EngineBundle.ReadResources();
            if (resources.TryGetValue("LICENSE", out var l))
                license = System.Text.Encoding.UTF8.GetString(l);
            if (resources.TryGetValue("THIRD_PARTY_NOTICES.md", out var n))
                notices = System.Text.Encoding.UTF8.GetString(n);
        }
        else
        {
            sumber = "folder project";
            var engine = EngineClient.Resolve().Path;
            var dir = engine is null ? null : Path.GetDirectoryName(engine);
            if (dir is not null && File.Exists(Path.Combine(dir, "LICENSE")))
                license = File.ReadAllText(Path.Combine(dir, "LICENSE"));
            if (dir is not null && File.Exists(Path.Combine(dir, "THIRD_PARTY_NOTICES.md")))
                notices = File.ReadAllText(Path.Combine(dir, "THIRD_PARTY_NOTICES.md"));
        }
        check($"LICENSE ({sumber}) memuat kedua baris hak cipta dan teks MIT utuh",
            license is not null &&
            license.Contains(Credits.LicenseLineOriginal + "\n" + Credits.LicenseLineFork) &&
            license.Contains("MIT License") &&
            license.Contains("The above copyright notice and this permission notice") &&
            !license.Contains("Copyright (c) 2026 0xaander"),
            license is null ? "LICENSE tidak ketemu" : $"{license.Length} karakter");
        check($"notices ({sumber}) menyebut penulis asli, fork, Synacktiv, dan lisensi libusb",
            notices is not null &&
            new[] { "0xaander", "Baksa (0xbaksa)", "Lumskilat", "Synacktiv",
                    "libusb-win32", "GNU General Public License v3",
                    "GNU Lesser General Public License v3", Credits.OriginalRepoUrl,
                    Credits.ForkRepoUrl }
                .All(w => notices.Contains(w, StringComparison.Ordinal)),
            notices is null ? "notices tidak ketemu" : $"{notices.Length} karakter");
    }

    private static void Themes(CheckFn check)
    {
        check("tingkat kaca dipilih benar untuk tiap keadaan",
            GlassBackdrop.DecideTier(26200, true, false) == BackdropTier.AcrylicWindows11 &&
            GlassBackdrop.DecideTier(19045, true, false) == BackdropTier.AcrylicWindows10 &&
            GlassBackdrop.DecideTier(26200, false, false) == BackdropTier.Solid &&
            GlassBackdrop.DecideTier(26200, true, true) == BackdropTier.Solid);

        var dark = ThemeManager.LoadDictionary(GlassTheme.Gelap);
        var light = ThemeManager.LoadDictionary(GlassTheme.Terang);
        var darkKeys = dark.Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet();
        var lightKeys = light.Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet();
        check("kunci tema gelap dan terang sama persis",
            darkKeys.SetEquals(lightKeys),
            darkKeys.SetEquals(lightKeys)
                ? $"{darkKeys.Count} kunci"
                : $"hanya gelap [{string.Join(", ", darkKeys.Except(lightKeys))}] " +
                  $"hanya terang [{string.Join(", ", lightKeys.Except(darkKeys))}]");

        var contrasts = new[]
        {
            ("gelap teks", Contrast((Color)dark["TextColor"], (Color)dark["SolidBackgroundColor"])),
            ("gelap redup", Contrast((Color)dark["MutedColor"], (Color)dark["SolidBackgroundColor"])),
            ("terang teks", Contrast((Color)light["TextColor"], (Color)light["SolidBackgroundColor"])),
            ("terang redup", Contrast((Color)light["MutedColor"], (Color)light["SolidBackgroundColor"])),
        };
        check("kontras teks kedua tema di atas 4,5 banding 1",
            contrasts.All(c => c.Item2 >= 4.5),
            string.Join(", ", contrasts.Select(c => $"{c.Item1} {c.Item2:0.0}")));
    }

    private static void Xaml(CheckFn check)
    {
        try
        {
            var settings = new Settings { WindowWidth = 1120, WindowHeight = 780 };
            var viewModel = new MainViewModel(settings, demo: true, elevated: true);
            viewModel.LoadDemo();

            check("demo menghasilkan sesi terhubung dengan satu sambung ulang",
                viewModel.SessionActive && viewModel.ReconnectText == "1" &&
                viewModel.GraphPoints.Count == StatsTracker.HistoryLength &&
                viewModel.LogEntries.Count > 10,
                $"{viewModel.StateText}, log {viewModel.LogEntries.Count}, titik {viewModel.GraphPoints.Count}");

            var window = new MainWindow(viewModel, settings);
            var root = (System.Windows.FrameworkElement)window.Content;
            root.Measure(new System.Windows.Size(1120, 780));
            root.Arrange(new System.Windows.Rect(0, 0, 1120, 780));
            root.UpdateLayout();
            check("XAML jendela utama termuat dan ter-layout",
                window.DataContext is MainViewModel && root.ActualWidth > 0,
                $"{root.ActualWidth:0}x{root.ActualHeight:0}");

            // Ukuran kecil juga, karena panel yang sesak baru ketahuan di sana.
            root.Measure(new System.Windows.Size(880, 620));
            root.Arrange(new System.Windows.Rect(0, 0, 880, 620));
            root.UpdateLayout();
            check("tata letak bertahan di ukuran minimum", root.ActualWidth > 0);

            ThemeManager.Apply(GlassTheme.Terang);
            root.UpdateLayout();
            var lightBrush = System.Windows.Application.Current.TryFindResource("TextBrush")
                as SolidColorBrush;
            check("tema terang terpasang dan ter-layout",
                ThemeManager.Current == GlassTheme.Terang && lightBrush is not null &&
                lightBrush.Color.R < 0x60);

            viewModel.SetEnglishCommand.Execute(null);
            root.UpdateLayout();
            check("bahasa Inggris terpasang di jendela yang sama",
                viewModel.IsEnglish && viewModel.StateText == "Connected",
                viewModel.StateText);
            viewModel.SetIndonesianCommand.Execute(null);
            ThemeManager.Apply(GlassTheme.Gelap);
            root.UpdateLayout();
            window.Close();
        }
        catch (Exception ex)
        {
            check("XAML jendela utama termuat dan ter-layout", false,
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    // --- Tata letak dengan data yang menyulitkan --------------------------------
    //
    // Bagian ini lahir dari bug 1.0.0 yang dilihat user di layar sungguhan:
    // "Apple Mobile Device USB Composite Device" menimpa label di kirinya
    // sampai tinggal "iPh", baris setup terakhir terpotong di tepi bawah
    // panel yang bergulir sendiri, dan tombol jendelanya kecil serta tidak
    // sejajar. Demo waktu itu memakai nama pendek, jadi tidak ada satu pun
    // screenshot yang menunjukkannya.
    //
    // Karena itu yang diukur di sini bukan data contoh yang ramah, melainkan
    // keadaan screenshot user persis (bahasa Inggris, tema terang, adapter
    // belum ada, libusb0.dll belum dimuat) dan keadaan terhubung penuh dengan
    // nama adapter panjang, di ukuran normal dan ukuran minimum. Angkanya
    // dicetak supaya kegagalan berikutnya mengatakan seberapa jauh, bukan
    // cuma bahwa dia gagal.

    private static Rect Bounds(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(
            new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static void Layout(FrameworkElement root, double width, double height)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        // ScrollViewer menghitung ulang viewport-nya sesudah scrollbar
        // muncul atau hilang, dan tinggi Grid isi terikat ke viewport itu.
        // Satu putaran lagi membuat angkanya yang sudah menetap.
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
    }


    // --- Sensor laporan/log ----------------------------------------------------

    private static void RedactionChecks(CheckFn check)
    {
        var raw = string.Join("\n",
            "engine: C:\\Users\\budi\\AppData\\Local\\UsbShare\\engine\\1.5.2\\USB-Share.ps1",
            "{\"phone\":{\"name\":\"iPhone Budi\",\"id\":\"USB\\\\VID_05AC&PID_12A8\\\\000099990001AAAA2222BBBB\",\"problem\":\"CM_PROB_NONE\"},",
            "\"adapter\":{\"name\":\"Ethernet 5\",\"guid\":\"{11111111-2222-3333-4444-555555555555}\",\"mac\":\"AA-BB-CC-DD-EE-FF\"},",
            "\"lease\":{\"ip\":\"192.168.137.199\",\"mac\":\"aa:bb:cc:dd:ee:ff\"},\"configIndex\":\"2/0\"}",
            "phone detected: iPhone Budi",
            "lease MAC 11-22-33-44-55-66 ip 192.168.137.199 timing wait-filter 0.20s",
            "path json C:\\\\Users\\\\budi\\\\AppData\\\\Local\\\\UsbShare",
            // Username ber-spasi di luar AppData (baris "Log diekspor ke"
            // sesudah ekspor) dan nama iPhone bentuk watchdog ID/berkurung.
            "Log diekspor ke C:\\Users\\John Doe\\Desktop\\a.log",
            "iPhone terdeteksi: iPhone (Budi)",
            "phone: iPhone (Budi) [OK CM_PROB_NONE] USB\\VID_05AC&PID_12A8\\SERIALFAKE123",
            // Bentuk persis JSON probe sungguhan: & ter-escape \u0026,
            // backslash ganda. Bentuk inilah yang lolos di uji 1.5.2 pertama.
            "{\"phone\":{\"name\":\"iPhone \\\"Budi\\\"\",\"id\":\"USB\\\\VID_05AC\\u0026PID_12A8\\\\SERIALFAKE123\",\"problem\":\"CM_PROB_NONE\"},",
            "\"adapter\":{\"name\":\"Ethernet 5\",\"pnpId\":\"USB\\\\VID_05AC\\u0026PID_12A8\\u0026MI_02\\\\6\\u0026INSTFAKE456\\u00260\\u00260002\",",
            "\"guid\":\"{11111111\\u002D2222\\u002D3333\\u002D4444\\u002D555555555555}\",\"mac\":\"AA\\u003ABB\\u003ACC\\u003ADD\\u003AEE\\u003AFF\"},",
            "\"other\":{\"id\":\"PCI\\\\VEN_8086\\u0026DEV_1234\\\\3\\u0026OTHERFAKE789\\u00260\\u0026A0\"},\"udid\":\"00009999\\u002D0001AAAA2222BBBB\"}");
        var clean = Redactor.Redact(raw);
        check("sensor: serial iPhone hilang", !clean.Contains("000099990001AAAA2222BBBB"), clean);
        check("sensor: VID/PID dipertahankan", clean.Contains("VID_05AC&PID_12A8"));
        check("sensor: nama iPhone hilang", !clean.Contains("Budi") && !clean.Contains("budi"), clean);
        check("sensor: MAC asli hilang", !clean.Contains("AA-BB") && !clean.Contains("11-22-33"));
        check("sensor: MAC konsisten satu label", clean.Split("MAC-1").Length - 1 == 3, clean);
        check("sensor: MAC kedua label lain", clean.Contains("MAC-2"));
        check("sensor: GUID hilang", !clean.Contains("11111111-2222"));
        check("sensor: path jadi %LOCALAPPDATA%", clean.Contains("%LOCALAPPDATA%"));
        check("sensor: IP lease dipertahankan", clean.Contains("192.168.137.199"));
        check("sensor: nama adapter dipertahankan", clean.Contains("Ethernet 5"));
        check("sensor: problem dan configIndex dipertahankan",
            clean.Contains("CM_PROB_NONE") && clean.Contains("2/0"));
        check("sensor: timing dipertahankan", clean.Contains("wait-filter 0.20s"));
        check("sensor: serial JSON ter-escape hilang", !clean.Contains("SERIALFAKE123"), clean);
        check("sensor: instance pnpId ter-escape hilang", !clean.Contains("INSTFAKE456"), clean);
        check("sensor: MI_02 dipertahankan", clean.Contains("MI_02"), clean);
        check("sensor: id bus lain segmen akhir hilang",
            !clean.Contains("OTHERFAKE789") && clean.Contains("VEN_8086"), clean);
        check("sensor: GUID dan UDID ter-escape hilang",
            !clean.Contains("11111111") && !clean.Contains("00009999"), clean);
        check("sensor: username ber-spasi hilang utuh",
            !clean.Contains("John") && !clean.Contains("Doe") &&
            clean.Contains("%USERPROFILE%\\Desktop\\a.log"), clean);
        check("sensor: nama iPhone terdeteksi/berkurung hilang",
            clean.Contains("iPhone terdeteksi: <iPhone>") &&
            clean.Contains("phone: <iPhone> [OK CM_PROB_NONE]"), clean);
    }

    // --- Pemeriksa update --------------------------------------------------------

    private static void UpdateChecks(CheckFn check)
    {
        var current = new Version(1, 5, 2);
        var newer = UpdateChecker.Parse(
            "{\"tag_name\":\"v1.5.3\",\"html_url\":\"https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/tag/v1.5.3\",\"body\":\"catatan\"}",
            current);
        check("update: versi lebih baru dikenali",
            newer.Outcome == UpdateCheckOutcome.UpdateAvailable &&
            newer.Update?.Version == new Version(1, 5, 3));
        check("update: versi sama berarti sudah terbaru", UpdateChecker.Parse(
            "{\"tag_name\":\"v1.5.2\",\"html_url\":\"https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/tag/v1.5.2\"}",
            current).Outcome == UpdateCheckOutcome.UpToDate);
        check("update: versi lebih lama berarti sudah terbaru", UpdateChecker.Parse(
            "{\"tag_name\":\"v1.5.1\",\"html_url\":\"https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/tag/v1.5.1\"}",
            current).Outcome == UpdateCheckOutcome.UpToDate);
        check("update: tautan asing ditolak sebagai tidak terjangkau", UpdateChecker.Parse(
            "{\"tag_name\":\"v9.9.9\",\"html_url\":\"https://evil.example/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/tag/v9.9.9\"}",
            current).Outcome == UpdateCheckOutcome.Unreachable);
        check("update: http ditolak", !UpdateChecker.IsSafeReleaseUrl(
            "http://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest"));
        check("update: repo lain ditolak", !UpdateChecker.IsSafeReleaseUrl(
            "https://github.com/orang/lain/releases/latest"));
        check("update: jawaban rusak berarti tidak terjangkau",
            UpdateChecker.Parse("bukan json", current).Outcome == UpdateCheckOutcome.Unreachable);
        var now = new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);
        check("update: cek otomatis sekali sehari",
            UpdateChecker.ShouldAutoCheck(true, null, now) &&
            !UpdateChecker.ShouldAutoCheck(true, now.AddHours(-2), now) &&
            UpdateChecker.ShouldAutoCheck(true, now.AddHours(-25), now) &&
            !UpdateChecker.ShouldAutoCheck(false, null, now));
    }

    private static (bool Ok, string Detail) DetailRows(MainWindow window, FrameworkElement root)
    {
        var panel = Bounds((FrameworkElement)window.FindName("RightPanel"), root);
        var problems = new List<string>();
        var measured = new List<string>();
        foreach (var name in new[] { "Phone", "Adapter", "PhoneIp", "Uplink", "Duration" })
        {
            var label = (TextBlock)window.FindName("Label" + name + "El");
            var value = (TextBlock)window.FindName("Value" + name + "El");
            var labelBox = Bounds(label, root);
            var valueBox = Bounds(value, root);
            measured.Add($"{name} label {labelBox.Width:0} nilai {valueBox.Width:0}x{valueBox.Height:0}");

            // Celahnya harus positif. Di 1.0.0 celah baris iPhone negatif
            // lebih dari seratus piksel, dan itulah tumpang tindihnya.
            if (valueBox.Left < labelBox.Right - 0.5)
                problems.Add($"{name}: nilai mulai {valueBox.Left:0}, label berakhir {labelBox.Right:0}");
            if (valueBox.Right > panel.Right - 12 || labelBox.Left < panel.Left + 12)
                problems.Add($"{name}: keluar panel ({labelBox.Left:0}..{valueBox.Right:0} dari {panel.Left:0}..{panel.Right:0})");
            if (value.TextWrapping != TextWrapping.Wrap)
                problems.Add($"{name}: nilai tidak membungkus");
            if (string.IsNullOrWhiteSpace(value.Text))
                problems.Add($"{name}: nilai kosong");
        }
        return (problems.Count == 0,
            problems.Count == 0 ? string.Join(", ", measured) : string.Join("; ", problems));
    }

    private static void VisualLayout(CheckFn check)
    {
        try
        {
            // Keadaan user: Inggris, terang, baru dibuka.
            ThemeManager.Apply(GlassTheme.Terang);
            var settings = new Settings
            {
                WindowWidth = 1120, WindowHeight = 780, Language = "en", Theme = "terang",
            };
            var viewModel = new MainViewModel(settings, demo: true, elevated: true);
            viewModel.LoadDemo("awal");
            check("demo awal meniru keadaan sungguhan user, bukan data ramah",
                viewModel.PhoneText == "Apple Mobile Device USB Composite Device" &&
                viewModel.AdapterText == "not there yet" &&
                viewModel.UplinkText == "Ethernet" &&
                !viewModel.HasPhoneIp && !viewModel.HasSession &&
                viewModel.SetupItems.Count == 5 &&
                viewModel.SetupItems[3].State == "unknown" &&
                viewModel.SetupItems[3].Note == "not checked yet" &&
                viewModel.GraphEmptyVisibility == Visibility.Visible,
                $"{viewModel.PhoneText} | {viewModel.AdapterText} | {viewModel.PhoneIpText}");

            var window = new MainWindow(viewModel, settings);
            var root = (FrameworkElement)window.Content;
            Layout(root, 1120, 780);

            var rows = DetailRows(window, root);
            check("baris label dan nilai tidak tumpang tindih dengan nama perangkat penuh",
                rows.Ok, rows.Detail);

            var phoneValue = (TextBlock)window.FindName("ValuePhoneEl");
            var phoneLabel = (TextBlock)window.FindName("LabelPhoneEl");
            check("nama perangkat panjang membungkus di kolomnya dan labelnya utuh",
                phoneValue.ActualHeight > 26 && phoneLabel.Text == "iPhone" &&
                phoneLabel.ActualWidth <= 118,
                $"nilai {phoneValue.ActualWidth:0}x{phoneValue.ActualHeight:0}, " +
                $"label {phoneLabel.ActualWidth:0}x{phoneLabel.ActualHeight:0}");

            var page = (ScrollViewer)window.FindName("PageScroll");
            var panel = Bounds((FrameworkElement)window.FindName("RightPanel"), root);
            var content = Bounds((FrameworkElement)window.FindName("RightPanelContent"), root);
            var setup = Bounds((FrameworkElement)window.FindName("UninstallDriverButton"), root);
            // Baris kaki kredit ikut diukur. Dia baris terakhir, jadi dialah
            // yang pertama terdorong keluar kalau isinya bertambah, dan
            // "muat tanpa gulir" tanpa menyebutnya akan tetap lulus sementara
            // nama penulis aslinya terpotong di tepi bawah.
            var footer = Bounds((FrameworkElement)window.FindName("CreditFooter"), root);
            var footerText = (TextBlock)window.FindName("CreditFooterEl");
            var aboutButton = (Button)window.FindName("AboutButton");
            check("baris kaki kredit terlihat utuh di ukuran normal, tombol Tentang bisa diklik",
                footer.Bottom <= 780 && footer.Top > 700 &&
                footerText.Text.Contains("0xaander") &&
                footerText.Text.Contains("Lumskilat") &&
                footerText.ActualWidth > 300 &&
                aboutButton.ActualWidth >= 56 && aboutButton.ActualHeight >= 22 &&
                Bounds(aboutButton, root).Right <= 1120 - 12,
                $"kaki {footer.Top:0}..{footer.Bottom:0} dari {root.ActualHeight:0}, " +
                $"baris {string.Join("/", ((Grid)window.FindName("ContentGrid")).RowDefinitions.Select(r => r.ActualHeight.ToString("0")))}, " +
                $"isi {((FrameworkElement)window.FindName("ContentGrid")).ActualHeight:0}, " +
                $"log {((ListBox)window.FindName("LogList")).ActualHeight:0}, " +
                $"viewport {page.ViewportHeight:0}, teks {footerText.ActualWidth:0}, " +
                $"tombol {aboutButton.ActualWidth:0}x{aboutButton.ActualHeight:0}");
            check("ukuran normal muat tanpa gulir dan panel kanan tidak terpotong",
                page.ScrollableHeight <= 0.5 && page.ScrollableWidth <= 0.5 &&
                content.Bottom <= panel.Bottom - 14 && setup.Bottom <= panel.Bottom - 14 &&
                ((Button)window.FindName("InstallDriverButton")).ActualHeight >= 32 &&
                ((Button)window.FindName("UninstallDriverButton")).ActualHeight >= 32 &&
                ((Button)window.FindName("InstallDriverButton")).IsEnabled &&
                ((Button)window.FindName("UninstallDriverButton")).IsEnabled,
                $"gulir {page.ScrollableHeight:0}, isi panel berakhir {content.Bottom:0}, " +
                $"panel berakhir {panel.Bottom:0}");

            var minimize = (Button)window.FindName("MinimizeButton");
            var maximize = (Button)window.FindName("MaximizeButton");
            var close = (Button)window.FindName("CloseWindowButton");
            var theme = (Button)window.FindName("ThemeButton");
            var pill = (FrameworkElement)window.FindName("LanguagePill");
            double Center(FrameworkElement e) => Bounds(e, root).Top + e.ActualHeight / 2;
            var centers = new[] { Center(minimize), Center(maximize), Center(close),
                Center(theme), Center(pill) };
            check("tombol jendela 46x32 dan rata tengah dengan pil bahasa dan tombol tema",
                new[] { minimize, maximize, close }.All(b =>
                    Math.Abs(b.ActualWidth - 46) < 0.5 && Math.Abs(b.ActualHeight - 32) < 0.5) &&
                centers.Max() - centers.Min() <= 1.5 &&
                Bounds(close, root).Right <= 1120 - 6,
                $"tengah {string.Join("/", centers.Select(c => c.ToString("0.0")))}, " +
                $"tepi kanan tutup {Bounds(close, root).Right:0}");
            // Bug yang user foto dua kali: frame kaca yang menutupi caption
            // (-1) membuat DWM menggambar tombol aslinya di atas tombol
            // custom, dan render offscreen tidak bisa melihatnya. Yang bisa
            // dijaga di sini konfigurasinya; gambarnya dibuktikan tangkapan
            // jendela sungguhan di PC user.
            var chrome = WindowChrome.GetWindowChrome(window);
            check("frame kaca hanya dari bawah, caption tidak disentuh DWM",
                chrome is not null && chrome.GlassFrameThickness.Top == 0 &&
                chrome.GlassFrameThickness.Left == 0 &&
                chrome.GlassFrameThickness.Right == 0 &&
                chrome.GlassFrameThickness.Bottom >= 4000 &&
                !chrome.UseAeroCaptionButtons && chrome.CaptionHeight == 52 &&
                chrome.ResizeBorderThickness.Left == 6,
                chrome is null ? "chrome tidak ada"
                    : $"kaca {chrome.GlassFrameThickness}, caption {chrome.CaptionHeight}, " +
                      $"resize {chrome.ResizeBorderThickness}");
            check("tombol tema menyebut tema yang sedang dipakai",
                ((TextBlock)window.FindName("ThemeLabel")).Text == "Light",
                ((TextBlock)window.FindName("ThemeLabel")).Text);

            // Ukuran minimum: halamannya yang bergulir, dengan scrollbar
            // ramping di talangnya sendiri. Tidak ada yang terpotong di dalam
            // panel, dan tidak ada gulir mendatar.
            Layout(root, 880, 620);
            var smallRows = DetailRows(window, root);
            var bar = Descendants<ScrollBar>(page)
                .FirstOrDefault(b => b.Orientation == Orientation.Vertical &&
                                     b.ActualWidth > 0);
            check("ukuran minimum bergulir sebagai halaman, tanpa tumpang tindih dan tanpa gulir mendatar",
                smallRows.Ok && page.ScrollableHeight > 0 && page.ScrollableWidth <= 0.5,
                $"gulir tegak {page.ScrollableHeight:0}, mendatar {page.ScrollableWidth:0}" +
                (smallRows.Ok ? "" : "; " + smallRows.Detail));
            check("scrollbar yang tampil benar-benar ramping, bukan bawaan WPF",
                bar is not null && bar.ActualWidth <= 12.5,
                bar is null ? "scrollbar tidak ketemu" : $"lebar {bar.ActualWidth:0}");
            window.Close();

            // Terhubung penuh: nama adapter panjang, alamat, grafik terisi.
            ThemeManager.Apply(GlassTheme.Gelap);
            var idSettings = new Settings
            {
                WindowWidth = 1120, WindowHeight = 780, Language = "id", Theme = "gelap",
            };
            var connected = new MainViewModel(idSettings, demo: true, elevated: true);
            connected.LoadDemo();
            check("demo terhubung membawa nama adapter panjang dan alamat iPhone",
                connected.AdapterText == "Apple Mobile Device Ethernet 3" &&
                connected.PhoneIpText == "192.168.137.180" &&
                connected.GraphEmptyVisibility == Visibility.Collapsed,
                $"{connected.AdapterText} | {connected.PhoneIpText} | {connected.DurationText}");
            var idWindow = new MainWindow(connected, idSettings);
            var idRoot = (FrameworkElement)idWindow.Content;
            Layout(idRoot, 1120, 780);
            var idRows = DetailRows(idWindow, idRoot);
            var idPage = (ScrollViewer)idWindow.FindName("PageScroll");
            var idPanel = Bounds((FrameworkElement)idWindow.FindName("RightPanel"), idRoot);
            var idContent = Bounds((FrameworkElement)idWindow.FindName("RightPanelContent"), idRoot);
            check("terhubung penuh dalam bahasa Indonesia juga muat dan tidak tumpang tindih",
                idRows.Ok && idPage.ScrollableHeight <= 0.5 &&
                idContent.Bottom <= idPanel.Bottom - 14,
                idRows.Ok
                    ? $"gulir {idPage.ScrollableHeight:0}, isi {idContent.Bottom:0} dari {idPanel.Bottom:0}"
                    : idRows.Detail);

            // Ringkasan setup yang belum lengkap jauh lebih panjang daripada
            // "Setup terlihat lengkap.", dan panelnya harus tetap menampungnya.
            ((TextBlock)idWindow.FindName("SetupSummaryEl")).Text =
                new Loc()["SetupIncomplete"];
            Layout(idRoot, 1120, 780);
            var incomplete = Bounds((FrameworkElement)idWindow.FindName("RightPanelContent"), idRoot);
            check("ringkasan setup belum lengkap juga muat di panelnya",
                incomplete.Bottom <= idPanel.Bottom - 8,
                $"isi {incomplete.Bottom:0} dari {idPanel.Bottom:0}");

            // Nilai yang jauh lebih panjang dari apa pun yang sungguhan:
            // kolomnya yang menentukan, jadi ini pun tidak boleh tumpang tindih.
            var extreme = (TextBlock)idWindow.FindName("ValueAdapterEl");
            extreme.Text = "Apple Mobile Device USB Composite Device Ethernet " +
                           "dengan nama yang sangat panjang sekali (Disconnected)";
            Layout(idRoot, 1120, 780);
            var extremeRows = DetailRows(idWindow, idRoot);
            check("nilai sepanjang apa pun tetap di kolomnya sendiri",
                extremeRows.Ok && extreme.ActualHeight > 40,
                $"nilai {extreme.ActualWidth:0}x{extreme.ActualHeight:0}" +
                (extremeRows.Ok ? "" : "; " + extremeRows.Detail));
            idWindow.Close();
        }
        catch (Exception ex)
        {
            check("tata letak visual terukur", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Gerakan jendela utama: pil bahasa yang diukur dari tombol sungguhan,
    /// bahasa yang diganti saat teksnya tidak terlihat, dan reduced motion
    /// yang membuat semuanya seketika. Mesinnya sama dengan setup, jadi
    /// halaman wizard dan pengaman tutup instalasi diuji di sana; yang diuji
    /// di sini adalah sambungannya ke jendela ini.
    /// </summary>
    private static void MotionChecks(CheckFn check)
    {
        try
        {
            check("satu saklar animasi Windows saja yang mati sudah berarti reduced",
                !Motion.DecideReduced(true, true, true, false) &&
                Motion.DecideReduced(false, true, true, false) &&
                Motion.DecideReduced(true, false, true, false) &&
                Motion.DecideReduced(true, true, false, false) &&
                Motion.DecideReduced(true, true, true, true));
            check("durasi jendela pergi tetap pendek",
                Motion.WindowOutMs >= 150 && Motion.WindowOutMs <= 200 &&
                Motion.WindowMinimizeMs >= 150 && Motion.WindowMinimizeMs <= 200 && Motion.PageMs <= 300,
                $"tutup {Motion.WindowOutMs} ms, minimize {Motion.WindowMinimizeMs} ms, kembali {Motion.WindowInMs} ms");

            ThemeManager.Apply(GlassTheme.Gelap);
            var settings = new Settings
            {
                WindowWidth = 1120, WindowHeight = 780, Language = "id", Theme = "gelap",
            };
            var viewModel = new MainViewModel(settings, demo: true, elevated: true);
            viewModel.LoadDemo();
            check("demo tidak pernah menulis pengaturan user", settings.Transient);
            var window = new MainWindow(viewModel, settings);
            var root = (FrameworkElement)window.Content;
            Layout(root, 1120, 780);

            var pill = window.PillMotion;
            var idButton = (ToggleButton)window.FindName("LangIdButton");
            var enButton = (ToggleButton)window.FindName("LangEnButton");
            check("pil bahasa terpasang di bahasa awal sesudah layout, juga di luar layar",
                pill.ThumbWidth > 0 && Math.Abs(pill.ThumbX) < 0.5 &&
                Math.Abs(pill.ThumbWidth - idButton.ActualWidth) < 0.5,
                $"pil {pill.ThumbX:0.0} lebar {pill.ThumbWidth:0.0}, tombol ID {idButton.ActualWidth:0.0}");

            pill.MoveTo(1);
            pill.SeekForDemo(0.5);
            var midX = pill.ThumbX;
            pill.SeekForDemo(1);
            check("pil bergeser melewati tengah, lalu mendarat selebar tombol EN",
                midX > 0 && pill.ThumbX > midX &&
                Math.Abs(pill.ThumbWidth - enButton.ActualWidth) < 0.5,
                $"tengah {midX:0.0}, EN {pill.ThumbX:0.0} lebar {pill.ThumbWidth:0.0}");
            pill.MoveTo(0, animate: false);

            // Jendela yang belum ditampilkan mengganti bahasa seketika, dan
            // perintah view model tetap yang melakukannya.
            window.SwitchLanguage("en");
            Layout(root, 1120, 780);
            check("ganti bahasa sampai ke view model, pil, dan kedua tombolnya",
                viewModel.IsEnglish && viewModel.StateText == "Connected" &&
                enButton.IsChecked == true && idButton.IsChecked == false && pill.ThumbX > 0,
                $"{viewModel.StateText}, pil {pill.ThumbX:0.0}");
            window.SwitchLanguage("en");
            check("mengklik bahasa yang sudah aktif tidak menggerakkan apa pun",
                enButton.IsChecked == true && !pill.IsAnimating);

            var close = (Button)window.FindName("CloseWindowButton");
            var theme = (Button)window.FindName("ThemeButton");
            close.ApplyTemplate();
            theme.ApplyTemplate();
            check("tombol jendela dan tombol tema punya lapis hover yang memudar",
                close.Template.FindName("HoverLayer", close) is FrameworkElement { Opacity: 0 } &&
                close.Template.FindName("PressLayer", close) is FrameworkElement &&
                theme.Template.FindName("HoverLayer", theme) is FrameworkElement &&
                Motion.GetPressScale(close) == 1 && Motion.GetPressScale(theme) < 1);

            var probe = new Border();
            var language = new LanguageTransition(new FrameworkElement[] { probe });
            var swaps = 0;
            Motion.ReducedOverride = true;
            try
            {
                language.Request(() => swaps++);
                pill.MoveTo(0);
                check("reduced motion: bahasa dan pil seketika, tanpa keadaan tengah",
                    swaps == 1 && probe.Opacity == 1 && !language.IsAnimating &&
                    !pill.IsAnimating && Math.Abs(pill.ThumbX) < 0.5);
            }
            finally { Motion.ReducedOverride = null; }

            // Frame DWM tidak ikut berubah demi animasi jendela. Yang
            // digerakkan isinya, jadi kombinasi yang terbukti memberi kaca
            // penuh dan tepat satu set tombol tetap persis.
            var chrome = WindowChrome.GetWindowChrome(window);
            check("animasi jendela tidak menyentuh frame DWM dari bawah",
                chrome is not null && chrome.GlassFrameThickness == new Thickness(0, 0, 0, 10000) &&
                !window.AllowsTransparency);
            window.Close();
        }
        catch (Exception ex)
        {
            check("gerakan jendela utama terukur", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Panel panduan driver: keputusan ukurannya dimainkan sebagai fungsi
    /// murni di layar buatan, lalu animasinya sungguhan dijalankan di jendela
    /// yang tidak ditampilkan. Tepi kanan layar, layar kecil, dan maximized
    /// tidak bisa dibuktikan dari tangkapan di PC user tanpa menyeret
    /// jendelanya ke mana-mana, jadi angkanya yang dibuktikan di sini dan
    /// gambarnya dibuktikan tangkapan jendela sungguhan.
    /// </summary>
    private static void GuideChecks(CheckFn check)
    {
        try
        {
            var big = new Rect(0, 0, 1920, 1040);

            // Layar lega: dashboard tidak membayar ruang panel.
            var open = GuideLayout.PlanOpen(1120, 200, big, maximized: false);
            check("panduan di layar lega: jendela melebar selebar panel, dashboard utuh",
                open.PanelWidth == GuideLayout.PreferredPanel &&
                open.DashboardWidth == 1120 && open.WindowLeft == 200 &&
                open.WidenedBy == GuideLayout.PreferredPanel && open.LeftShift == 0,
                $"panel {open.PanelWidth:0}, dashboard {open.DashboardWidth:0}, " +
                $"jendela {open.WindowWidth:0} di {open.WindowLeft:0}");

            // Jendela yang sudah diperbesar user mempertahankan ukurannya.
            var enlarged = GuideLayout.PlanOpen(1400, 100, big, maximized: false);
            check("jendela yang diperbesar user tetap selebar itu dashboard-nya",
                enlarged.DashboardWidth == 1400 &&
                enlarged.PanelWidth == GuideLayout.PreferredPanel);

            // Tepi kanan: jendelanya geser ke kiri secukupnya, panelnya utuh.
            var edge = GuideLayout.PlanOpen(1120, 760, big, maximized: false);
            check("dekat tepi kanan jendela geser ke kiri, tidak menjorok keluar",
                edge.WindowLeft + edge.WindowWidth <= big.Right &&
                edge.WindowLeft >= big.Left && edge.LeftShift < 0 &&
                edge.DashboardWidth == 1120 &&
                edge.PanelWidth == GuideLayout.PreferredPanel,
                $"kiri 760 jadi {edge.WindowLeft:0}, kanan {edge.WindowLeft + edge.WindowWidth:0} dari {big.Right:0}");
            var back = GuideLayout.PlanClose(edge.WindowWidth, edge.WindowLeft,
                edge.WidenedBy, edge.LeftShift, big, maximized: false);
            check("menutup di tepi kanan mengembalikan lebar dan tempat semula",
                back.Width == 1120 && back.Left == 760,
                $"kembali {back.Width:0} di {back.Left:0}");

            // Seretan dan perubahan ukuran selagi terbuka tidak dibuang.
            var moved = GuideLayout.PlanClose(edge.WindowWidth + 60, edge.WindowLeft - 40,
                edge.WidenedBy, edge.LeftShift, big, maximized: false);
            check("ukuran dan seretan user selagi panduan terbuka ikut terbawa",
                moved.Width == 1180 && moved.Left == 720,
                $"jadi {moved.Width:0} di {moved.Left:0}");

            // Layar kecil, urutan korbannya: panel menyempit dulu, baru
            // dashboard, dan jendelanya tidak pernah keluar area kerja.
            var laptop = GuideLayout.PlanOpen(1120, 80, new Rect(0, 0, 1366, 728), false);
            var small = GuideLayout.PlanOpen(1120, 80, new Rect(0, 0, 1280, 680), false);
            var tiny = GuideLayout.PlanOpen(1120, 0, new Rect(0, 0, 1024, 600), false);
            check("layar kecil: panel menyempit dulu, dashboard sesudahnya, tidak ada yang keluar layar",
                laptop.PanelWidth < GuideLayout.PreferredPanel &&
                laptop.PanelWidth >= GuideLayout.MinimumPanel &&
                laptop.WindowWidth <= 1366 &&
                small.PanelWidth == GuideLayout.MinimumPanel &&
                small.DashboardWidth == 1000 && small.WindowWidth == 1280 &&
                tiny.PanelWidth == GuideLayout.MinimumPanel &&
                tiny.WindowWidth == 1024 && tiny.WindowLeft == 0,
                $"1366: panel {laptop.PanelWidth:0} dashboard {laptop.DashboardWidth:0}; " +
                $"1280: panel {small.PanelWidth:0} dashboard {small.DashboardWidth:0}; " +
                $"1024: panel {tiny.PanelWidth:0} dashboard {tiny.DashboardWidth:0}");

            // Monitor kedua dengan asal bukan nol, dan skala DPI: semua angka
            // DIP, jadi area kerja 150 persen yang sudah dikonversi
            // berperilaku persis sama.
            var second = GuideLayout.PlanOpen(1120, 2600, new Rect(1920, 0, 1280, 680), false);
            check("monitor kedua direncanakan dari area kerjanya sendiri",
                second.WindowLeft >= 1920 && second.WindowLeft + second.WindowWidth <= 3200,
                $"kiri {second.WindowLeft:0}, kanan {second.WindowLeft + second.WindowWidth:0}");

            var maximized = GuideLayout.PlanOpen(1920, 0, big, maximized: true);
            var maximizedClose = GuideLayout.PlanClose(1920, 0, maximized.WidenedBy,
                maximized.LeftShift, big, maximized: true);
            check("maximized: jendela tidak disentuh, dashboard masih jauh di atas minimum",
                maximized.WindowWidth == 1920 && maximized.WidenedBy == 0 &&
                maximized.DashboardWidth >= GuideLayout.DashboardMinimum &&
                maximizedClose.Width == 1920,
                $"panel {maximized.PanelWidth:0}, dashboard {maximized.DashboardWidth:0}");

            check("durasi panduan sekelas animasi lain",
                GuidePanelMotion.DurationMs >= 250 && GuidePanelMotion.DurationMs <= 300,
                $"{GuidePanelMotion.DurationMs:0} ms, halaman {Motion.PageMs:0}, bahasa {Motion.LanguageMs:0}");

            // Teksnya lengkap di kedua bahasa, dan langkahnya tidak
            // kehilangan hal yang membuat orang macet sungguhan.
            var guideKeys = new[] { "GuideButton", "GuideTitle", "GuideSubtitle",
                    "GuideClose", "GuideWindowsNote", "GuideStuckTitle", "GuideStuckBody" }
                .Concat(Enumerable.Range(1, 6).SelectMany(i =>
                    new[] { $"GuideStep{i}Title", $"GuideStep{i}Body" })).ToList();
            check("kunci panduan lengkap dan berisi di kedua bahasa",
                guideKeys.All(k => Loc.Indonesian.TryGetValue(k, out var id) &&
                                   Loc.English.TryGetValue(k, out var en) &&
                                   id.Length > 2 && en.Length > 2 && id != en),
                $"{guideKeys.Count} kunci");
            check("panduan menyebut Percayai/Trust, SmartScreen, UAC, 5 detik, restart, 19 detik, dan Salin laporan/Copy report",
                Loc.Indonesian["GuideStep1Body"].Contains("Percayai") &&
                Loc.English["GuideStep1Body"].Contains("Trust") &&
                Loc.Indonesian["GuideWindowsNote"].Contains("SmartScreen") &&
                Loc.Indonesian["GuideWindowsNote"].Contains("UAC") &&
                Loc.English["GuideWindowsNote"].Contains("Run anyway") &&
                Loc.Indonesian["GuideStep3Body"].Contains("5 detik") &&
                Loc.English["GuideStep3Body"].Contains("5 seconds") &&
                Loc.Indonesian["GuideStep3Body"].Contains("Restart Windows") &&
                Loc.Indonesian["GuideStep4Body"].Contains("19 detik") &&
                Loc.English["GuideStep4Body"].Contains("19 seconds") &&
                Loc.Indonesian["GuideStuckBody"].Contains("Salin laporan") &&
                Loc.English["GuideStuckBody"].Contains("Copy report") &&
                Loc.Indonesian["GuideSubtitle"].Contains("Sekali") &&
                Loc.English["GuideSubtitle"].Contains("Once"));

            // Animasinya sungguhan, di jendela yang tidak ditampilkan.
            ThemeManager.Apply(GlassTheme.Gelap);
            var settings = new Settings
            {
                WindowWidth = 1120, WindowHeight = 780, Language = "id", Theme = "gelap",
            };
            var viewModel = new MainViewModel(settings, demo: true, elevated: true);
            viewModel.LoadDemo("awal");
            var window = new MainWindow(viewModel, settings) { Left = 200, Top = 60 };
            var root = (FrameworkElement)window.Content;
            var guide = window.GuideMotion;
            guide.WorkAreaOverride = big;
            Layout(root, 1120, 780);

            var guideButton = (Button)window.FindName("GuideButton");
            var install = (Button)window.FindName("InstallDriverButton");
            var panel = (FrameworkElement)window.FindName("GuidePanel");
            var content = (FrameworkElement)window.FindName("GuideContent");
            var buttonBox = Bounds(guideButton, root);
            var installBox = Bounds(install, root);
            var rightPanel = Bounds((FrameworkElement)window.FindName("RightPanel"), root);
            check("tombol panduan tepat di bawah tombol driver, di dalam panelnya, dan bisa diklik",
                buttonBox.Top >= installBox.Bottom && buttonBox.Bottom <= rightPanel.Bottom - 8 &&
                guideButton.IsEnabled && guideButton.ActualHeight >= 28 &&
                panel.Visibility == Visibility.Collapsed && guide.PanelColumnWidth == 0,
                $"tombol {buttonBox.Top:0}..{buttonBox.Bottom:0}, panel berakhir {rightPanel.Bottom:0}");

            // Tengah animasi: kolom dan jendela bergerak bersama, jadi
            // dashboard tidak menyusut di frame mana pun, dan isinya
            // menyusul di belakang tirainya.
            guide.Open();
            guide.SeekForDemo(0.5);
            var midColumn = guide.PanelColumnWidth;
            check("tengah membuka: kolom dan jendela bergerak bersama, isi menyusul",
                midColumn > 100 && midColumn < guide.PanelTarget &&
                Math.Abs(window.Width - midColumn - 1120) < 0.5 &&
                content.Opacity > 0 && content.Opacity < 1 &&
                panel.Visibility == Visibility.Visible,
                $"kolom {midColumn:0}, jendela {window.Width:0}, opasitas {content.Opacity:0.00}");
            guide.SeekForDemo(1);
            Layout(root, window.Width, 780);
            var panelBox = Bounds(panel, root);
            var page = Bounds((FrameworkElement)window.FindName("PageScroll"), root);
            var closeBox = Bounds((Button)window.FindName("CloseWindowButton"), root);
            var pillBox = Bounds((FrameworkElement)window.FindName("LanguagePill"), root);
            var guideScroll = (ScrollViewer)window.FindName("GuideScroll");
            check("terbuka: panel setinggi isi jendela di ruang baru, dashboard dan caption di tempatnya",
                guide.IsOpen && !guide.IsAnimating &&
                Math.Abs(page.Width - 1120) < 1 &&
                panelBox.Left >= page.Right - 1 && panelBox.Right <= window.Width - 12 &&
                panelBox.Height > 690 && content.Opacity == 1 &&
                closeBox.Right <= window.Width - 6 && closeBox.Right > window.Width - 20 &&
                pillBox.Right > 1180 && pillBox.Left < closeBox.Left,
                $"dashboard {page.Width:0}, panel {panelBox.Left:0}..{panelBox.Right:0} " +
                $"tinggi {panelBox.Height:0}, jendela {window.Width:0}, " +
                $"tutup {closeBox.Right:0}, gulir panduan {guideScroll.ScrollableHeight:0}");
            check("panduan Indonesia muat tanpa gulir di ukuran normal",
                guideScroll.ScrollableHeight <= 0.5,
                $"gulir {guideScroll.ScrollableHeight:0}, viewport {guideScroll.ViewportHeight:0}");
            check("dashboard tidak bisa diperas di bawah minimumnya selagi panduan terbuka",
                window.MinWidth >= GuideLayout.DashboardMinimum + guide.PanelTarget - 0.5,
                $"MinWidth {window.MinWidth:0}");
            check("ukuran yang disimpan tidak memuat pelebaran panel",
                guide.SettingsWidening == guide.PanelTarget);

            // Bahasa berganti selagi terbuka: teks panel ikut, lebarnya tidak.
            window.SwitchLanguage("en");
            Layout(root, window.Width, 780);
            var title = (TextBlock)window.FindName("GuideTitleEl");
            check("ganti bahasa selagi panduan terbuka mengganti teksnya, bukan lebarnya",
                title.Text == Loc.English["GuideTitle"] &&
                ((TextBlock)window.FindName("GuideStep1TitleEl")).Text ==
                    Loc.English["GuideStep1Title"] &&
                Math.Abs(guide.PanelColumnWidth - guide.PanelTarget) < 0.5 &&
                guideScroll.ScrollableHeight <= 0.5,
                $"{title.Text}, gulir {guideScroll.ScrollableHeight:0}");
            window.SwitchLanguage("id");
            Layout(root, window.Width, 780);

            // Klik cepat beruntun, dibalik dari tengah tiap kali. Dua keadaan
            // akhir yang sama persis adalah janjinya; lebar setengah atau
            // panel ganda tidak boleh pernah tertinggal.
            guide.Close();
            guide.SeekForDemo(0.4);
            guide.Toggle();
            guide.SeekForDemo(0.6);
            guide.Toggle();
            guide.SeekForDemo(0.3);
            guide.Toggle();
            guide.FinishNow();
            check("klik beruntun dari tengah animasi mendarat terbuka penuh, satu panel",
                guide.IsOpen && !guide.IsAnimating &&
                Math.Abs(guide.PanelColumnWidth - guide.PanelTarget) < 0.5 &&
                Math.Abs(window.Width - (1120 + guide.PanelTarget)) < 0.5 &&
                window.Left == 200 && content.Opacity == 1 &&
                panel.Visibility == Visibility.Visible,
                $"kolom {guide.PanelColumnWidth:0}, jendela {window.Width:0} di {window.Left:0}");
            guide.Toggle();
            guide.SeekForDemo(0.5);
            guide.Toggle();
            guide.SeekForDemo(0.5);
            guide.Toggle();
            guide.FinishNow();
            check("dan mendarat tertutup persis di ukuran dan tempat semula",
                !guide.IsOpen && !guide.IsAnimating && guide.PanelColumnWidth == 0 &&
                window.Width == 1120 && window.Left == 200 &&
                panel.Visibility == Visibility.Collapsed &&
                window.MinWidth == GuideLayout.DashboardMinimum &&
                guide.SettingsWidening == 0,
                $"jendela {window.Width:0} di {window.Left:0}");

            // Reduced motion: seketika dua arahnya, tanpa keadaan tengah.
            Motion.ReducedOverride = true;
            try
            {
                guide.Open();
                var openNow = guide.IsOpen && !guide.IsAnimating &&
                    Math.Abs(guide.PanelColumnWidth - guide.PanelTarget) < 0.5 &&
                    content.Opacity == 1;
                guide.Close();
                check("reduced motion: panduan membuka dan menutup seketika",
                    openNow && !guide.IsOpen && !guide.IsAnimating &&
                    guide.PanelColumnWidth == 0 && window.Width == 1120);
            }
            finally { Motion.ReducedOverride = null; }

            // Kotak log yang diminta user dibesarkan 2026-12-21: dari 68
            // (dua-tiga baris, sering satu-dua kalau barisnya membungkus)
            // jadi 100. Yang dijaga di sini dua-duanya, tingginya dan
            // berapa baris utuh yang benar-benar muat, supaya penghematan
            // ruang berikutnya tidak diam-diam mengambilnya kembali.
            Layout(root, 1120, 780);
            var logList = (ListBox)window.FindName("LogList");
            var firstLog = logList.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            var lineHeight = firstLog?.ActualHeight ?? 0;
            check("kotak log menampung paling sedikit empat baris utuh di ukuran normal",
                logList.ActualHeight >= 100 && lineHeight > 0 &&
                logList.ActualHeight / lineHeight >= 4 &&
                ((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight <= 0.5,
                $"log {logList.ActualHeight:0}, baris {lineHeight:0.0}, muat {logList.ActualHeight / Math.Max(1, lineHeight):0.0} baris");

            // Jendela pendek: langkahnya yang bergulir, kepalanya tetap.
            guide.Open(animate: false);
            Layout(root, window.Width, 620);
            check("jendela pendek: langkah panduan bergulir, tombol tutupnya tetap terlihat",
                guideScroll.ScrollableHeight > 0 &&
                Bounds((Button)window.FindName("GuideCloseButton"), root).Top < 140,
                $"gulir {guideScroll.ScrollableHeight:0}");
            guide.Close(animate: false);
            window.Close();
        }
        catch (Exception ex)
        {
            check("panel panduan terukur", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static double Contrast(Color a, Color b)
    {
        var (high, low) = Luminance(a) > Luminance(b)
            ? (Luminance(a), Luminance(b))
            : (Luminance(b), Luminance(a));
        return (high + 0.05) / (low + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
}
