namespace UsbShare.Core;

/// <summary>
/// Potret keadaan mesin dari satu panggilan <c>USB-Share.ps1 probe</c>.
///
/// Bentuknya mengikuti kontrak JSON engine persis. Semua properti punya
/// nilai default yang aman, karena parser harus bisa menerima JSON yang
/// kurang satu field tanpa menjatuhkan GUI: engine dan GUI dikembangkan
/// beriringan, dan field baru tidak boleh jadi alasan crash.
/// </summary>
public sealed class Probe
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public PhoneInfo Phone { get; set; } = new();
    public AdapterInfo Adapter { get; set; } = new();
    public IcsInfo Ics { get; set; } = new();
    public string? Uplink { get; set; }
    public LeaseInfo? Lease { get; set; }
    public string? ConfigIndex { get; set; }
    public SetupInfo Setup { get; set; } = new();

    /// <summary>
    /// Jalur datanya utuh: iPhone ada, adapter NCM Up, ICS menempel ke
    /// adapter yang itu, dan ada sumber internet. Lease DHCP sengaja
    /// tidak termasuk, karena iPhone butuh beberapa detik memintanya dan
    /// menunggu lease di sini akan membuat setiap koneksi baru terlihat
    /// gagal. Lease yang hilang terlalu lama ditangani watchdog terpisah.
    /// </summary>
    public bool CoreHealthy =>
        Phone.Present && Adapter.IsUp && Ics.AttachedTo(Adapter) &&
        !string.IsNullOrWhiteSpace(Uplink);
}

public sealed class PhoneInfo
{
    public bool Present { get; set; }
    public string? Name { get; set; }
    public string? Id { get; set; }
    public string? Status { get; set; }
    public string? Problem { get; set; }
}

public sealed class AdapterInfo
{
    public bool Present { get; set; }
    public string? Name { get; set; }
    public string? Guid { get; set; }
    public string? Status { get; set; }
    public string? Mac { get; set; }
    public string? PnpId { get; set; }
    public int? IfIndex { get; set; }

    /// <summary>Get-NetAdapter melaporkan "Up"; sisanya (Disconnected,
    /// Disabled, Not Present) semuanya berarti belum bisa dipakai.</summary>
    public bool IsUp => Present &&
        string.Equals(Status, "Up", StringComparison.OrdinalIgnoreCase);

    /// <summary>GUID dalam bentuk yang bisa dibandingkan: tanpa kurung
    /// kurawal, huruf kecil. Engine, Get-NetAdapter, dan .NET masing-masing
    /// punya selera sendiri soal kurung kurawal.</summary>
    public string? NormalizedGuid => Normalize(Guid);

    public static string? Normalize(string? guid) =>
        string.IsNullOrWhiteSpace(guid)
            ? null
            : guid.Trim().Trim('{', '}').ToLowerInvariant();
}

public sealed class IcsInfo
{
    public bool PrivateOn { get; set; }
    public string? PrivateName { get; set; }
    public string? PublicName { get; set; }

    /// <summary>
    /// ICS menyala DAN menunjuk adapter yang sedang ada. Bedanya penting:
    /// sesudah iOS mereset USB-nya, Windows sering membuat adapter dengan
    /// nama atau GUID baru sementara ICS masih menempel ke yang lama yang
    /// sudah tidak ada. PrivateOn saja akan bilang semuanya baik-baik saja.
    /// Nama private yang kosong dianggap tidak bisa dibantah, jadi diterima.
    /// </summary>
    public bool AttachedTo(AdapterInfo adapter)
    {
        if (!PrivateOn) return false;
        if (string.IsNullOrWhiteSpace(PrivateName) || string.IsNullOrWhiteSpace(adapter.Name))
            return true;
        return string.Equals(PrivateName, adapter.Name, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class LeaseInfo
{
    public string Ip { get; set; } = "";
    public string Mac { get; set; } = "";
    public string State { get; set; } = "";
}

public sealed class SetupInfo
{
    public bool LibusbService { get; set; }
    public bool LibusbRunning { get; set; }
    /// <summary>Helper mode iPhone bawaan ada (USBShare.exe plus libusb0.dll).
    /// Ini yang menggantikan Python dan pyusb di daftar syarat GUI.</summary>
    public bool NativeTool { get; set; }

    /// <summary>Null berarti belum diperiksa. Hanya <c>probe -Full</c> yang
    /// benar-benar memuat libusb0.dll lewat helper native; probe rutin cukup
    /// melihat file-nya ada. UI wajib membedakan "belum diperiksa" dari
    /// "tidak bisa dimuat".</summary>
    public bool? NativeLoads { get; set; }

    // Masih dilaporkan engine untuk jalur CLI murni tanpa GUI, yang memang
    // memakai iphone_mode.py. GUI tidak lagi memperlakukannya sebagai syarat.
    public bool Python { get; set; }
    public bool? Pyusb { get; set; }

    public bool Files { get; set; }

    public bool LooksComplete => LibusbService && NativeTool && Files && NativeLoads != false;

    /// <summary>"installed", "partial", atau "missing". Sebagian itu keadaan
    /// nyata di sini: layanan terdaftar tapi berhenti, atau driver ada tapi
    /// file engine kurang. Tombol driver mengikuti nilai ini, bukan tebakan.</summary>
    public string DriverState => !LibusbService ? "missing"
        : LibusbRunning && Files ? "installed" : "partial";
}
