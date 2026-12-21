using System.IO;

namespace UsbShare;

/// <summary>
/// Di mana file aplikasi tinggal. Data tidak boleh di samping .exe: folder
/// project-nya milik engine, bisa ada di tempat read-only, dan log yang
/// menumpuk di repo orang adalah hadiah yang tidak diminta siapa pun.
/// </summary>
public static class AppPaths
{
    public const string AppName = "UsbShare";
    public const string Version = "1.5.1";

    public static string DataDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogDirectory
    {
        get
        {
            var dir = Path.Combine(DataDirectory, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
}

