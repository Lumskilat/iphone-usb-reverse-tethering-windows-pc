using System.IO;
using System.IO.Compression;
using System.Text;

namespace UsbShareSetup;

/// <summary>
/// Pembaca manifest bundle single-file .NET (format versi 6, yang dipakai
/// .NET 10). Ini yang membuat setup tidak membawa runtime .NET dua kali.
///
/// Exe single-file adalah apphost PE, lalu file-file bundle-nya (terkompresi
/// deflate satu per satu kalau EnableCompressionInSingleFile menyala), lalu
/// manifest di paling akhir. Manifest-nya: versi, jumlah file, id bundle,
/// letak deps.json dan runtimeconfig, flag, lalu entri per file berisi offset,
/// ukuran asli, ukuran terkompresi, tipe, dan nama relatifnya.
///
/// Letak manifest-nya tidak ditebak dari placeholder di apphost, karena byte
/// placeholder itu detail internal host. Yang dilakukan di sini lebih jujur:
/// cari calon header, parse seluruh entrinya, dan terima hanya yang berakhir
/// persis di akhir file dengan offset yang masuk akal. Kalau formatnya berubah
/// di .NET berikutnya, pembaca ini gagal dengan suara keras saat build, bukan
/// diam-diam merakit exe yang salah — dan SHA-256 hasil rakitan tetap
/// dicocokkan dengan payload.json sebelum apa pun disebut terpasang.
/// </summary>
public sealed class Bundle
{
    public sealed record Entry(long Offset, long Size, long CompressedSize, byte Type, string Name)
    {
        public long StoredSize => CompressedSize > 0 ? CompressedSize : Size;
    }

    public long HeaderOffset { get; private init; }
    public string BundleId { get; private init; } = "";
    public IReadOnlyList<Entry> Entries { get; private init; } = Array.Empty<Entry>();

    public Entry? Find(string name) =>
        Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.Ordinal));

    public static Bundle Read(byte[] file)
    {
        // Header dimulai dengan mayor 6, minor 0. Calon palsu di tengah file
        // biner itu banyak, jadi tiap calon dibuktikan dengan parse penuh.
        for (var i = 0; i + 12 < file.Length; i++)
        {
            if (file[i] != 6 || file[i + 1] != 0 || file[i + 2] != 0 || file[i + 3] != 0) continue;
            if (BitConverter.ToUInt32(file, i + 4) != 0) continue;
            var count = BitConverter.ToInt32(file, i + 8);
            if (count is < 10 or > 5000) continue;
            if (TryParse(file, i, count, out var bundle)) return bundle;
        }
        throw new InvalidDataException(
            "Manifest bundle single-file tidak ketemu. Format .NET mungkin berubah; " +
            "periksa Bundle.cs sebelum merilis.");
    }

    private static bool TryParse(byte[] file, int header, int count, out Bundle bundle)
    {
        bundle = null!;
        try
        {
            var i = header + 12;
            var id = ReadString(file, ref i);
            if (id.Length is < 4 or > 64 || id.Any(char.IsControl)) return false;
            i += 40; // deps offset+size, runtimeconfig offset+size, flags
            var entries = new List<Entry>(count);
            for (var k = 0; k < count; k++)
            {
                var offset = BitConverter.ToInt64(file, i);
                var size = BitConverter.ToInt64(file, i + 8);
                var compressed = BitConverter.ToInt64(file, i + 16);
                i += 24;
                var type = file[i++];
                var name = ReadString(file, ref i);
                if (name.Length == 0 || name.Any(char.IsControl)) return false;
                if (offset < 0 || size < 0 || compressed < 0) return false;
                if (offset + (compressed > 0 ? compressed : size) > header) return false;
                entries.Add(new Entry(offset, size, compressed, type, name));
            }
            // Bukti yang menentukan: manifest asli berakhir persis di EOF.
            if (i != file.Length) return false;
            bundle = new Bundle { HeaderOffset = header, BundleId = id, Entries = entries };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadString(byte[] file, ref int i)
    {
        var length = 0;
        var shift = 0;
        while (true)
        {
            var b = file[i++];
            length |= (b & 0x7F) << shift;
            if (b < 0x80) break;
            shift += 7;
            if (shift > 28) throw new InvalidDataException("Panjang string bundle tidak masuk akal.");
        }
        if (length < 0 || i + length > file.Length) throw new InvalidDataException("String bundle melewati EOF.");
        var s = Encoding.UTF8.GetString(file, i, length);
        i += length;
        return s;
    }

    /// <summary>Isi asli satu entri, didekompresi kalau perlu.</summary>
    public static byte[] ReadEntry(byte[] file, Entry entry)
    {
        if (entry.CompressedSize <= 0)
            return file.AsSpan((int)entry.Offset, (int)entry.Size).ToArray();

        using var input = new MemoryStream(file, (int)entry.Offset, (int)entry.CompressedSize);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream((int)entry.Size);
        deflate.CopyTo(output);
        var bytes = output.ToArray();
        if (bytes.LongLength != entry.Size)
            throw new InvalidDataException(
                $"Entri bundle {entry.Name} jadi {bytes.Length} byte, manifest bilang {entry.Size}.");
        return bytes;
    }
}
