using System.Net.NetworkInformation;

namespace UsbShare.Core;

/// <summary>
/// Counter byte adapter, dibaca GUI sendiri tiap detik.
///
/// Ini sengaja tidak lewat engine. Memanggil PowerShell tiap detik untuk dua
/// angka akan memakan lebih banyak CPU daripada seluruh aplikasi, dan
/// .NET sudah punya counter-nya. Engine tetap sumber kebenaran soal adapter
/// mana yang benar; file ini hanya mencari adapter itu di daftar .NET.
///
/// Pencocokan utamanya GUID. Nama jadi cadangan karena nama adapter bisa
/// diganti user dan Windows suka mendaur ulang "Ethernet 2", tapi nama yang
/// benar masih lebih baik daripada grafik kosong kalau GUID dari probe
/// bentuknya tidak seperti yang diharapkan.
/// </summary>
public static class NetworkSampler
{
    public static bool TryRead(AdapterInfo adapter, out long sentBytes, out long receivedBytes,
        out string? identity)
    {
        sentBytes = 0;
        receivedBytes = 0;
        identity = null;
        if (!adapter.Present) return false;

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            NetworkInterface? match = null;

            if (adapter.NormalizedGuid is { } guid)
            {
                match = interfaces.FirstOrDefault(nic =>
                    string.Equals(AdapterInfo.Normalize(nic.Id), guid, StringComparison.Ordinal));
            }
            if (match is null && !string.IsNullOrWhiteSpace(adapter.Name))
            {
                match = interfaces.FirstOrDefault(nic =>
                    string.Equals(nic.Name, adapter.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (match is null) return false;

            var statistics = match.GetIPv4Statistics();
            sentBytes = statistics.BytesSent;
            receivedBytes = statistics.BytesReceived;
            // Identitas dari .NET, bukan dari probe: kalau adapter lahir
            // ulang dengan GUID baru, StatsTracker melihatnya di sampel
            // ini juga, tanpa menunggu probe berikutnya.
            identity = AdapterInfo.Normalize(match.Id) ?? match.Name;
            return true;
        }
        catch (NetworkInformationException)
        {
            return false; // daftar adapter berubah di tengah pembacaan
        }
        catch (Exception)
        {
            return false; // grafik tidak layak menjatuhkan sesi
        }
    }
}
