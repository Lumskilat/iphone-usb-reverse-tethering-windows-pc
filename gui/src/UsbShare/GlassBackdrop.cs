using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace UsbShare;

/// <summary>Tingkat kaca yang benar-benar didapat, bukan yang diminta.</summary>
public enum BackdropTier
{
    /// <summary>Akrilik resmi Windows 11 lewat DWM. Ini yang utama.</summary>
    AcrylicWindows11,

    /// <summary>Akrilik Windows 10 lewat SetWindowCompositionAttribute yang tidak terdokumentasi.</summary>
    AcrylicWindows10,

    /// <summary>Tidak ada blur. Latar pekat dari tema, aplikasi tetap terbaca.</summary>
    Solid,
}

/// <summary>
/// Blur sungguhan di belakang jendela, digambar DWM Windows sendiri.
///
/// Penting dipahami: WPF tidak bisa mem-blur apa pun di luar jendelanya.
/// Tidak ada backdrop-filter di sini. Satu-satunya kaca asli adalah
/// menyuruh DWM menggambar akrilik di belakang jendela, lalu membuat
/// piksel WPF kita transparan supaya akrilik itu terlihat. Panel
/// semi-transparan di Styles.xaml duduk di atasnya.
///
/// Tiga syarat yang kalau salah satu hilang, hasilnya jendela hitam atau
/// putih pekat tanpa pesan error apa pun:
///
/// 1. Background jendela Transparent, dan CompositionTarget.BackgroundColor
///    juga transparan. Yang kedua itu yang paling sering terlewat: WPF
///    membersihkan permukaannya dengan warna pekat sebelum menggambar, jadi
///    Background transparan saja tidak cukup.
/// 2. Frame DWM diperluas seluas jendela, tapi HANYA dari bawah:
///    WindowChrome.GlassFrameThickness = "0,0,0,10000" di XAML, dan tidak
///    ada panggilan DwmExtendFrameIntoClientArea manual di sini. Margin -1
///    memang cara yang paling sering dicontohkan, dan dia bug: frame yang
///    menutupi caption membuat DWM menggambar tombol minimize/maximize/
///    close aslinya di atas tombol custom kita. UseAeroCaptionButtons=False
///    hanya mematikan hit-testing tombol itu, bukan gambarnya. Frame nol
///    atau serpihan 1 piksel menghilangkan tombolnya sekaligus akriliknya
///    (jendela hitam, teruji di PC user). Bawah yang sangat tinggi adalah
///    satu-satunya kombinasi yang teruji memberi kaca penuh dan tepat satu
///    set tombol, dan buktinya tangkapan layar jendela sungguhan, karena
///    render offscreen tidak pernah bisa melihat gambar DWM.
/// 3. AllowsTransparency tetap False. True memang terdengar seperti yang
///    kita mau, tapi dia membuang DWM, memaksa rendering software, dan
///    menghilangkan bayangan serta sudut membulat jendela.
///
/// Nilainya dari dokumentasi Microsoft, bukan tebakan: atribut
/// DWMWA_SYSTEMBACKDROP_TYPE (38) menerima DWM_SYSTEMBACKDROP_TYPE, di mana
/// DWMSBT_TRANSIENTWINDOW (3) adalah Desktop Acrylic dan
/// DWMSBT_MAINWINDOW (2) adalah Mica. Atributnya ada sejak Windows 11
/// build 22621. Mica sengaja tidak dipakai di sini: Mica hanya mengambil
/// warna wallpaper sekali, jadi jendela lain yang lewat di belakangnya
/// tidak terlihat. Yang diminta user itu kaca, dan kaca adalah akrilik.
///
/// Tanpa paket NuGet. Library tema akan membawa kontrol dan wajah orang
/// lain untuk sekitar seratus baris P/Invoke yang stabil ini.
/// </summary>
public static class GlassBackdrop
{
    /// <summary>Build Windows 11 pertama yang punya DWMWA_SYSTEMBACKDROP_TYPE.</summary>
    public const int Windows11BackdropBuild = 22621;

    /// <summary>Build Windows 10 pertama yang punya akrilik (1803).</summary>
    public const int Windows10AcrylicBuild = 17134;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtNone = 1;
    private const int DwmsbtTransientWindow = 3; // Desktop Acrylic
    private const int DwmwcpRound = 2;

    /// <summary>
    /// Memilih tingkat kaca dari keadaan mesin. Dipisah jadi fungsi murni
    /// supaya self-test bisa memeriksanya tanpa desktop, karena blur-nya
    /// sendiri memang tidak bisa dibuktikan lewat SSH.
    /// </summary>
    public static BackdropTier DecideTier(int windowsBuild, bool transparencyEnabled, bool highContrast)
    {
        // Pilihan user di Settings menang atas selera kita. Kalau efek
        // transparansi dimatikan, atau high contrast menyala, aplikasi
        // yang tetap memaksa kaca adalah aplikasi yang tidak bisa dibaca
        // orang yang paling butuh keterbacaan.
        if (!transparencyEnabled || highContrast) return BackdropTier.Solid;
        if (windowsBuild >= Windows11BackdropBuild) return BackdropTier.AcrylicWindows11;
        if (windowsBuild >= Windows10AcrylicBuild) return BackdropTier.AcrylicWindows10;
        return BackdropTier.Solid;
    }

    public static int WindowsBuild => Environment.OSVersion.Version.Build;

    /// <summary>
    /// Membaca saklar "Transparency effects" di Settings, Personalization,
    /// Colors. Hanya membaca; aplikasi tidak pernah mengubah pengaturan PC.
    /// </summary>
    public static bool TransparencyEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                // Nilai yang tidak ada berarti default Windows, yaitu menyala.
                return key?.GetValue("EnableTransparency") is not int value || value != 0;
            }
            catch
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Memasang kaca ke jendela yang handle-nya sudah ada. Panggil dari
    /// SourceInitialized, dan panggil lagi tiap tema berganti, karena
    /// akrilik DWM punya versi gelap dan terang sendiri.
    /// </summary>
    public static BackdropTier Apply(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var source = HwndSource.FromHwnd(handle);
        if (source?.CompositionTarget is not null)
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
        window.Background = Brushes.Transparent;

        var tier = DecideTier(WindowsBuild, TransparencyEnabled, SystemParameters.HighContrast);

        // Mode gelap DWM harus dipasang sebelum backdrop-nya. Kalau
        // urutannya terbalik, Windows kadang meninggalkan akrilik kelabu
        // pekat sampai temanya diganti lagi.
        if (WindowsBuild >= 22000)
        {
            SetInt(handle, DwmwaUseImmersiveDarkMode, dark ? 1 : 0);
            SetInt(handle, DwmwaWindowCornerPreference, DwmwcpRound);
        }

        switch (tier)
        {
            case BackdropTier.AcrylicWindows11:
            {
                if (SetInt(handle, DwmwaSystemBackdropType, DwmsbtTransientWindow) >= 0)
                    return tier;
                // DWM menolak. Turun ke jalur Windows 10 daripada menyerah.
                goto case BackdropTier.AcrylicWindows10;
            }

            case BackdropTier.AcrylicWindows10:
            {
                // Glass frame WindowChrome harus dilepas dulu di jalur ini;
                // dua mekanisme blur yang menumpuk menghasilkan jendela hitam.
                if (WindowChrome.GetWindowChrome(window) is { } chrome)
                    chrome.GlassFrameThickness = new Thickness(0);

                // Tint-nya ikut dikirim ke Windows, dalam urutan byte ABGR.
                // Alpha tidak boleh 0: akrilik Windows 10 bertingkah aneh
                // tepat di nol. Jalur ini belum teruji di PC user, yang
                // Windows 11, jadi dia jaring pengaman, bukan janji.
                var tint = dark ? Abgr(0xC8, 0x14, 0x1A, 0x24) : Abgr(0xC8, 0xF0, 0xF4, 0xF9);
                return SetAccent(handle, accentState: 4, tint) // 4 = ACCENT_ENABLE_ACRYLICBLURBEHIND
                    ? BackdropTier.AcrylicWindows10
                    : BackdropTier.Solid;
            }

            default:
            {
                if (WindowsBuild >= Windows11BackdropBuild)
                    SetInt(handle, DwmwaSystemBackdropType, DwmsbtNone);
                SetAccent(handle, accentState: 0, 0); // 0 = ACCENT_DISABLED
                return BackdropTier.Solid;
            }
        }
    }

    private static uint Abgr(byte alpha, byte red, byte green, byte blue) =>
        (uint)(alpha << 24 | blue << 16 | green << 8 | red);

    private static int SetInt(IntPtr handle, int attribute, int value) =>
        DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));

    private static bool SetAccent(IntPtr handle, int accentState, uint gradientColor)
    {
        var accent = new AccentPolicy
        {
            AccentState = accentState,
            AccentFlags = 2, // pakai GradientColor sebagai tint
            GradientColor = gradientColor,
        };
        var size = Marshal.SizeOf<AccentPolicy>();
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, pointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = 19, // WCA_ACCENT_POLICY
                Data = pointer,
                SizeOfData = size,
            };
            return SetWindowCompositionAttribute(handle, ref data) != 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false; // Windows terlalu lama untuk API tidak resmi ini
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
