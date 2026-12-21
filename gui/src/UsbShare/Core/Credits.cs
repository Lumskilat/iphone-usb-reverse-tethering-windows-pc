namespace UsbShare.Core;

/// <summary>
/// Siapa membuat apa, dalam satu tempat.
///
/// USB Share bukan karya satu orang, dan aplikasi ini tidak boleh terbaca
/// seolah-olah begitu. Inti tekniknya - mode switch CDC-NCM, pengaturan
/// usbccgp, ICS, urutan yang benar - adalah kerja penulis aslinya, yang
/// sekarang memakai nama 0xaander dan dulu menerbitkan proyek ini sebagai
/// Baksa (0xbaksa). Baris hak cipta di LICENSE karena itu tetap berbunyi
/// "Copyright (c) 2026 Baksa (0xbaksa)" persis seperti aslinya; nama yang
/// berganti tidak mengubah baris itu, dan mengubahnya sendiri bukan hak
/// fork ini. Di tempat manusia membaca, kedua namanya disebut supaya orang
/// bisa menemukan proyek aslinya.
///
/// Versi PC ini adalah fork Lumskilat: LAN dan adapter Wi-Fi USB sebagai
/// sumber internet, GUI glass, watchdog, helper native tanpa Python, dan
/// paket portable serta setup. Di bawahnya ada riset Synacktiv yang
/// menjelaskan mode switch-nya, dan driver filter libusb-win32 yang membuat
/// permintaan itu bisa dikirim dari user space.
///
/// Tautan dan baris lisensinya tinggal di sini, bukan tersebar di XAML dan
/// kamus bahasa, supaya self-test bisa memeriksa satu sumber dan kedua bahasa
/// tidak pernah membawa URL yang berbeda.
/// </summary>
public static class Credits
{
    public const string OriginalAuthor = "0xaander";
    public const string OriginalAuthorFormerName = "Baksa (0xbaksa)";
    public const string ForkAuthor = "Lumskilat";

    public const string OriginalRepoUrl =
        "https://github.com/0xaander/iphone-usb-reverse-tethering-windows";
    public const string ForkRepoUrl =
        "https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc";
    public const string SynacktivUrl =
        "https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack";
    public const string LibusbUrl = "https://github.com/mcuee/libusb-win32";

    /// <summary>Dua baris hak cipta persis seperti di LICENSE. Yang pertama
    /// milik penulis asli dan tidak diubah; yang kedua menandai modifikasi
    /// fork ini, sama seperti di repo fork-nya.</summary>
    public const string LicenseLineOriginal = "Copyright (c) 2026 Baksa (0xbaksa)";
    public const string LicenseLineFork = "Copyright (c) 2026 Lumskilat (modifications)";

    public static IReadOnlyList<string> Links =>
        new[] { OriginalRepoUrl, ForkRepoUrl, SynacktivUrl, LibusbUrl };
}
