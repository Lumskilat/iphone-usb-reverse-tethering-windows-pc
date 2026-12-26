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
        // Di JSON probe dari PowerShell/System.Text.Json, & ter-escape
        // jadi \u0026 dan backslash jadi \\ — pola harus mengenali
        // keduanya, kalau tidak serialnya lolos (kejadian 1.5.2 uji
        // pertama: phone.id bocor, baris log bersih).
        text = InstanceId().Replace(text, "$1<serial>");
        // Jaring pengaman: field id/pnpId di JSON apa pun bentuk bus-nya,
        // segmen terakhir nilainya selalu diganti. Awalan (VID/PID, MI)
        // dipertahankan buat diagnosis.
        text = JsonDeviceId().Replace(text, match =>
        {
            var value = match.Groups[2].Value;
            // Pemisah segmen terakhir: \\ di JSON, atau \ tunggal di
            // bentuk log. Backslash milik escape \uXXXX bukan pemisah —
            // memotong di sana menyisakan instance-nya (pnpId kemarin).
            var cut = value.LastIndexOf("\\\\", StringComparison.Ordinal);
            string head;
            if (cut >= 0) head = value[..(cut + 2)];
            else
            {
                cut = value.LastIndexOf('\\');
                head = cut >= 0 ? value[..(cut + 1)] : "";
            }
            return match.Groups[1].Value + head + "<serial>" + match.Groups[3].Value;
        });
        // UDID telanjang (8 hex - 16 hex) kalau muncul tanpa awalan.
        text = BareUdid().Replace(text, "<serial>");

        text = Guid().Replace(text, "<guid>");

        // MAC: label konsisten per teks yang disensor.
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        text = Mac().Replace(text, match =>
        {
            var key = Regex.Replace(match.Value, @"\\u00(?:2D|3A)", ":",
                    RegexOptions.IgnoreCase)
                .Replace('-', ':').ToUpperInvariant();
            if (!labels.TryGetValue(key, out var label))
                labels[key] = label = "MAC-" + (labels.Count + 1);
            return label;
        });

        return text;
    }

    [GeneratedRegex(@"[A-Za-z]:\\\\Users\\\\[^\\""\\\\]+\\\\AppData\\\\Local", RegexOptions.IgnoreCase)]
    private static partial Regex LocalAppDataEscaped();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\""]+?\\AppData\\Local", RegexOptions.IgnoreCase)]
    private static partial Regex LocalAppData();

    [GeneratedRegex(@"[A-Za-z]:\\\\Users\\\\[^\\""\\\\]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfileEscaped();

    // Username boleh mengandung spasi (C:\Users\John Doe\...): pola lama
    // berhenti di spasi pertama dan menyisakan separuh nama di baris
    // "Log diekspor ke ...". Karakter yang dilarang Windows di nama
    // berkas jadi batasnya, bukan spasi.
    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\/:*?""<>|\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfile();

    // Nilai string JSON boleh memuat escape (\" di nama, \uXXXX); pola
    // nilai harus menelan escape-nya utuh supaya sisa nama tidak lolos.
    [GeneratedRegex(@"(""(?:phone|Phone)""\s*:\s*\{[^}]*?""(?:name|Name)""\s*:\s*"")(?:\\.|[^""\\])*("")",
        RegexOptions.Singleline)]
    private static partial Regex PhoneNameJson();

    [GeneratedRegex(@"(""(?:id|pnpId|instanceId|pnpDeviceId)""\s*:\s*"")((?:\\.|[^""\\])*)("")",
        RegexOptions.IgnoreCase)]
    private static partial Regex JsonDeviceId();

    // Bentuk baris aslinya: "iPhone terdeteksi: <nama>" (watchdog, ID),
    // "iPhone detected: <nama>" (EN; dulu tertangkap tidak sengaja lewat
    // potongan "phone detected:"), "phone detected: <nama>" (engine),
    // "phone: <nama> [status] <id>", "phone=<nama> adapter=...".
    // Nama boleh mengandung kurung, jadi kurung bukan batas; yang jadi
    // batas hanya [status], adapter=, atau akhir baris.
    [GeneratedRegex(@"((?:phone detected:|iPhone detected:|iPhone terdeteksi:|phone:|phone=)\s*)[^\[\r\n]+?(\s*(?:\[|adapter=|$))",
        RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PhoneNameLog();

    // Pemisah & boleh literal atau ter-escape JSON (\u0026); token
    // instance boleh memuat escape \uXXXX (pnpId: 6\u0026<hash>\u00260..)
    // dan harus ditelan utuh, bukan berhenti di backslash pertamanya.
    [GeneratedRegex(@"(USB\\{1,2}VID_[0-9A-Fa-f]{4}(?:&|\\u0026)PID_[0-9A-Fa-f]{4}(?:(?:&|\\u0026)MI_[0-9A-Fa-f]{2})?\\{1,2})(?:[^\s""\\]|\\u[0-9A-Fa-f]{4})+",
        RegexOptions.IgnoreCase)]
    private static partial Regex InstanceId();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{8}(?:-|\\u002D)[0-9A-Fa-f]{16}\b", RegexOptions.IgnoreCase)]
    private static partial Regex BareUdid();

    [GeneratedRegex(@"\{?[0-9A-Fa-f]{8}(?:-|\\u002D)[0-9A-Fa-f]{4}(?:-|\\u002D)[0-9A-Fa-f]{4}(?:-|\\u002D)[0-9A-Fa-f]{4}(?:-|\\u002D)[0-9A-Fa-f]{12}\}?",
        RegexOptions.IgnoreCase)]
    private static partial Regex Guid();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{2}(?:[:-]|\\u002D|\\u003A)){5}[0-9A-Fa-f]{2}\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Mac();
}
