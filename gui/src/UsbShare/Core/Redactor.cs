using System.Text.RegularExpressions;

namespace UsbShare.Core;

/// <summary>
/// Sensor untuk teks yang KELUAR dari aplikasi: Salin laporan, Salin log,
/// Ekspor log. Log di layar dan berkas log lokal tidak disentuh.
///
/// Yang dibuang: serial iPhone, MAC address, GUID adapter, username
/// Windows di path, dan nama iPhone (sering berisi nama pemilik).
/// Yang dipertahankan: VID/PID, kode problem, IP lease 192.168.137.x,
/// versi Windows, configIndex, timing, nama adapter — itu yang dipakai
/// membaca kegagalan. MAC jadi label konsisten (MAC-1, MAC-2) supaya
/// korelasi antarbaris tetap terbaca tanpa nilai aslinya.
/// </summary>
public static partial class Redactor
{
    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // Path profil, bentuk biasa dan ter-escape JSON (\\).
        text = LocalAppDataEscaped().Replace(text, "%LOCALAPPDATA%");
        text = LocalAppData().Replace(text, "%LOCALAPPDATA%");
        text = UserProfileEscaped().Replace(text, "%USERPROFILE%");
        text = UserProfile().Replace(text, "%USERPROFILE%");

        // Nama iPhone di JSON probe (kunci kecil dari engine, PascalCase
        // dari serializer cadangan) dan di baris log engine/GUI.
        text = PhoneNameJson().Replace(text, "$1<iPhone>$2");
        text = PhoneNameLog().Replace(text, "$1<iPhone>$2");

        // InstanceId: pertahankan awalan USB\VID_..&PID_..(&MI_..)?\ saja.
        text = InstanceId().Replace(text, "$1<serial>");
        // UDID telanjang (8 hex - 16 hex) kalau muncul tanpa awalan.
        text = BareUdid().Replace(text, "<serial>");

        text = Guid().Replace(text, "<guid>");

        // MAC: label konsisten per teks yang disensor.
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        text = Mac().Replace(text, match =>
        {
            var key = match.Value.Replace('-', ':').ToUpperInvariant();
            if (!labels.TryGetValue(key, out var label))
                labels[key] = label = "MAC-" + (labels.Count + 1);
            return label;
        });

        return text;
    }

    [GeneratedRegex(@"[A-Za-z]:\\\\Users\\\\[^\\""\\\\]+\\\\AppData\\\\Local", RegexOptions.IgnoreCase)]
    private static partial Regex LocalAppDataEscaped();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\""\s]+\\AppData\\Local", RegexOptions.IgnoreCase)]
    private static partial Regex LocalAppData();

    [GeneratedRegex(@"[A-Za-z]:\\\\Users\\\\[^\\""\\\\]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfileEscaped();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\""\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfile();

    [GeneratedRegex(@"(""(?:phone|Phone)""\s*:\s*\{[^}]*?""(?:name|Name)""\s*:\s*"")[^""]*("")",
        RegexOptions.Singleline)]
    private static partial Regex PhoneNameJson();

    [GeneratedRegex(@"((?:phone detected:|phone:|phone=)\s*)[^\[\r\n(]+?(\s*(?:\[|adapter=|$))",
        RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PhoneNameLog();

    [GeneratedRegex(@"(USB\\{1,2}VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}(?:&MI_[0-9A-Fa-f]{2})?\\{1,2})[^\s""\\]+")]
    private static partial Regex InstanceId();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{8}-[0-9A-Fa-f]{16}\b")]
    private static partial Regex BareUdid();

    [GeneratedRegex(@"\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?")]
    private static partial Regex Guid();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex Mac();
}
