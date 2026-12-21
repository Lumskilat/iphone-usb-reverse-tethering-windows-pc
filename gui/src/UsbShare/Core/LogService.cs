using System.Globalization;
using System.IO;
using System.Text;

namespace UsbShare.Core;

/// <summary>Satu baris log seperti yang tampil di layar dan di file.</summary>
public sealed class LogEntry
{
    public LogEntry(DateTimeOffset time, string level, string message)
    {
        Time = time;
        Level = level;
        Message = message;
    }

    public DateTimeOffset Time { get; }
    public string Level { get; }
    public string Message { get; }

    public string TimeText => Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string Line => string.Format(CultureInfo.InvariantCulture,
        "{0:yyyy-MM-dd HH:mm:ss} [{1,-4}] {2}", Time, Level, Message);
}

/// <summary>
/// File log per hari di %LOCALAPPDATA%\UsbShare\logs, disimpan 14 hari.
///
/// Per hari, bukan per ukuran, karena pertanyaan yang sebenarnya diajukan
/// orang adalah "kemarin waktu di pesawat itu kenapa", dan nama file bertanggal
/// menjawabnya tanpa membuka apa pun. Empat belas file log teks itu kecil;
/// yang tidak boleh terjadi adalah folder yang tumbuh selamanya.
///
/// Penulisan file tidak pernah melempar ke pemanggil. Log yang gagal ditulis
/// adalah gangguan; sesi yang mati karena log-nya adalah bug.
/// </summary>
public sealed class LogService
{
    public const int KeepDays = 14;

    private readonly object _gate = new();
    private readonly string? _directory;

    /// <param name="directory">Null untuk mematikan penulisan file (demo dan tes).</param>
    public LogService(string? directory)
    {
        _directory = directory;
        if (_directory is not null) Rotate();
    }

    public void Write(LogEntry entry)
    {
        if (_directory is null) return;
        try
        {
            var path = Path.Combine(_directory, string.Format(CultureInfo.InvariantCulture,
                "usbshare-{0:yyyy-MM-dd}.log", entry.Time));
            lock (_gate)
            {
                File.AppendAllText(path, entry.Line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // Disk penuh atau folder dikunci. Layar tetap punya log-nya.
        }
    }

    private void Rotate()
    {
        try
        {
            var cutoff = DateTime.Now.Date.AddDays(-KeepDays);
            foreach (var file in Directory.GetFiles(_directory!, "usbshare-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // Rotasi gagal bukan alasan aplikasi tidak terbuka.
        }
    }
}
