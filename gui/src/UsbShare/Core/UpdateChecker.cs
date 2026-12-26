using System.Net.Http;
using System.Text.Json;

namespace UsbShare.Core;

/// <summary>Rilis yang lebih baru dari yang sedang jalan.</summary>
public sealed record UpdateInfo(Version Version, string Notes, string Url);

/// <summary>Tiga keadaan hasil bertanya ke GitHub. Dibedakan supaya
/// teks status tidak mengklaim "sudah versi terbaru" saat pertanyaannya
/// sebenarnya gagal, dan tidak bilang "tidak terjangkau" saat GitHub
/// sebenarnya menjawab.</summary>
public enum UpdateCheckOutcome { UpToDate, UpdateAvailable, Unreachable }

public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, UpdateInfo? Update = null);

/// <summary>
/// Pemeriksa update lewat GitHub Releases. Ini satu-satunya koneksi
/// keluar aplikasi, dan dia hanya bertanya: rilis terbaru apa?
///
/// Keamanannya: hanya HTTPS ke api.github.com untuk satu repo ini,
/// tautan unduhan divalidasi menunjuk github.com dan repo ini sebelum
/// dibuka, tidak ada data pribadi yang dikirim (user-agent generik,
/// tanpa serial/MAC/username/ID mesin), timeout pendek, dan semua
/// kegagalan jaringan ditelan jadi "tidak ada kabar" — sesi tethering
/// tidak pernah diganggu pemeriksa update. Aplikasi tidak mengunduh
/// atau memasang apa pun sendiri; tombol Unduh membuka halaman rilis
/// di browser.
/// </summary>
public static class UpdateChecker
{
    private const string LatestReleaseApi =
        "https://api.github.com/repos/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest";

    private const string ReleasePathPrefix =
        "/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("USBShare");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>Bertanya ke GitHub. Kegagalan jaringan, timeout, rate
    /// limit, dan jawaban rusak semuanya Unreachable; GitHub menjawab
    /// dan tidak ada yang lebih baru berarti UpToDate. Tidak ada yang
    /// boleh crash dari sini.</summary>
    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken cancel = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApi, cancel)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckOutcome.Unreachable);
            var json = await response.Content.ReadAsStringAsync(cancel)
                .ConfigureAwait(false);
            return Parse(json, CurrentVersion());
        }
        catch
        {
            return new UpdateCheckResult(UpdateCheckOutcome.Unreachable);
        }
    }

    public static Version CurrentVersion() =>
        Version.TryParse(AppPaths.Version, out var version) ? version : new Version(0, 0, 0);

    /// <summary>Baca jawaban GitHub. Murni, supaya self-test bisa
    /// membuktikan penolakan tautan asing tanpa jaringan.</summary>
    public static UpdateCheckResult Parse(string json, Version current)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var url = root.GetProperty("html_url").GetString() ?? "";
            var notes = root.TryGetProperty("body", out var body)
                ? body.GetString() ?? "" : "";

            if (!Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var latest))
                return new UpdateCheckResult(UpdateCheckOutcome.Unreachable);
            if (latest <= current)
                return new UpdateCheckResult(UpdateCheckOutcome.UpToDate);
            if (!IsSafeReleaseUrl(url))
                return new UpdateCheckResult(UpdateCheckOutcome.Unreachable);
            return new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable,
                new UpdateInfo(latest, notes.Trim(), url));
        }
        catch
        {
            return new UpdateCheckResult(UpdateCheckOutcome.Unreachable);
        }
    }

    /// <summary>Hanya halaman rilis repo ini di github.com lewat HTTPS
    /// yang boleh dibuka dari popup update.</summary>
    public static bool IsSafeReleaseUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith(ReleasePathPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Cek otomatis paling sering sekali sehari.</summary>
    public static bool ShouldAutoCheck(bool enabled, DateTime? lastCheckUtc, DateTime nowUtc) =>
        enabled && (lastCheckUtc is null || nowUtc - lastCheckUtc.Value >= TimeSpan.FromHours(24));
}
