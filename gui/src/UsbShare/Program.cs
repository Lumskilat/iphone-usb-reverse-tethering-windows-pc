using System.Runtime.CompilerServices;
using UsbShare.Core;

namespace UsbShare;

/// <summary>
/// Titik masuk sendiri, menggantikan Main hasil generate dari App.xaml.
///
/// Alasannya terukur, bukan selera. Main hasil generate membuat App dan
/// memanggil InitializeComponent lebih dulu, jadi setiap jalan - termasuk
/// helper --iphone-mode yang dipanggil engine di tengah urutan koneksi -
/// memuat WPF dan mengurai kamus tema serta gaya sebelum satu argumen pun
/// dibaca. Di PC ini helper-nya turun dari sekitar 212 ms jadi 90 ms per
/// panggilan sesudah dipisah; sisa penundaan sedetik yang dulu terlihat
/// ternyata milik Start-Process -Wait di engine, dan itu diperbaiki di
/// sana.
///
/// Di sini dua mode tanpa jendela dijawab sebelum WPF disebut. Jalur jendela
/// tinggal di metode terpisah yang tidak boleh di-inline, karena JIT hanya
/// memuat tipe saat metode yang menyebutnya benar-benar dikompilasi; kalau
/// App disebut langsung di Main, pemisahannya hanya hiasan.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Helper mode iPhone bawaan. Tokennya warisan engine yang memanggil,
        // jadi dia tidak meminta elevasi, tidak membaca pengaturan, dan
        // sekarang juga tidak memuat tema apa pun.
        if (Has(args, "--iphone-mode")) return IphoneMode.Run(args);

        // Dipakai uninstaller sebelum dia menghapus apa pun: kalau user
        // memilih driver-nya ikut dicopot, Uninstall.ps1 harus ada dulu,
        // termasuk di PC tempat aplikasinya belum pernah dibuka.
        if (Has(args, "--extract-engine"))
        {
            var dir = EngineBundle.EnsureExtracted();
            return dir is null && EngineBundle.IsBundled ? 1 : 0;
        }

        return RunGui();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunGui()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    private static bool Has(string[] args, string flag) =>
        args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
}
