namespace UsbShareSetup;

/// <summary>
/// Argumen baris perintah setup dan uninstaller.
///
/// Nama flag senyapnya sengaja meniru Inno Setup (/VERYSILENT, /SILENT,
/// /SUPPRESSMSGBOXES, /DIR=, /TASKS=, /REMOVEDRIVER=1) karena README paket
/// sudah menjanjikan /REMOVEDRIVER=1 kepada pembaca dan kebiasaan orang yang
/// memasang lewat script tidak perlu diajari ulang hanya karena wizard-nya
/// ganti kulit. /S dan bentuk -- juga diterima.
///
/// Yang didukung, persis:
///
///   Pasang senyap
///     USBShare-Setup.exe /VERYSILENT [/DIR="C:\Program Files\USB Share"]
///                        [/TASKS=desktopicon] [/STARTMENU=0] [/DESKTOPICON=1]
///                        [/LANG=id|en] [/LOG="C:\temp\setup.log"]
///   Copot senyap (ini yang ditulis ke QuietUninstallString)
///     USBShare-Uninstall.exe --uninstall /VERYSILENT /SUPPRESSMSGBOXES
///                        [/REMOVEDRIVER=1] [/LOG="..."]
///
/// /REMOVEDRIVER hanya berarti ya kalau nilainya persis "1". Uninstall senyap
/// yang diam-diam mengubah driver sistem adalah kejutan, dan nilai seperti
/// "true" atau kosong tidak boleh terbaca sebagai persetujuan.
/// </summary>
public sealed class Options
{
    public bool Uninstall { get; private set; }
    public bool Silent { get; private set; }
    public bool SuppressMessageBoxes { get; private set; }
    public string? Directory { get; private set; }
    public bool StartMenu { get; private set; } = true;
    public bool DesktopIcon { get; private set; }
    public bool RemoveDriver { get; private set; }
    public string? Language { get; private set; }
    public string? LogPath { get; private set; }

    // Mode internal dan alat build. Demo tidak pernah menulis apa pun;
    // self-test dan pembuatan payload tidak meminta elevasi.
    public bool Demo { get; private set; }
    public string? DemoPage { get; private set; }
    public string? Theme { get; private set; }
    /// <summary>Demo saja: bekukan satu transisi di tengah, misalnya next@0.4.</summary>
    public string? Motion { get; private set; }
    public bool SelfTest { get; private set; }
    public bool MakePayload { get; private set; }
    public bool VerifyPayload { get; private set; }
    public string? PayloadZip { get; private set; }
    public string? PayloadJson { get; private set; }
    public string? Out { get; private set; }

    // Dipakai salinan uninstaller di Temp. AppDir menyebut folder yang harus
    // dicopot (foldernya sendiri bukan itu lagi), dan WaitPid adalah proses
    // aslinya di folder aplikasi, yang harus pergi dulu sebelum foldernya
    // bisa dihapus.
    public string? AppDir { get; private set; }
    public int WaitPid { get; private set; }
    public bool FromTemp { get; private set; }

    /// <summary>Argumen yang tidak dikenal, dicatat ke log bukan ditelan.</summary>
    public List<string> Unknown { get; } = new();

    public static Options Parse(string[] args)
    {
        var o = new Options();
        foreach (var raw in args)
        {
            var arg = raw.Trim();
            if (arg.Length == 0) continue;

            string name;
            string? value = null;
            var body = arg.TrimStart('-', '/');
            var eq = body.IndexOf('=');
            if (eq >= 0)
            {
                name = body[..eq];
                value = body[(eq + 1)..].Trim('"');
            }
            else name = body;

            switch (name.ToLowerInvariant())
            {
                case "uninstall": o.Uninstall = true; break;
                case "s" or "silent" or "verysilent" or "quiet": o.Silent = true; break;
                case "suppressmsgboxes": o.SuppressMessageBoxes = true; break;
                case "noreboot" or "norestart" or "sp-" or "noicons":
                    // Diterima supaya script lama tidak patah. Setup ini memang
                    // tidak pernah me-restart apa pun.
                    if (name.Equals("noicons", StringComparison.OrdinalIgnoreCase))
                    {
                        o.StartMenu = false;
                        o.DesktopIcon = false;
                    }
                    break;
                case "dir": o.Directory = value; break;
                case "tasks" or "mergetasks":
                    foreach (var task in (value ?? "").Split(',',
                                 StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        // Bentuk Inno: "!desktopicon" berarti matikan.
                        var off = task.StartsWith('!');
                        var t = task.TrimStart('!').ToLowerInvariant();
                        if (t == "desktopicon") o.DesktopIcon = !off;
                        else if (t is "startmenu" or "startmenuicon") o.StartMenu = !off;
                    }
                    break;
                case "desktopicon": o.DesktopIcon = IsOne(value); break;
                case "startmenu": o.StartMenu = !IsZero(value); break;
                case "removedriver": o.RemoveDriver = value == "1"; break;
                case "lang" or "language": o.Language = NormalizeLanguage(value); break;
                case "log": o.LogPath = value; break;
                case "demo": o.Demo = true; break;
                case "page": o.DemoPage = value?.ToLowerInvariant(); break;
                case "theme": o.Theme = value; break;
                case "motion": o.Motion = value; break;
                case "selftest": o.SelfTest = true; break;
                case "make-payload": o.MakePayload = true; break;
                case "verify-payload": o.VerifyPayload = true; break;
                case "payload-zip": o.PayloadZip = value; break;
                case "payload-json": o.PayloadJson = value; break;
                case "out": o.Out = value; break;
                case "appdir": o.AppDir = value; break;
                case "waitpid": o.WaitPid = int.TryParse(value, out var pid) ? pid : 0; break;
                case "from-temp": o.FromTemp = true; break;
                default: o.Unknown.Add(raw); break;
            }
        }
        return o;
    }

    private static bool IsOne(string? v) => v is "1" or "true" or "yes" or "ya";
    private static bool IsZero(string? v) => v is "0" or "false" or "no" or "tidak";

    public static string? NormalizeLanguage(string? v) => v?.Trim().ToLowerInvariant() switch
    {
        "id" or "ind" or "indonesia" or "indonesian" or "id-id" => "id",
        "en" or "eng" or "english" or "en-us" or "en-gb" => "en",
        _ => null,
    };

    /// <summary>
    /// Argumen yang diteruskan ke salinan Temp uninstaller. Ditulis dari nilai
    /// yang sudah di-parse, bukan menyalin baris perintah mentah, supaya flag
    /// internal lama tidak ikut dan tanda kutipnya selalu benar.
    /// </summary>
    public string ToTempUninstallArguments(string appDir, int waitPid)
    {
        var parts = new List<string>
        {
            "--uninstall", "--from-temp",
            "--appdir=" + Quote(appDir),
            "--waitpid=" + waitPid,
        };
        if (Silent) parts.Add("/VERYSILENT");
        if (SuppressMessageBoxes) parts.Add("/SUPPRESSMSGBOXES");
        if (RemoveDriver) parts.Add("/REMOVEDRIVER=1");
        if (Language is not null) parts.Add("/LANG=" + Language);
        if (LogPath is not null) parts.Add("/LOG=" + Quote(LogPath));
        return string.Join(' ', parts);
    }

    public static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}
