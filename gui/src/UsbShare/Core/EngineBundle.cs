using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace UsbShare.Core;

/// <summary>
/// Engine yang ditanam di dalam .exe untuk versi portable dan setup.
///
/// Jenis build-nya diputuskan saat compile, bukan ditebak saat jalan. Build
/// dev di folder project tidak punya resource engine sama sekali, jadi dia
/// tetap mencari USB-Share.ps1 di samping .exe lalu naik folder induk seperti
/// sebelumnya, dan mengedit script langsung terasa tanpa build ulang. Build
/// portable membawa resource-nya, dan dia SELALU memakai salinan yang dia
/// keluarkan sendiri; dia tidak pernah melirik folder di sekitarnya, jadi
/// .exe portable yang kebetulan disalin ke dalam folder project tidak diam-
/// diam menjalankan engine project yang versinya bisa beda.
///
/// Ekstraksinya ke %LOCALAPPDATA%\UsbShare\engine\&lt;versi&gt;\, bukan ke samping
/// .exe, karena .exe-nya bisa tinggal di Downloads, flashdisk, atau Program
/// Files yang tidak boleh ditulis. Tiap jalan, tiap file dibandingkan hash-nya
/// dengan resource-nya; yang hilang, rusak, atau diubah orang ditulis ulang.
/// Mutex bernama menjaga dua instance yang dibuka bersamaan tidak balapan, dan
/// tiap file ditulis lewat nama sementara lalu dipindah, jadi proses yang mati
/// di tengah tidak meninggalkan file setengah jadi yang terlihat utuh.
/// </summary>
public static class EngineBundle
{
    public const string ResourcePrefix = "UsbShare.Engine/";

    private static readonly Lazy<(string? Directory, string? Error)> Ensured = new(() =>
    {
        try
        {
            return (ExtractTo(DefaultDirectory, ReadResources(),
                "Local\\UsbShare-Engine-" + AppPaths.Version), null);
        }
        catch (Exception ex)
        {
            // Aplikasi tetap terbuka dengan penjelasan di log. Folder data yang
            // tidak bisa ditulis adalah masalah nyata, tapi jendela yang tidak
            // pernah muncul tidak menjelaskan apa pun.
            return (null, ex.GetType().Name + ": " + ex.Message);
        }
    });

    /// <summary>True hanya untuk build portable/setup (-p:UsbShareBundleEngine=true).</summary>
    public static bool IsBundled => ResourceNames().Length > 0;

    public static string DefaultDirectory =>
        Path.Combine(AppPaths.DataDirectory, "engine", AppPaths.Version);

    public static string? Error => IsBundled ? Ensured.Value.Error : null;

    /// <summary>Folder engine hasil ekstraksi, atau null untuk build dev dan
    /// untuk ekstraksi yang gagal (alasan di <see cref="Error"/>).</summary>
    public static string? EnsureExtracted() => IsBundled ? Ensured.Value.Directory : null;

    public static string[] ResourceNames() =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Isi bundel: path relatif (pemisah /) ke byte-nya.</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadResources()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException("resource hilang: " + name);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            files[name[ResourcePrefix.Length..]] = memory.ToArray();
        }
        return files;
    }

    /// <summary>
    /// Menulis bundel ke folder tujuan di bawah mutex bernama, melewati file
    /// yang hash-nya sudah cocok. Dipisah dari resource sungguhan supaya
    /// self-test bisa memainkan file rusak, file hilang, dan dua penulis
    /// bersamaan tanpa menyentuh engine yang sedang dipakai.
    /// </summary>
    public static string ExtractTo(string directory,
        IReadOnlyDictionary<string, byte[]> files, string mutexName)
    {
        using var mutex = new Mutex(initiallyOwned: false, mutexName);
        var owned = false;
        try
        {
            try { owned = mutex.WaitOne(TimeSpan.FromMinutes(2)); }
            catch (AbandonedMutexException) { owned = true; } // pemilik sebelumnya mati; giliran kita
            if (!owned)
                throw new TimeoutException("instance lain sedang mengeluarkan engine dan tidak selesai-selesai");

            foreach (var (relative, bytes) in files)
            {
                var target = Path.Combine(directory,
                    relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(target) && HashMatches(target, bytes)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // Nama sementara per proses: dua instance memang sudah
                // diserialkan mutex, tapi file sisa proses yang mati tidak
                // boleh membuat proses berikutnya mengira pekerjaannya beres.
                var temp = target + "." + Environment.ProcessId + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    File.Move(temp, target, overwrite: true);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
            }
            return directory;
        }
        finally
        {
            if (owned) mutex.ReleaseMutex();
        }
    }

    public static bool HashMatches(string path, byte[] expected)
    {
        try
        {
            if (new FileInfo(path).Length != expected.Length) return false;
            using var stream = File.OpenRead(path);
            return SHA256.HashData(stream).AsSpan()
                .SequenceEqual(SHA256.HashData(expected));
        }
        catch
        {
            return false; // tidak terbaca berarti ditulis ulang
        }
    }
}
