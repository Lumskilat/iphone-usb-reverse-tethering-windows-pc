using System.Globalization;

namespace UsbShare.Core;

/// <summary>Satu titik grafik: byte per detik ke iPhone dan dari iPhone.</summary>
public readonly struct StatsPoint
{
    public StatsPoint(double downloadRate, double uploadRate)
    {
        DownloadRate = downloadRate;
        UploadRate = uploadRate;
    }

    public double DownloadRate { get; }
    public double UploadRate { get; }
}

/// <summary>
/// Mengubah counter byte adapter jadi kecepatan, total, dan riwayat grafik.
///
/// Arahnya yang paling gampang tertukar, jadi ditulis sekali di sini dan
/// tidak pernah ditebak lagi di UI: dari sudut pandang PC, byte yang
/// DIKIRIM adapter NCM adalah byte yang DIUNDUH iPhone, dan byte yang
/// DITERIMA adapter adalah unggahan iPhone. Label di layar memakai sudut
/// pandang iPhone, karena itu perangkat yang sedang dipedulikan user.
///
/// Counter Windows tidak bisa dipercaya begitu saja. Adapter yang lahir
/// ulang sesudah reset iOS mulai lagi dari nol, dan GUID-nya bisa berganti.
/// Keduanya ditangani dengan garis dasar baru dan delta nol untuk sampel
/// itu: total sesi tetap bertambah dari akumulasi delta, tidak pernah
/// negatif, dan tidak pernah ada lonjakan palsu sebesar seluruh riwayat
/// adapter lama.
/// </summary>
public sealed class StatsTracker
{
    public const int HistoryLength = 120;

    private readonly List<StatsPoint> _history = new();
    private string? _adapterId;
    private long _lastSent;
    private long _lastReceived;
    private DateTimeOffset? _lastTime;

    public double DownloadRate { get; private set; }
    public double UploadRate { get; private set; }
    public double PeakDownloadRate { get; private set; }
    public double PeakUploadRate { get; private set; }
    public long DownloadTotal { get; private set; }
    public long UploadTotal { get; private set; }
    public IReadOnlyList<StatsPoint> History => _history;

    /// <summary>
    /// Satu sampel counter. <paramref name="adapterId"/> GUID atau nama
    /// adapter; perubahan nilai ini berarti adapter-nya benda yang lain.
    /// </summary>
    public void Sample(string? adapterId, long sentBytes, long receivedBytes, DateTimeOffset now)
    {
        if (_lastTime is null || !string.Equals(_adapterId, adapterId, StringComparison.OrdinalIgnoreCase))
        {
            Rebaseline(adapterId, sentBytes, receivedBytes, now);
            return;
        }

        var seconds = (now - _lastTime.Value).TotalSeconds;
        if (seconds < 0.2) return; // dua sampel berimpitan hanya membuat derau

        // Satu counter yang mundur sudah cukup: adapter-nya direset, dan
        // counter satunya tidak bisa dipercaya juga.
        if (sentBytes < _lastSent || receivedBytes < _lastReceived)
        {
            Rebaseline(adapterId, sentBytes, receivedBytes, now);
            return;
        }

        var downloaded = sentBytes - _lastSent;       // PC mengirim, iPhone mengunduh
        var uploaded = receivedBytes - _lastReceived; // PC menerima, iPhone mengunggah
        _lastSent = sentBytes;
        _lastReceived = receivedBytes;
        _lastTime = now;

        DownloadTotal += downloaded;
        UploadTotal += uploaded;
        DownloadRate = downloaded / seconds;
        UploadRate = uploaded / seconds;
        if (DownloadRate > PeakDownloadRate) PeakDownloadRate = DownloadRate;
        if (UploadRate > PeakUploadRate) PeakUploadRate = UploadRate;
        Push(new StatsPoint(DownloadRate, UploadRate));
    }

    /// <summary>
    /// Adapter tidak ketemu pada detik ini. Kecepatan turun ke nol supaya
    /// grafik jujur, tapi garis dasar dibuang: adapter yang kembali nanti
    /// hampir pasti counter-nya sudah mulai lagi.
    /// </summary>
    public void SampleMissing(DateTimeOffset now)
    {
        _lastTime = null;
        _adapterId = null;
        DownloadRate = 0;
        UploadRate = 0;
        Push(new StatsPoint(0, 0));
    }

    public void Reset()
    {
        _history.Clear();
        _adapterId = null;
        _lastTime = null;
        DownloadRate = 0;
        UploadRate = 0;
        PeakDownloadRate = 0;
        PeakUploadRate = 0;
        DownloadTotal = 0;
        UploadTotal = 0;
    }

    private void Rebaseline(string? adapterId, long sentBytes, long receivedBytes, DateTimeOffset now)
    {
        _adapterId = adapterId;
        _lastSent = sentBytes;
        _lastReceived = receivedBytes;
        _lastTime = now;
        DownloadRate = 0;
        UploadRate = 0;
        Push(new StatsPoint(0, 0));
    }

    private void Push(StatsPoint point)
    {
        _history.Add(point);
        while (_history.Count > HistoryLength) _history.RemoveAt(0);
    }
}

/// <summary>Pemformatan angka yang dipakai UI, grafik, dan laporan diagnostik.</summary>
public static class Format
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string Bytes(double value)
    {
        if (value < 0 || double.IsNaN(value)) value = 0;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        var text = unit == 0 || value >= 100
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.0", CultureInfo.InvariantCulture);
        return text + " " + Units[unit];
    }

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    /// <summary>Durasi sesi: 04:12 untuk menit, 1:04:12 begitu lewat sejam.</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}",
                (int)span.TotalHours, span.Minutes, span.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}",
                span.Minutes, span.Seconds);
    }
}
