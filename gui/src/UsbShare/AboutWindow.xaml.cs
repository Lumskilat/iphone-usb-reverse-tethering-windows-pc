using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UsbShare.Core;

namespace UsbShare;

/// <summary>
/// Dialog Tentang. Teksnya datang dari kamus bahasa yang sama dengan jendela
/// utama, tautan dan baris lisensinya dari <see cref="Credits"/>, jadi dialog
/// ini tidak punya salinan URL sendiri yang bisa ketinggalan.
///
/// Dialognya modal dan kecil, dan itu disengaja. Jendela utama adalah aplikasi
/// status yang harus muat tanpa gulir di ukuran normal; menaruh lima paragraf
/// kredit di sana akan merusak hal yang paling penting dari jendela itu demi
/// hal yang dibaca orang sekali. Di jendela utama cukup satu baris kaki yang
/// menyebut kedua penulisnya dan membuka dialog ini.
/// </summary>
public partial class AboutWindow : Window
{
    private readonly Loc _loc;
    private readonly WindowMotion _windowMotion;

    public AboutWindow(Loc loc)
    {
        _loc = loc;
        Motion.InstallButtonMotion();
        InitializeComponent();
        _windowMotion = new WindowMotion(this, Root, WindowContent);

        Title = loc["AboutTitle"];
        TitleEl.Text = loc["AboutTitle"];
        VersionEl.Text = "USB Share " + AppPaths.Version + "  ·  MIT";
        CloseButton.ToolTip = loc["TipClose"];
        CloseBottomButton.Content = loc["AboutClose"];

        OriginalTitleEl.Text = loc["AboutOriginalTitle"];
        OriginalBodyEl.Text = loc["AboutOriginalBody"];
        ForkTitleEl.Text = loc["AboutForkTitle"];
        ForkBodyEl.Text = loc["AboutForkBody"];
        SynacktivTitleEl.Text = loc["AboutSynacktivTitle"];
        SynacktivBodyEl.Text = loc["AboutSynacktivBody"];
        LibusbTitleEl.Text = loc["AboutLibusbTitle"];
        LibusbBodyEl.Text = loc["AboutLibusbBody"];
        LicenseTitleEl.Text = loc["AboutLicenseTitle"];
        LicenseBodyEl.Text = loc["AboutLicenseBody"];
        LicenseLinesEl.Text = Credits.LicenseLineOriginal + "\n" + Credits.LicenseLineFork;

        Link(OriginalLinkEl, loc["AboutOriginalLink"], Credits.OriginalRepoUrl);
        Link(ForkLinkEl, loc["AboutForkLink"], Credits.ForkRepoUrl);
        Link(SynacktivLinkEl, loc["AboutSynacktivLink"], Credits.SynacktivUrl);
        Link(LibusbLinkEl, loc["AboutLibusbLink"], Credits.LibusbUrl);

        SourceInitialized += (_, _) => ApplyGlass();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static void Link(Button button, string text, string url)
    {
        button.Content = text + "  ↗";
        button.Tag = url;
        button.ToolTip = url;
    }

    /// <summary>Tautan yang tombol ini bawa. Dipakai self-test, karena tombol
    /// bertuliskan benar dengan URL salah adalah kegagalan yang tidak terlihat.</summary>
    public IReadOnlyList<string> LinkUrls => new[]
        { OriginalLinkEl, ForkLinkEl, SynacktivLinkEl, LibusbLinkEl }
        .Select(b => (string)b.Tag).ToArray();

    private void ApplyGlass()
    {
        var tier = GlassBackdrop.Apply(this, ThemeManager.IsDark);
        Root.SetResourceReference(Panel.BackgroundProperty,
            tier == BackdropTier.Solid ? "SolidBackgroundBrush" : "WindowTintBrush");
    }

    private void OnLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url }) return;
        try
        {
            // Browser bawaan user. Hanya URL tetap dari Credits yang sampai ke
            // sini; tidak ada teks dari engine, log, atau file yang bisa
            // menentukan apa yang dibuka.
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // PC tanpa browser bawaan yang terdaftar itu ada. Alamatnya tetap
            // harus sampai ke orangnya.
            MessageBox.Show(this, _loc["AboutLinkFailed"] + "\n" + url,
                _loc["AboutTitle"], MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // Dialognya pergi dengan cara yang sama seperti jendela lain. Escape,
    // tombol tutup, dan tombol bawah semuanya lewat sini.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_windowMotion.ShouldDelayClose()) e.Cancel = true;
        base.OnClosing(e);
    }
}
