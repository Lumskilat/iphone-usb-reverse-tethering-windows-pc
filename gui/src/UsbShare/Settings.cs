using System.IO;
using System.Text.Json;

namespace UsbShare;

/// <summary>
/// Pengaturan sebagai JSON di %LOCALAPPDATA%\UsbShare. Bukan
/// Properties.Settings bawaan .NET, yang foldernya berversi dan berubah
/// tiap rilis sehingga pilihan bahasa user hilang saat update.
/// </summary>
public sealed class Settings
{
    public double WindowWidth { get; set; } = 1120;
    public double WindowHeight { get; set; } = 780;
    public bool Maximized { get; set; }

    /// <summary>"gelap" atau "terang". Null berarti ikuti Windows.</summary>
    public string? Theme { get; set; }

    /// <summary>"id" atau "en". Indonesia yang jadi awal.</summary>
    public string Language { get; set; } = "id";

    public bool AutoReconnect { get; set; } = true;
    public bool AutoStart { get; set; }
    public bool LogExpanded { get; set; } = true;
    public bool LogAutoScroll { get; set; } = true;

    /// <summary>Cek update otomatis sekali sehari. Bisa dimatikan;
    /// tombol Periksa update tetap jalan manual.</summary>
    public bool AutoUpdateCheck { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(
                    File.ReadAllText(AppPaths.SettingsFile));
                if (loaded is not null) return loaded;
            }
        }
        catch
        {
            // File rusak tidak boleh mencegah aplikasi terbuka.
        }
        return new Settings();
    }

    /// <summary>
    /// Pengaturan demo, screenshot, dan self-test. Save tidak melakukan apa
    /// pun untuk yang ini, karena jendela demo yang ditutup tidak boleh
    /// menulis bahasa atau ukurannya ke pengaturan user sungguhan. Dulu
    /// tepat itu yang terjadi: OnClosing tidak tahu dia demo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Transient { get; set; }

    public void Save()
    {
        if (Transient) return;
        try
        {
            File.WriteAllText(AppPaths.SettingsFile,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Gagal menyimpan pengaturan bukan masalah yang perlu dilaporkan.
        }
    }
}
