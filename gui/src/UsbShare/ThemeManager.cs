using System.Windows;
using Microsoft.Win32;

namespace UsbShare;

public enum GlassTheme
{
    Gelap,
    Terang,
}

/// <summary>
/// Menukar tema kaca saat aplikasi jalan.
///
/// Caranya menukar satu ResourceDictionary yang tergabung di App.xaml.
/// Kontrolnya ikut berubah karena Styles.xaml mengambil semua brush lewat
/// DynamicResource. Dengan StaticResource cara ini tidak menghasilkan apa
/// pun: nilainya sudah diikat saat XAML dimuat.
///
/// Kaca butuh dua tema, bukan satu tema yang dibalik warnanya. Wallpaper
/// terang di belakang kaca gelap masih terbaca, tapi wallpaper gelap di
/// belakang kaca terang tipis menenggelamkan teks hitam, jadi versi terang
/// sengaja jauh lebih pekat. Lihat catatan di Themes/GlassLight.xaml.
/// </summary>
public static class ThemeManager
{
    public static GlassTheme Current { get; private set; } = GlassTheme.Gelap;

    /// <summary>Jendela mendengarkan ini untuk memasang ulang akrilik DWM-nya.</summary>
    public static event Action? Changed;

    public static bool IsDark => Current == GlassTheme.Gelap;

    public static void Apply(GlassTheme theme)
    {
        Current = theme;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            if (dictionaries[i].Source?.OriginalString.Contains("Themes/Glass", StringComparison.OrdinalIgnoreCase) == true)
            {
                index = i;
                break;
            }
        }

        var replacement = LoadDictionary(theme);
        if (index >= 0) dictionaries[index] = replacement;
        else dictionaries.Insert(0, replacement);

        Changed?.Invoke();
    }

    public static GlassTheme Toggle()
    {
        Apply(IsDark ? GlassTheme.Terang : GlassTheme.Gelap);
        return Current;
    }

    public static ResourceDictionary LoadDictionary(GlassTheme theme) => new()
    {
        Source = new Uri(theme == GlassTheme.Gelap ? "Themes/GlassDark.xaml" : "Themes/GlassLight.xaml",
            UriKind.Relative),
    };

    /// <summary>Menerima "gelap", "terang", "dark", "light". Null kalau tidak dikenal.</summary>
    public static GlassTheme? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "gelap" or "dark" => GlassTheme.Gelap,
        "terang" or "light" => GlassTheme.Terang,
        _ => null,
    };

    public static string Name(GlassTheme theme) => theme == GlassTheme.Gelap ? "gelap" : "terang";

    /// <summary>
    /// Tema awal mengikuti Windows, sampai user menekan tombolnya sendiri.
    /// Setelah itu pilihannya disimpan dan menang atas pengaturan Windows.
    /// </summary>
    public static GlassTheme DetectWindowsTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light != 0
                ? GlassTheme.Terang
                : GlassTheme.Gelap;
        }
        catch
        {
            return GlassTheme.Gelap;
        }
    }
}
