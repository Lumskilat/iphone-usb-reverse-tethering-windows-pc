using System.Globalization;
using System.Text.Json;

namespace UsbShare.Core;

/// <summary>Satu baris terstruktur dari engine: log biasa, atau penanda
/// tahap. Penanda tahap yang membuat GUI bisa menyebut apa yang sedang
/// ditunggu Windows atau iOS, alih-alih membiarkan satu kalimat diam
/// selama seluruh urutan koneksi.</summary>
public sealed class EngineEvent
{
    public string Level { get; set; } = "INFO";
    public string Message { get; set; } = "";
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;

    /// <summary>Kunci tahap engine ("reset-usb", "dhcp", …), atau null
    /// untuk baris log biasa. Kuncinya, bukan kalimatnya: kalimatnya milik
    /// kamus bahasa GUI.</summary>
    public string? Stage { get; set; }

    /// <summary>"start" atau "done" untuk penanda tahap.</summary>
    public string? StageEvent { get; set; }

    public int? StageElapsedMs { get; set; }

    public bool IsStage => Stage is not null;
}

/// <summary>
/// Parser keluaran engine. Kontraknya dua macam baris:
///
///   @@EVENT@@ {"type":"log","level":"OK","message":"...","time":"ISO"}
///   @@EVENT@@ {"type":"stage","stage":"dhcp","event":"start","time":"ISO"}
///   @@JSON@@  { ... hasil probe ... }
///
/// Baris lain adalah keluaran PowerShell biasa (peringatan modul, sisa
/// Write-Host, pesan driver) dan tidak boleh dianggap error parser.
///
/// Parsing memakai JsonDocument dengan pengambilan field satu per satu,
/// bukan deserialisasi ke tipe. Alasannya praktis: engine dan GUI berubah
/// beriringan, dan satu field yang berubah tipe (misalnya configIndex
/// yang kadang angka, kadang teks) tidak boleh menggagalkan seluruh probe.
/// </summary>
public static class EngineProtocol
{
    public const string EventPrefix = "@@EVENT@@";
    public const string JsonPrefix = "@@JSON@@";

    private static readonly string[] KnownLevels = { "INFO", "OK", "WARN", "ERR", "STEP", "DBG" };

    public static bool TryParseEvent(string? line, out EngineEvent? result)
    {
        result = null;
        var json = Payload(line, EventPrefix);
        if (json is null) return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            var level = (Text(root, "level") ?? "INFO").ToUpperInvariant();
            if (Array.IndexOf(KnownLevels, level) < 0) level = "INFO";

            result = new EngineEvent
            {
                Level = level,
                Message = Text(root, "message") ?? "",
                Time = Time(root, "time") ?? DateTimeOffset.Now,
            };
            if (string.Equals(Text(root, "type"), "stage", StringComparison.OrdinalIgnoreCase))
            {
                result.Stage = Text(root, "stage");
                result.StageEvent = Text(root, "event");
                result.StageElapsedMs = Number(root, "elapsedMs");
            }
            return true;
        }
        catch (JsonException)
        {
            return false; // baris rusak bukan alasan menghentikan operasi
        }
    }

    public static bool TryParseProbe(string? line, out Probe? result)
    {
        result = null;
        var json = Payload(line, JsonPrefix);
        if (json is null) return false;
        try
        {
            result = ParseProbeJson(json);
            return result is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Mem-parse JSON probe telanjang (tanpa awalan @@JSON@@).</summary>
    public static Probe? ParseProbeJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        var probe = new Probe
        {
            Timestamp = Time(root, "timestamp") ?? DateTimeOffset.Now,
            Uplink = Text(root, "uplink"),
            // configIndex bisa datang sebagai teks atau angka tergantung
            // bagaimana PowerShell membaca registry-nya hari itu.
            ConfigIndex = Text(root, "configIndex"),
        };

        if (Section(root, "phone") is { } phone)
        {
            probe.Phone = new PhoneInfo
            {
                Present = Flag(phone, "present"),
                Name = Text(phone, "name"),
                Id = Text(phone, "id"),
                Status = Text(phone, "status"),
                Problem = Text(phone, "problem"),
            };
        }

        if (Section(root, "adapter") is { } adapter)
        {
            probe.Adapter = new AdapterInfo
            {
                Present = Flag(adapter, "present"),
                Name = Text(adapter, "name"),
                Guid = Text(adapter, "guid"),
                Status = Text(adapter, "status"),
                Mac = Text(adapter, "mac"),
                PnpId = Text(adapter, "pnpId"),
                IfIndex = Number(adapter, "ifIndex"),
            };
        }

        if (Section(root, "ics") is { } ics)
        {
            probe.Ics = new IcsInfo
            {
                PrivateOn = Flag(ics, "privateOn"),
                PrivateName = Text(ics, "privateName"),
                PublicName = Text(ics, "publicName"),
            };
        }

        if (Section(root, "lease") is { } lease)
        {
            var ip = Text(lease, "ip") ?? "";
            // Lease tanpa alamat IP bukan lease.
            if (ip.Length > 0)
                probe.Lease = new LeaseInfo
                {
                    Ip = ip,
                    Mac = Text(lease, "mac") ?? "",
                    State = Text(lease, "state") ?? "",
                };
        }

        if (Section(root, "setup") is { } setup)
        {
            probe.Setup = new SetupInfo
            {
                LibusbService = Flag(setup, "libusbService"),
                LibusbRunning = Flag(setup, "libusbRunning"),
                NativeTool = Flag(setup, "nativeTool"),
                NativeLoads = MaybeFlag(setup, "nativeLoads"),
                Python = Flag(setup, "python"),
                Pyusb = MaybeFlag(setup, "pyusb"),
                Files = Flag(setup, "files"),
            };
        }

        return probe;
    }

    /// <summary>
    /// Mengambil muatan sesudah awalan. PowerShell kadang menyelipkan spasi
    /// atau BOM di depan baris pertama, jadi awalan dicari sesudah trim,
    /// bukan dituntut berada persis di kolom nol.
    /// </summary>
    private static string? Payload(string? line, string prefix)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var trimmed = line.Trim().TrimStart('\uFEFF');
        if (!trimmed.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var payload = trimmed.Substring(prefix.Length).Trim();
        return payload.Length > 0 ? payload : null;
    }

    private static JsonElement? Section(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    private static string? Text(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static bool Flag(JsonElement parent, string name) => MaybeFlag(parent, name) == true;

    private static bool? MaybeFlag(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out var n) ? n != 0 : null,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var b) ? b : null,
            _ => null,
        };
    }

    private static int? Number(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n;
        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
            return s;
        return null;
    }

    private static DateTimeOffset? Time(JsonElement parent, string name)
    {
        var text = Text(parent, name);
        if (text is null) return null;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
    }
}
