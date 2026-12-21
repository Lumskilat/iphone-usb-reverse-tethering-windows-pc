using System.IO;

namespace UsbShareSetup;

/// <summary>
/// Log pemasangan. Mode senyap tidak punya kotak pesan sama sekali, jadi log
/// inilah satu-satunya yang bicara saat ada yang gagal, dan dia harus cukup
/// rinci untuk menjawab "berhenti di mana" tanpa menebak.
/// </summary>
public sealed class Log
{
    private readonly object _gate = new();
    private readonly string? _path;
    public List<string> Lines { get; } = new();
    public string? Path => _path;

    public Log(string? path)
    {
        _path = path;
        if (path is null) return;
        try
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (dir is not null) Directory.CreateDirectory(dir);
            File.AppendAllText(path,
                $"{Environment.NewLine}=== USB Share Setup {DateTime.Now:yyyy-MM-dd HH:mm:ss} " +
                $"pid {Environment.ProcessId} ==={Environment.NewLine}");
        }
        catch
        {
            _path = null; // log yang tidak bisa ditulis tidak boleh menggagalkan pemasangan
        }
    }

    public void Write(string line)
    {
        lock (_gate)
        {
            Lines.Add(line);
            if (_path is null) return;
            try { File.AppendAllText(_path, $"{DateTime.Now:HH:mm:ss}  {line}{Environment.NewLine}"); }
            catch { /* lihat di atas */ }
        }
    }
}
