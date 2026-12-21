namespace UsbShare.Core;

/// <summary>
/// Cermin kecil enum watchdog aplikasi, ada hanya supaya Core\Loc.cs bisa
/// ditautkan apa adanya. Setup memakai kamus aplikasi untuk teks kreditnya,
/// dan satu-satunya hal di kamus itu yang menyentuh watchdog adalah metode
/// Cause(). Menautkan WatchdogMachine.cs utuh demi satu enum akan menyeret
/// mesin keadaan tethering ke dalam installer; menyalin kamusnya akan membuat
/// teks kredit punya versi kedua yang bisa menyimpang. Ini jalan tengahnya,
/// dan setup sendiri tidak pernah memanggil Cause().
/// </summary>
public enum DropCause
{
    None,
    PhoneUnplugged,
    AdapterVanished,
    AdapterIdentityChanged,
    AdapterDown,
    IcsLost,
    UplinkLost,
    LeaseLost,
}
