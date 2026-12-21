using System.Security.Principal;

namespace UsbShare.Core;

/// <summary>
/// Apakah proses ini administrator.
///
/// Dipisah dari App dengan sengaja: helper --iphone-mode butuh jawaban ini
/// untuk baris diagnostiknya, dan kalau dia bertanya ke App, runtime harus
/// memuat seluruh WPF hanya untuk menjawabnya.
/// </summary>
public static class Elevation
{
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
