namespace UsbShare.Core;

/// <summary>Keadaan sesi berbagi internet, seperti yang dilihat user.</summary>
public enum SessionState
{
    Idle,           // belum dimulai
    WaitingPhone,   // sesi aktif, iPhone belum tercolok
    Connecting,     // urutan pertama sedang jalan atau menunggu bukti
    Connected,      // jalur utuh
    SuspectDrop,    // sampel buruk, tapi belum cukup untuk bilang putus
    Recovering,     // pemulihan sedang jalan atau menunggu bukti
    Backoff,        // pemulihan gagal, menunggu jeda sebelum mencoba lagi
    Problem,        // gagal berulang atau sumber internet hilang; tetap mencoba
}

/// <summary>Sebab putusnya jalur. Sebab yang menentukan obatnya, jadi
/// sebab tidak boleh disatukan jadi "terputus" saja.</summary>
public enum DropCause
{
    None,
    PhoneUnplugged,            // iPhone memang tidak ada di bus USB
    AdapterVanished,           // iPhone ada, adapter NCM hilang: reset iOS
    AdapterIdentityChanged,    // adapter muncul lagi dengan GUID/nama lain
    AdapterDown,               // adapter ada tapi tidak Up
    IcsLost,                   // adapter sehat, hanya ICS yang lepas
    UplinkLost,                // PC sendiri kehilangan internet
    LeaseLost,                 // jalur utuh tapi iPhone lama tidak dapat DHCP
}

/// <summary>Apa yang harus dijalankan orkestrator sesudah keputusan ini.</summary>
public enum WatchdogAction
{
    None,
    RunFullOn,    // engine: on -NoWait (urutan penuh mode switch)
    RunIcsOnly,   // engine: ics (pasang ulang ICS saja)
}

/// <summary>
/// Satu entri log yang dihasilkan mesin. Isinya kunci bahasa, bukan kalimat
/// jadi, supaya mesin ini tetap murni dan log ikut bahasa yang dipilih user.
/// Argumen "@@CAUSE@@" diganti orkestrator dengan nama sebab yang terlokalkan.
/// </summary>
public sealed class WatchdogNote
{
    public const string CauseToken = "@@CAUSE@@";

    public WatchdogNote(string level, string key, DropCause cause = DropCause.None,
        params string[] args)
    {
        Level = level;
        Key = key;
        Cause = cause;
        Args = args;
    }

    public string Level { get; }
    public string Key { get; }
    public DropCause Cause { get; }
    public string[] Args { get; }
}

public sealed class WatchdogDecision
{
    public WatchdogAction Action { get; set; } = WatchdogAction.None;
    public List<WatchdogNote> Notes { get; } = new();
}

/// <summary>
/// Otak sesi: menerima potret probe dan waktu, mengembalikan keputusan.
/// Tanpa UI, tanpa proses, tanpa jam sendiri, jadi seluruh perilakunya bisa
/// disimulasikan di self-test dengan waktu buatan.
///
/// Bug yang jadi alasan file ini ada: engine lama menyatakan putus pada satu
/// sampel gagal, lalu mematikan ICS dan menunggu iPhone dicabut sungguhan.
/// Satu probe yang kebetulan lambat atau adapter yang berkedip sesaat sudah
/// cukup untuk mematikan sesi yang sebenarnya sehat, dan user harus mencabut
/// kabel untuk menghidupkannya lagi. Aturan di sini kebalikannya:
///
/// 1. Putus harus dibuktikan berulang. Tiga sampel buruk berturut-turut DAN
///    sekurang-kurangnya delapan detik sejak sampel buruk pertama. Dengan
///    probe tiap tiga detik, itu berarti kira-kira sembilan detik gangguan
///    nyata sebelum apa pun disentuh. Satu sampel baik membatalkan semuanya.
/// 2. Sebab menentukan obat. ICS yang lepas tidak perlu mode switch ulang,
///    adapter yang berganti GUID cukup dipasangi ICS lagi, dan PC yang
///    kehilangan Wi-Fi tidak akan sembuh dengan mengutak-atik iPhone.
/// 3. Kegagalan membuat jeda, bukan penyerahan. 5, 10, 20, 40, lalu 60 detik
///    dan berhenti naik di situ. Selama iPhone tercolok, mesin ini tetap
///    mencoba; keadaan Problem hanya soal bagaimana itu ditampilkan.
///
/// Mesin ini tidak pernah mematikan ICS dan tidak pernah menunggu cabutan.
/// Satu-satunya jalan keluar dari sesi adalah user menekan Berhenti.
/// </summary>
public sealed class WatchdogMachine
{
    /// <summary>Sampel buruk berturut-turut yang dituntut sebelum putus diakui.</summary>
    public const int GraceSamples = 3;

    /// <summary>Umur minimum gangguan sebelum putus diakui.</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromSeconds(8);

    /// <summary>Berapa lama iPhone boleh tidak punya lease DHCP.</summary>
    public static readonly TimeSpan LeasePatience = TimeSpan.FromSeconds(90);

    /// <summary>Batas menunggu bukti sesudah engine bilang berhasil.</summary>
    public static readonly TimeSpan ConfirmPatience = TimeSpan.FromSeconds(30);

    /// <summary>Jeda antar percobaan, detik. Yang terakhir berulang selamanya.</summary>
    public static readonly int[] BackoffSeconds = { 5, 10, 20, 40, 60 };

    /// <summary>Gagal sebanyak ini mengubah tampilan jadi Problem. Usahanya tidak berhenti.</summary>
    public const int ProblemAfterFailures = 5;

    private bool _operationRunning;
    private bool _operationWasRecovery;
    private DateTimeOffset? _confirmDeadline;
    private DateTimeOffset? _leaseMissingSince;
    private string? _baselineGuid;
    private string? _baselineName;
    private bool _uplinkWasGone;

    public SessionState State { get; private set; } = SessionState.Idle;
    public DropCause Cause { get; private set; } = DropCause.None;
    public bool AutoReconnect { get; set; } = true;
    public int ReconnectCount { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    public int BadSamples { get; private set; }
    public DateTimeOffset? SuspectSince { get; private set; }
    public DateTimeOffset? RetryAt { get; private set; }

    public bool SessionActive => State != SessionState.Idle;
    public bool OperationRunning => _operationRunning;

    public WatchdogDecision Start(DateTimeOffset now)
    {
        var decision = new WatchdogDecision();
        State = SessionState.WaitingPhone;
        Cause = DropCause.None;
        ReconnectCount = 0;
        ConsecutiveFailures = 0;
        ClearSuspicion();
        ClearBaseline();
        _operationRunning = false;
        _operationWasRecovery = false;
        _confirmDeadline = null;
        _leaseMissingSince = null;
        _uplinkWasGone = false;
        RetryAt = null;
        decision.Notes.Add(new WatchdogNote("STEP", "NoteStarted"));
        return decision;
    }

    public void Stop()
    {
        State = SessionState.Idle;
        Cause = DropCause.None;
        ClearSuspicion();
        ClearBaseline();
        _operationRunning = false;
        _confirmDeadline = null;
        _leaseMissingSince = null;
        RetryAt = null;
    }

    /// <summary>
    /// Satu putaran pengamatan. Dipanggil tiap probe selesai, dan tidak
    /// pernah saat operasi engine sedang jalan (orkestrator melewati probe
    /// selama itu), tapi mesin ini tetap menjaganya sendiri.
    /// </summary>
    public WatchdogDecision Step(Probe probe, DateTimeOffset now)
    {
        var decision = new WatchdogDecision();
        if (State == SessionState.Idle || _operationRunning) return decision;

        TrackLease(probe, now);

        switch (State)
        {
            case SessionState.WaitingPhone:
                StepWaitingPhone(probe, now, decision);
                break;
            case SessionState.Connecting:
            case SessionState.Recovering:
                StepConfirming(probe, now, decision);
                break;
            case SessionState.Connected:
            case SessionState.SuspectDrop:
                StepConnected(probe, now, decision);
                break;
            case SessionState.Backoff:
            case SessionState.Problem:
                StepWaitingToRetry(probe, now, decision);
                break;
        }
        return decision;
    }

    /// <summary>
    /// Engine selesai. Berhasil menurut engine belum berarti terhubung:
    /// mesin menunggu probe berikutnya membuktikannya, karena adapter yang
    /// baru lahir kadang langsung hilang lagi oleh reset iOS yang kedua.
    /// </summary>
    public WatchdogDecision NotifyOperationResult(bool success, DateTimeOffset now)
    {
        var decision = new WatchdogDecision();
        _operationRunning = false;
        if (!SessionActive) return decision;

        if (success)
        {
            _confirmDeadline = now + ConfirmPatience;
            return decision;
        }

        RegisterFailure(now, decision, "NoteOperationFailed");
        return decision;
    }

    /// <summary>
    /// Windows menahan perangkatnya menunggu restart. Ini satu-satunya
    /// kegagalan yang menghentikan sesi sendiri: backoff 5 sampai 60 detik
    /// hanya mengulang urutan yang pasti ditolak, karena tumpukan driver
    /// barunya tidak akan aktif sebelum Windows direstart (atau statusnya
    /// bersih sesudah cabut-colok fisik). Keadaan kembali Idle, jadi Mulai
    /// berikutnya adalah keputusan user, bukan tebakan watchdog.
    /// </summary>
    public WatchdogDecision NotifyRebootRequired()
    {
        var decision = new WatchdogDecision();
        _operationRunning = false;
        if (!SessionActive) return decision;
        Stop();
        decision.Notes.Add(new WatchdogNote("WARN", "NoteRebootSessionStopped"));
        return decision;
    }

    // --- Langkah per keadaan -------------------------------------------------

    private void StepWaitingPhone(Probe probe, DateTimeOffset now, WatchdogDecision decision)
    {
        if (!probe.Phone.Present) return;

        decision.Notes.Add(new WatchdogNote("INFO", "NotePhoneAppeared",
            DropCause.None, probe.Phone.Name ?? "iPhone"));

        if (probe.CoreHealthy)
        {
            // Sesi sebelumnya (atau engine konsol) sudah meninggalkan jalur
            // yang sehat. Mengadopsinya lebih baik daripada membongkarnya.
            EnterConnected(probe, now, decision, recovery: false);
            return;
        }

        // "on" yang memutuskan sendiri apakah perlu urutan penuh atau cukup
        // ICS, karena engine yang tahu keadaan mode switch-nya.
        BeginOperation(WatchdogAction.RunFullOn, recovery: false, decision);
        decision.Notes.Add(new WatchdogNote("STEP", "NoteConnectingFull"));
    }

    private void StepConfirming(Probe probe, DateTimeOffset now, WatchdogDecision decision)
    {
        if (probe.CoreHealthy)
        {
            EnterConnected(probe, now, decision, _operationWasRecovery);
            return;
        }

        if (_confirmDeadline is { } deadline && now < deadline)
            return; // adapter dan DHCP masih boleh menyusul

        _confirmDeadline = null;
        if (!probe.Phone.Present)
        {
            // Dicabut di tengah urutan. Itu bukan kegagalan, jadi tidak
            // dihukum backoff; sesi cukup menunggu iPhone kembali.
            GoWaitForPhone(decision, "NotePhoneUnplugged");
            return;
        }

        Cause = Classify(probe, now);
        RegisterFailure(now, decision, "NoteConfirmTimeout");
    }

    private void StepConnected(Probe probe, DateTimeOffset now, WatchdogDecision decision)
    {
        var fault = Classify(probe, now);
        if (fault == DropCause.None)
        {
            if (State == SessionState.SuspectDrop)
            {
                // Inilah kasus yang dulu mematikan sesi. Sekarang dia hanya
                // jadi satu baris log.
                decision.Notes.Add(new WatchdogNote("OK", "NoteBlip", Cause,
                    BadSamples.ToString()));
            }
            State = SessionState.Connected;
            Cause = DropCause.None;
            ClearSuspicion();
            AdoptIdentityIfHealthy(probe, decision);
            return;
        }

        if (State == SessionState.Connected)
        {
            State = SessionState.SuspectDrop;
            SuspectSince = now;
            BadSamples = 1;
            Cause = fault;
            decision.Notes.Add(new WatchdogNote("WARN", "NoteSuspectDrop", fault,
                WatchdogNote.CauseToken));
            return;
        }

        BadSamples++;
        Cause = fault; // sebab terbaru yang paling bisa dipercaya
        var longEnough = SuspectSince is { } since && now - since >= GracePeriod;
        if (BadSamples < GraceSamples || !longEnough) return;

        ClearSuspicion();
        decision.Notes.Add(new WatchdogNote("ERR", "NoteDropConfirmed", fault,
            WatchdogNote.CauseToken));
        HandleConfirmedDrop(probe, now, fault, decision);
    }

    private void HandleConfirmedDrop(Probe probe, DateTimeOffset now, DropCause fault,
        WatchdogDecision decision)
    {
        Cause = fault;

        if (fault == DropCause.PhoneUnplugged)
        {
            // Kabel memang dicabut. ICS sengaja dibiarkan: engine memasangnya
            // ulang ke adapter yang benar saat iPhone kembali, dan mematikan
            // ICS di sini persis bug lama yang sedang diperbaiki.
            GoWaitForPhone(decision, "NotePhoneUnplugged");
            return;
        }

        if (!AutoReconnect)
        {
            State = SessionState.Problem;
            RetryAt = null;
            decision.Notes.Add(new WatchdogNote("WARN", "NoteAutoReconnectOff"));
            return;
        }

        if (fault == DropCause.UplinkLost)
        {
            // PC-nya yang kehilangan internet. Mengutak-atik iPhone tidak
            // akan menolong, jadi mesin menunggu dan memeriksa tiap probe.
            State = SessionState.Problem;
            RetryAt = null;
            _uplinkWasGone = true;
            decision.Notes.Add(new WatchdogNote("WARN", "NoteUplinkGone"));
            return;
        }

        BeginRecovery(probe, fault, decision);
    }

    private void StepWaitingToRetry(Probe probe, DateTimeOffset now, WatchdogDecision decision)
    {
        if (!probe.Phone.Present)
        {
            GoWaitForPhone(decision, "NotePhoneUnplugged");
            return;
        }

        if (probe.CoreHealthy)
        {
            // Windows atau iOS membereskan dirinya sendiri. Ambil saja.
            EnterConnected(probe, now, decision, recovery: true);
            return;
        }

        if (!AutoReconnect) return; // user yang meminta berhenti mencoba

        if (Cause == DropCause.UplinkLost)
        {
            if (string.IsNullOrWhiteSpace(probe.Uplink)) return;
            if (_uplinkWasGone)
            {
                _uplinkWasGone = false;
                decision.Notes.Add(new WatchdogNote("OK", "NoteUplinkBack",
                    DropCause.None, probe.Uplink ?? ""));
            }
            // ICS hampir selalu perlu dipasang ulang ke sumber yang baru.
            BeginRecovery(probe, Classify(probe, now), decision);
            return;
        }

        if (RetryAt is { } retryAt && now < retryAt) return;

        decision.Notes.Add(new WatchdogNote("STEP", "NoteRetryNow", Cause,
            (ConsecutiveFailures + 1).ToString()));
        // Sebab dinilai ulang dari potret terbaru, bukan dari ingatan:
        // adapter yang tadi hilang bisa saja sudah kembali tanpa ICS.
        BeginRecovery(probe, Classify(probe, now), decision);
    }

    // --- Klasifikasi dan peralihan -------------------------------------------

    /// <summary>
    /// Menentukan apa yang salah pada satu potret, atau None kalau jalur
    /// utuh. Urutannya dari yang paling mendasar: tidak ada gunanya menilai
    /// ICS kalau iPhone-nya sendiri tidak ada.
    /// </summary>
    public DropCause Classify(Probe probe, DateTimeOffset now)
    {
        if (!probe.Phone.Present) return DropCause.PhoneUnplugged;
        if (!probe.Adapter.Present) return DropCause.AdapterVanished;

        var identityChanged = IdentityChanged(probe.Adapter);
        if (!probe.Adapter.IsUp)
            return identityChanged ? DropCause.AdapterIdentityChanged : DropCause.AdapterDown;

        if (string.IsNullOrWhiteSpace(probe.Uplink)) return DropCause.UplinkLost;

        if (!probe.Ics.AttachedTo(probe.Adapter))
            return identityChanged ? DropCause.AdapterIdentityChanged : DropCause.IcsLost;

        if (probe.Lease is null && _leaseMissingSince is { } since && now - since >= LeasePatience)
            return DropCause.LeaseLost;

        return DropCause.None;
    }

    /// <summary>Obat untuk tiap sebab. Urutan penuh hanya kalau adapter-nya
    /// sendiri yang tidak beres; sisanya cukup ICS.</summary>
    public static WatchdogAction RemedyFor(DropCause cause, Probe probe) => cause switch
    {
        DropCause.AdapterVanished => WatchdogAction.RunFullOn,
        DropCause.AdapterDown => WatchdogAction.RunFullOn,
        DropCause.AdapterIdentityChanged =>
            probe.Adapter.IsUp ? WatchdogAction.RunIcsOnly : WatchdogAction.RunFullOn,
        DropCause.IcsLost => WatchdogAction.RunIcsOnly,
        DropCause.LeaseLost => WatchdogAction.RunIcsOnly,
        DropCause.UplinkLost => WatchdogAction.RunIcsOnly,
        _ => WatchdogAction.RunFullOn,
    };

    private void BeginRecovery(Probe probe, DropCause fault, WatchdogDecision decision)
    {
        if (fault != DropCause.None) Cause = fault;
        var action = RemedyFor(Cause, probe);
        BeginOperation(action, recovery: true, decision);
        decision.Notes.Add(new WatchdogNote("STEP",
            action == WatchdogAction.RunFullOn ? "NoteRecoverFull" : "NoteRecoverIcs", Cause));
    }

    private void BeginOperation(WatchdogAction action, bool recovery, WatchdogDecision decision)
    {
        _operationRunning = true;
        _operationWasRecovery = recovery;
        _confirmDeadline = null;
        RetryAt = null;
        State = recovery ? SessionState.Recovering : SessionState.Connecting;
        decision.Action = action;
    }

    private void EnterConnected(Probe probe, DateTimeOffset now, WatchdogDecision decision,
        bool recovery)
    {
        State = SessionState.Connected;
        Cause = DropCause.None;
        ConsecutiveFailures = 0;
        RetryAt = null;
        _confirmDeadline = null;
        _uplinkWasGone = false;
        ClearSuspicion();
        _baselineGuid = probe.Adapter.NormalizedGuid;
        _baselineName = probe.Adapter.Name;
        if (probe.Lease is not null) _leaseMissingSince = null;

        if (recovery)
        {
            ReconnectCount++;
            decision.Notes.Add(new WatchdogNote("OK", "NoteReconnected", DropCause.None,
                ReconnectCount.ToString()));
        }
        else
        {
            decision.Notes.Add(new WatchdogNote("OK", "NoteConnected", DropCause.None,
                probe.Adapter.Name ?? "USB", probe.Lease?.Ip ?? "-"));
        }
    }

    private void GoWaitForPhone(WatchdogDecision decision, string noteKey)
    {
        State = SessionState.WaitingPhone;
        Cause = DropCause.None;
        ConsecutiveFailures = 0;
        RetryAt = null;
        _confirmDeadline = null;
        _leaseMissingSince = null;
        ClearSuspicion();
        ClearBaseline();
        decision.Notes.Add(new WatchdogNote("WARN", noteKey));
    }

    private void RegisterFailure(DateTimeOffset now, WatchdogDecision decision, string noteKey)
    {
        ConsecutiveFailures++;
        var index = Math.Min(ConsecutiveFailures - 1, BackoffSeconds.Length - 1);
        var delay = BackoffSeconds[index];
        RetryAt = now.AddSeconds(delay);
        State = ConsecutiveFailures >= ProblemAfterFailures
            ? SessionState.Problem
            : SessionState.Backoff;
        decision.Notes.Add(new WatchdogNote("ERR", noteKey, Cause, delay.ToString()));
        if (State == SessionState.Problem)
            decision.Notes.Add(new WatchdogNote("WARN", "NoteProblemStillTrying"));
    }

    private bool IdentityChanged(AdapterInfo adapter)
    {
        if (_baselineGuid is not null && adapter.NormalizedGuid is { } guid)
            return !string.Equals(_baselineGuid, guid, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(_baselineName) && !string.IsNullOrWhiteSpace(adapter.Name))
            return !string.Equals(_baselineName, adapter.Name, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>
    /// Adapter berganti identitas tapi jalur ternyata utuh (ICS ikut pindah
    /// atau Windows memperbaikinya). Itu bukan gangguan, jadi garis dasarnya
    /// saja yang diperbarui, dengan satu baris log supaya bisa dilacak.
    /// </summary>
    private void AdoptIdentityIfHealthy(Probe probe, WatchdogDecision decision)
    {
        if (!probe.Adapter.Present || !IdentityChanged(probe.Adapter)) return;
        _baselineGuid = probe.Adapter.NormalizedGuid;
        _baselineName = probe.Adapter.Name;
        decision.Notes.Add(new WatchdogNote("INFO", "NoteAdapterAdopted", DropCause.None,
            probe.Adapter.Name ?? "USB"));
    }

    private void TrackLease(Probe probe, DateTimeOffset now)
    {
        if (probe.Lease is not null || !probe.Phone.Present || !probe.Adapter.IsUp)
        {
            // Adapter yang hilang menghapus jamnya juga. Kalau tidak, sesi
            // yang baru pulih langsung dituduh kehilangan lease padahal
            // iPhone belum sempat meminta DHCP.
            _leaseMissingSince = null;
            return;
        }
        _leaseMissingSince ??= now;
    }

    private void ClearSuspicion()
    {
        BadSamples = 0;
        SuspectSince = null;
    }

    private void ClearBaseline()
    {
        _baselineGuid = null;
        _baselineName = null;
    }
}
