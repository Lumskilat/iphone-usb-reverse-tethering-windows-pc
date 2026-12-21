using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UsbShareSetup;

/// <summary>
/// Payload yang dibawa setup, dan cara dia jadi kecil tanpa jadi rapuh.
///
/// Aplikasi dan setup sama-sama WPF mandiri satu file dari runtime .NET yang
/// sama, jadi dari 383 file di dalam USBShare.exe, hanya USBShare.dll,
/// deps.json, dan runtimeconfig-nya yang benar-benar milik aplikasi. Sisanya
/// runtime, identik byte demi byte dengan yang sudah ada di dalam setup ini.
/// Payload karena itu berbentuk resep rakitan:
///
///   segmen blob    byte yang benar-benar dibawa (apphost aplikasi, file
///                  milik aplikasi, manifest bundle-nya)
///   segmen bundle  nama entri di bundle setup sendiri, dibaca dari exe yang
///                  sedang jalan saat memasang
///   celah          penyelarasan nol antar file, tidak perlu dibawa
///
/// Hasil rakitannya dicocokkan SHA-256-nya dengan payload.json yang ditulis
/// build-release.ps1 sesudah self-test aplikasi lulus. Itu jangkarnya: kalau
/// runtime-nya pernah berbeda, format bundle berubah, atau satu byte saja
/// meleset, pemasangan gagal di folder staging dan tidak ada yang mengaku
/// terpasang. Mode --verify-payload menjalankan rakitan yang sama saat build,
/// jadi kegagalan seperti itu ketahuan di PC pembuatnya, bukan di PC orang.
/// </summary>
public sealed class Payload
{
    public sealed class FileItem
    {
        public string Name { get; set; } = "";
        public long Bytes { get; set; }
        public string Sha256 { get; set; } = "";
        public string? Blob { get; set; }
    }

    public sealed class Segment
    {
        public long Offset { get; set; }
        public long Size { get; set; }
        public string? Blob { get; set; }
        public string? BundleEntry { get; set; }
    }

    public sealed class Manifest
    {
        public string Product { get; set; } = "USB Share";
        public string Version { get; set; } = "";
        public string Publisher { get; set; } = "Lumskilat";
        public string SupportUrl { get; set; } = "";
        public string OriginalUrl { get; set; } = "";
        public string Exe { get; set; } = "USBShare.exe";
        public long UncompressedBytes { get; set; }
        public List<FileItem> Files { get; set; } = new();
        public List<Segment> ExeSegments { get; set; } = new();
        public int SharedEntries { get; set; }
        public long SharedBytes { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly ZipArchive _zip;
    public Manifest Info { get; }

    private Payload(ZipArchive zip, Manifest info)
    {
        _zip = zip;
        Info = info;
    }

    public static Payload? OpenEmbedded()
    {
        var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("UsbShareSetup.payload.zip");
        if (stream is null) return null;
        var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.GetEntry("manifest.json")
                    ?? throw new InvalidDataException("Payload tanpa manifest.json.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        var info = JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd(), Json)
                   ?? throw new InvalidDataException("Manifest payload kosong.");
        return new Payload(zip, info);
    }

    public static string LicenseText()
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("UsbShareSetup.LICENSE");
        if (stream is null) return "";
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd();
    }

    private byte[] Blob(string name)
    {
        var entry = _zip.GetEntry("blobs/" + name)
                    ?? throw new InvalidDataException($"Blob payload {name} hilang.");
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Menulis seluruh payload ke folder staging dan membuktikan tiap file
    /// dengan hash-nya. Kemajuan dilaporkan dalam byte sungguhan yang sudah
    /// ditulis, bukan animasi yang berpura-pura.
    /// </summary>
    public void ExtractTo(string directory, Action<long, long>? progress, Log log)
    {
        Directory.CreateDirectory(directory);
        var total = Info.UncompressedBytes;
        long done = 0;
        byte[]? self = null;
        Bundle? selfBundle = null;

        foreach (var file in Info.Files)
        {
            var path = Path.Combine(directory, file.Name);
            if (file.Name == Info.Exe)
            {
                self ??= File.ReadAllBytes(Environment.ProcessPath
                    ?? throw new InvalidOperationException("Path exe setup sendiri tidak diketahui."));
                selfBundle ??= Bundle.Read(self);
                log.Write($"Merakit {file.Name}: {Info.SharedEntries} file runtime dari bundle setup " +
                          $"({Info.SharedBytes / 1048576.0:0.0} MB), sisanya dari payload.");

                using var output = new FileStream(path, FileMode.Create, FileAccess.Write,
                    FileShare.None, 1 << 20);
                // Panjang penuh dulu: celah penyelarasan jadi nol dengan
                // sendirinya, persis seperti exe aslinya.
                output.SetLength(file.Bytes);
                foreach (var segment in Info.ExeSegments.OrderBy(s => s.Offset))
                {
                    byte[] bytes;
                    if (segment.Blob is not null) bytes = Blob(segment.Blob);
                    else
                    {
                        var entry = selfBundle.Find(segment.BundleEntry!)
                            ?? throw new InvalidDataException(
                                $"Entri runtime {segment.BundleEntry} tidak ada di setup ini. " +
                                "Setup dan payload mungkin dibangun dari runtime berbeda.");
                        bytes = Bundle.ReadEntry(self, entry);
                    }
                    if (bytes.LongLength != segment.Size)
                        throw new InvalidDataException(
                            $"Segmen {segment.Blob ?? segment.BundleEntry} {bytes.Length} byte, " +
                            $"resepnya bilang {segment.Size}.");
                    output.Position = segment.Offset;
                    output.Write(bytes, 0, bytes.Length);
                    done += segment.Size;
                    progress?.Invoke(Math.Min(done, total), total);
                }
            }
            else
            {
                File.WriteAllBytes(path, Blob(file.Blob!));
                done += file.Bytes;
                progress?.Invoke(Math.Min(done, total), total);
            }

            var hash = Sha256OfFile(path);
            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"{file.Name} tidak cocok dengan hash payload.json " +
                    $"(dapat {hash[..12]}…, harusnya {file.Sha256[..12]}…). Pemasangan dibatalkan.");
            log.Write($"  {file.Name}  {file.Bytes} byte  sha256 cocok");
        }
        progress?.Invoke(total, total);
    }

    public static string Sha256OfFile(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static string Sha256Of(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // --- Alat build ---------------------------------------------------------

    /// <summary>
    /// --make-payload: dijalankan oleh setup yang baru di-publish tanpa
    /// payload, membandingkan bundle-nya sendiri dengan USBShare.exe di zip
    /// payload. Sengaja exe ini juga yang mengerjakan, bukan script terpisah,
    /// supaya pembaca bundle yang dipakai membangun dan yang dipakai memasang
    /// tidak bisa berbeda pendapat.
    /// </summary>
    public static int MakeDelta(Options o, Log log)
    {
        if (o.PayloadZip is null || o.PayloadJson is null || o.Out is null)
        {
            log.Write("--make-payload butuh --payload-zip=, --payload-json=, dan --out=.");
            return 1;
        }

        using var json = JsonDocument.Parse(File.ReadAllText(o.PayloadJson));
        var root = json.RootElement;
        var manifest = new Manifest
        {
            Product = root.GetProperty("product").GetString() ?? "USB Share",
            Version = root.GetProperty("version").GetString() ?? "",
            Publisher = root.GetProperty("publisher").GetString() ?? "Lumskilat",
            SupportUrl = root.GetProperty("supportUrl").GetString() ?? "",
            OriginalUrl = root.GetProperty("originalUrl").GetString() ?? "",
            Exe = root.GetProperty("exe").GetString() ?? "USBShare.exe",
            UncompressedBytes = root.GetProperty("uncompressedBytes").GetInt64(),
        };
        var declared = root.GetProperty("files").EnumerateArray().Select(f => new FileItem
        {
            Name = f.GetProperty("name").GetString()!,
            Bytes = f.GetProperty("bytes").GetInt64(),
            Sha256 = f.GetProperty("sha256").GetString()!,
        }).ToList();

        using var source = ZipFile.OpenRead(o.PayloadZip);
        var blobs = new Dictionary<string, byte[]>();
        byte[]? exe = null;

        foreach (var file in declared)
        {
            var entry = source.Entries.FirstOrDefault(e =>
                            string.Equals(e.Name, file.Name, StringComparison.Ordinal))
                        ?? throw new InvalidDataException($"{file.Name} tidak ada di zip payload.");
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var bytes = ms.ToArray();
            // Zip-nya dibuktikan terhadap payload.json sebelum satu byte pun
            // dipakai. Payload basi atau tertukar berhenti di sini.
            if (bytes.LongLength != file.Bytes || Sha256Of(bytes) != file.Sha256)
                throw new InvalidDataException(
                    $"{file.Name} di zip tidak cocok dengan payload.json. Bangun ulang payload-nya.");
            if (file.Name == manifest.Exe) exe = bytes;
            else
            {
                file.Blob = file.Name;
                blobs[file.Name] = bytes;
            }
            manifest.Files.Add(file);
        }
        if (exe is null) throw new InvalidDataException("Exe payload tidak ketemu.");

        var selfPath = Environment.ProcessPath!;
        var self = File.ReadAllBytes(selfPath);
        var appBundle = Bundle.Read(exe);
        var selfBundle = Bundle.Read(self);
        log.Write($"Bundle aplikasi {appBundle.Entries.Count} entri, setup {selfBundle.Entries.Count} entri.");

        var covered = new List<(long Start, long End)>();
        var blobIndex = 0;
        string AddBlob(byte[] bytes, string hint)
        {
            var name = $"{blobIndex++:D3}-{hint}";
            blobs[name] = bytes;
            return name;
        }

        void AddSegment(long offset, byte[]? bytes, string? bundleEntry, long size, string hint)
        {
            manifest.ExeSegments.Add(new Segment
            {
                Offset = offset,
                Size = size,
                Blob = bytes is null ? null : AddBlob(bytes, hint),
                BundleEntry = bundleEntry,
            });
            covered.Add((offset, offset + size));
        }

        // Apphost aplikasi, utuh: dia membawa ikon, metadata versi, dan letak
        // manifest bundle-nya sendiri.
        var firstEntry = appBundle.Entries.Min(e => e.Offset);
        AddSegment(0, exe[..(int)firstEntry], null, firstEntry, "apphost.bin");

        foreach (var entry in appBundle.Entries)
        {
            var appBytes = Bundle.ReadEntry(exe, entry);
            var mine = selfBundle.Find(entry.Name);
            // Nama sama belum cukup. Yang dibagi hanya yang byte-nya identik,
            // diperiksa di sini, bukan diandaikan dari versi runtime-nya.
            if (mine is not null && mine.Size == entry.Size &&
                Bundle.ReadEntry(self, mine).AsSpan().SequenceEqual(appBytes))
            {
                AddSegment(entry.Offset, null, entry.Name, entry.Size, "");
                manifest.SharedEntries++;
                manifest.SharedBytes += entry.Size;
            }
            else
            {
                var hint = entry.Name.Replace('/', '_').Replace('\\', '_');
                AddSegment(entry.Offset, appBytes, null, entry.Size, hint);
                log.Write($"  dibawa sendiri: {entry.Name} ({entry.Size} byte)");
            }
        }

        // Manifest bundle aplikasi, apa adanya di akhir file.
        AddSegment(appBundle.HeaderOffset, exe[(int)appBundle.HeaderOffset..], null,
            exe.LongLength - appBundle.HeaderOffset, "bundle-manifest.bin");

        // Celah antar file seharusnya nol semua (penyelarasan). Kalau suatu
        // hari tidak, celahnya ikut dibawa daripada diam-diam jadi nol.
        covered.Sort();
        long cursor = 0;
        foreach (var (start, end) in covered)
        {
            if (start > cursor && exe.AsSpan((int)cursor, (int)(start - cursor)).ContainsAnyExcept((byte)0))
                AddSegment(cursor, exe[(int)cursor..(int)start], null, start - cursor, "celah.bin");
            cursor = Math.Max(cursor, end);
        }
        if (cursor != exe.LongLength)
            throw new InvalidDataException($"Resep rakitan berhenti di {cursor}, exe-nya {exe.Length}.");

        if (File.Exists(o.Out)) File.Delete(o.Out);
        using (var zip = ZipFile.Open(o.Out, ZipArchiveMode.Create))
        {
            var m = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using (var w = new StreamWriter(m.Open(), Encoding.UTF8))
                w.Write(JsonSerializer.Serialize(manifest, Json));
            foreach (var (name, bytes) in blobs)
            {
                var entry = zip.CreateEntry("blobs/" + name, CompressionLevel.Optimal);
                using var s = entry.Open();
                s.Write(bytes, 0, bytes.Length);
            }
        }

        var size = new FileInfo(o.Out).Length;
        log.Write($"Payload delta {manifest.Version}: {size} byte ({size / 1048576.0:0.00} MB), " +
                  $"{manifest.SharedEntries} entri runtime dibagi " +
                  $"({manifest.SharedBytes / 1048576.0:0.0} MB), {blobs.Count} blob dibawa.");
        return 0;
    }

    /// <summary>
    /// --verify-payload: merakit payload tertanam ke Temp, mencocokkan semua
    /// hash, lalu menghapusnya. Script build menjalankannya pada setup final,
    /// jadi exe yang dikirim sudah membuktikan dia bisa menghasilkan aplikasi
    /// persis yang diuji.
    /// </summary>
    public static int Verify(Log log)
    {
        var payload = OpenEmbedded();
        if (payload is null)
        {
            log.Write("Setup ini tidak membawa payload (build dev).");
            return 1;
        }
        var dir = Path.Combine(Path.GetTempPath(), "usbshare-verify-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            payload.ExtractTo(dir, null, log);
            log.Write($"Payload {payload.Info.Version} terakit utuh dan semua SHA-256 cocok.");
            return 0;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* Temp, biar saja */ }
        }
    }
}
