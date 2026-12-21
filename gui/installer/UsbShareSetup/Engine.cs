using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using UsbShare.Core;

namespace UsbShareSetup;

/// <summary>
/// Kerja sungguhannya: memasang dan mencopot. Jendelanya hanya menanyakan dan
/// melaporkan; semua keputusan yang menyentuh disk dan registry ada di sini,
/// jadi mode senyap dan mode interaktif menjalankan urutan yang persis sama.
///
/// Urutan uninstall-nya meniru yang dibuktikan uji Inno pada 1.2.0 dan 1.3.0,
/// karena urutan itu yang membuat "bersih" benar: driver ditanyakan sebelum
/// apa pun ditutup, aplikasi ditutup berdasarkan path persis, driver dicopot
/// sebelum file hilang, data semua profil dihapus, lalu folder aplikasi,
/// shortcut, dan registry. Lihat packaging\INSTALLER-NOTES.md.
/// </summary>
public static class Engine
{
    public const string Product = "USB Share";
    public const string AppExe = "USBShare.exe";
    public const string UninstallerExe = "USBShare-Uninstall.exe";

    /// <summary>
    /// Kunci registry yang sama persis dengan Inno 1.2.0/1.3.0, termasuk
    /// akhiran _is1-nya. Kunci baru berarti PC yang pernah memasang versi lama
    /// menampilkan dua "USB Share" di daftar aplikasi, dan uninstaller lama
    /// masih menunjuk folder yang isinya sudah diganti setup ini.
    /// </summary>
    public const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{69B17B49-07C0-460D-8081-0FDF085875EA}_is1";

    public const string DriverServiceKey = @"SYSTEM\CurrentControlSet\Services\libusb0";

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Product);

    /// <summary>Start Menu bersama, karena pemasangannya per-mesin.</summary>
    public static string StartMenuGroup => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Product);

    /// <summary>Desktop bersama. Shortcut-nya bukan di desktop user yang mencopot.</summary>
    public static string DesktopShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        Product + ".lnk");

    public sealed record Existing(string Directory, string Version);

    public static Existing? FindExisting()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
            if (key is null) return null;
            var dir = (key.GetValue("InstallLocation") as string)?.TrimEnd('\\', '/');
            if (string.IsNullOrWhiteSpace(dir)) return null;
            return new Existing(dir, key.GetValue("DisplayVersion") as string ?? "");
        }
        catch
        {
            return null;
        }
    }

    public static bool DriverInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(DriverServiceKey);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Apakah driver dicopot, dari keadaannya. Fungsi murni supaya self-test
    /// bisa memeriksa jalur driver tanpa memasang driver sungguhan di PC
    /// siapa pun: tidak ada driver berarti tidak ada pertanyaan, dan senyap
    /// hanya mencopot kalau /REMOVEDRIVER=1 persis.
    /// </summary>
    public static bool ShouldRemoveDriver(bool driverPresent, bool silent, bool flag, bool userSaidYes) =>
        driverPresent && (silent ? flag : userSaidYes);

    public static bool IsUsableDirectory(string? path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var full = Path.GetFullPath(path.Trim().Trim('"'));
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root) || root.Length < 3) return false; // harus drive lokal
            if (string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return false; // akar drive bukan folder aplikasi
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (full.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, windows, StringComparison.OrdinalIgnoreCase))
                return false;
            normalized = full.TrimEnd('\\');
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static long FreeBytes(string directory)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(directory))!;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return long.MaxValue;
        }
    }

    /// <summary>Ukuran terpasang sungguhan: payload plus uninstaller-nya.</summary>
    public static long InstalledBytes(Payload payload) =>
        payload.Info.UncompressedBytes + new FileInfo(Environment.ProcessPath!).Length;

    public sealed class Progress
    {
        public string StageKey = "StagePrepare";
        public double Fraction;
    }

    // --- Pasang -------------------------------------------------------------

    public static void Install(Payload payload, string directory, bool startMenu, bool desktop,
        Log log, Action<string, double>? report = null)
    {
        if (!IsUsableDirectory(directory, out var target))
            throw new ArgumentException($"Folder pemasangan tidak bisa dipakai: {directory}");

        var needed = InstalledBytes(payload);
        if (FreeBytes(target) < needed + 64L * 1024 * 1024)
            throw new IOException($"Ruang disk di {Path.GetPathRoot(target)} tidak cukup untuk {needed} byte.");

        var existing = FindExisting();
        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        var token = Guid.NewGuid().ToString("N")[..8];
        var staging = Path.Combine(parent, $".USBShare-staging-{token}");
        string? backup = null;
        var swapped = false;
        var shortcutsMade = new List<string>();

        log.Write($"Memasang USB Share {payload.Info.Version} ke {target} " +
                  $"(startmenu={startMenu} desktop={desktop} lama={existing?.Version ?? "-"} di {existing?.Directory ?? "-"})");

        try
        {
            report?.Invoke("StageCloseApp", 0.02);
            CloseInstalledApp(target, log);
            if (existing is not null &&
                !string.Equals(existing.Directory, target, StringComparison.OrdinalIgnoreCase))
                CloseInstalledApp(existing.Directory, log);

            // Dirakit di samping tujuannya, di drive yang sama, supaya langkah
            // terakhirnya cuma ganti nama folder. Pemasangan yang gagal di
            // tengah karena itu tidak pernah meninggalkan setengah aplikasi di
            // folder yang dilihat Windows.
            report?.Invoke("StageExtract", 0.04);
            payload.ExtractTo(staging,
                (done, total) => report?.Invoke("StageExtract", 0.04 + 0.78 * done / Math.Max(1, total)),
                log);

            // Uninstaller-nya exe yang sama dengan mode --uninstall. Satu
            // codebase, satu wajah glass, dan tidak ada uninstaller kedua yang
            // bisa ketinggalan perbaikannya. Harganya ukuran: dia WPF mandiri,
            // jadi folder terpasang lebih besar daripada zaman Inno.
            File.Copy(Environment.ProcessPath!, Path.Combine(staging, UninstallerExe), true);
            log.Write($"  {UninstallerExe}  {new FileInfo(Path.Combine(staging, UninstallerExe)).Length} byte");

            report?.Invoke("StageSwap", 0.86);
            backup = SwapIn(staging, target, token, log);
            swapped = true;

            report?.Invoke("StageShortcuts", 0.92);
            if (startMenu)
            {
                Directory.CreateDirectory(StartMenuGroup);
                var link = Path.Combine(StartMenuGroup, Product + ".lnk");
                Shortcut.Create(link, Path.Combine(target, AppExe), target,
                    "Internet PC dibagi ke iPhone lewat kabel USB");
                shortcutsMade.Add(link);
                log.Write($"Shortcut Start Menu: {link}");
            }
            else
            {
                // Upgrade yang melepas centangnya harus benar-benar melepas
                // shortcut lama, bukan membiarkannya menunjuk versi baru.
                DeleteQuietly(StartMenuGroup, log, tree: true);
            }

            if (desktop)
            {
                Shortcut.Create(DesktopShortcut, Path.Combine(target, AppExe), target,
                    "Internet PC dibagi ke iPhone lewat kabel USB");
                shortcutsMade.Add(DesktopShortcut);
                log.Write($"Shortcut desktop bersama: {DesktopShortcut}");
            }
            else DeleteQuietly(DesktopShortcut, log);

            report?.Invoke("StageRegistry", 0.97);
            WriteRegistry(payload, target, needed, log);

            // Baru sekarang yang lama boleh pergi. File buatan sendiri di
            // folder lama dipindahkan dulu; sisa installer lama tidak.
            if (backup is not null)
            {
                PreserveExtras(backup, target, log);
                DeleteQuietly(backup, log, tree: true);
            }
            if (existing is not null &&
                !string.Equals(existing.Directory, target, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(existing.Directory))
            {
                log.Write($"Pemasangan lama di {existing.Directory} dihapus; yang berlaku sekarang {target}.");
                PreserveExtras(existing.Directory, target, log);
                DeleteQuietly(existing.Directory, log, tree: true);
            }

            report?.Invoke("StageDone", 1.0);
            log.Write($"Terpasang: {target}  versi {payload.Info.Version}  {needed} byte. " +
                      "Data user tidak disentuh, driver tidak dipasang.");
        }
        catch (Exception ex)
        {
            log.Write($"GAGAL: {ex.Message}");
            // Rollback yang jujur. Kalau foldernya sudah tertukar, kembalikan
            // yang lama; kalau belum, tujuannya memang belum pernah berubah.
            try
            {
                if (swapped)
                {
                    foreach (var link in shortcutsMade) DeleteQuietly(link, log);
                    DeleteQuietly(target, log, tree: true);
                    if (backup is not null && Directory.Exists(backup))
                    {
                        Directory.Move(backup, target);
                        log.Write("Folder lama dikembalikan apa adanya.");
                    }
                }
                DeleteQuietly(staging, log, tree: true);
            }
            catch (Exception rollback)
            {
                log.Write($"Rollback juga gagal: {rollback.Message}");
            }
            throw;
        }
    }

    /// <summary>
    /// Menukar folder staging jadi folder aplikasi, dan mengembalikan path
    /// cadangan yang lama (atau null kalau memang belum ada). Dipisah supaya
    /// self-test bisa membuktikan tukaran dan pengembaliannya di Temp.
    /// </summary>
    public static string? SwapIn(string staging, string target, string token, Log log)
    {
        string? backup = null;
        if (Directory.Exists(target))
        {
            backup = Path.Combine(Path.GetDirectoryName(target)!, $".USBShare-old-{token}");
            Directory.Move(target, backup);
        }
        try
        {
            Directory.Move(staging, target);
        }
        catch
        {
            if (backup is not null && !Directory.Exists(target)) Directory.Move(backup, target);
            throw;
        }
        log.Write(backup is null
            ? "Folder aplikasi baru ditaruh di tempatnya."
            : "Folder aplikasi ditukar; yang lama masih disimpan sampai registry-nya beres.");
        return backup;
    }

    private static readonly string[] KnownAppFiles =
    {
        AppExe, UninstallerExe, "LICENSE", "THIRD_PARTY_NOTICES.md", "README.md",
        // Sisa Inno 1.2.0/1.3.0. Uninstaller lama yang tertinggal di folder
        // baru akan menghapus versi yang bukan miliknya kalau dijalankan.
        "unins000.exe", "unins000.dat", "unins001.exe", "unins001.dat",
    };

    public static void PreserveExtras(string oldDirectory, string target, Log log)
    {
        if (!Directory.Exists(oldDirectory)) return;
        foreach (var entry in Directory.EnumerateFileSystemEntries(oldDirectory))
        {
            var name = Path.GetFileName(entry);
            if (KnownAppFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var destination = Path.Combine(target, name);
            if (File.Exists(destination) || Directory.Exists(destination)) continue;
            try
            {
                if (Directory.Exists(entry)) Directory.Move(entry, destination);
                else File.Move(entry, destination);
                log.Write($"  file buatan sendiri dipertahankan: {name}");
            }
            catch (Exception ex)
            {
                log.Write($"  {name} tidak bisa dipindahkan ({ex.Message}); dia ikut terhapus.");
            }
        }
    }

    public static Dictionary<string, object> RegistryValues(string version, string directory, long installedBytes)
    {
        var uninstaller = Path.Combine(directory, UninstallerExe);
        return new Dictionary<string, object>
        {
            ["DisplayName"] = Product,
            ["DisplayVersion"] = version,
            ["Publisher"] = Credits.ForkAuthor,
            ["URLInfoAbout"] = Credits.ForkRepoUrl,
            ["HelpLink"] = Credits.ForkRepoUrl,
            ["URLUpdateInfo"] = Credits.ForkRepoUrl + "/releases",
            ["InstallLocation"] = directory + "\\",
            ["DisplayIcon"] = Path.Combine(directory, AppExe),
            ["UninstallString"] = Options.Quote(uninstaller) + " --uninstall",
            // Ini yang dipakai alat manajemen, jadi dia harus benar-benar
            // senyap: tanpa jendela, tanpa kotak pesan, dan tanpa menyentuh
            // driver kecuali /REMOVEDRIVER=1 ditambahkan sendiri.
            ["QuietUninstallString"] = Options.Quote(uninstaller) +
                                       " --uninstall /VERYSILENT /SUPPRESSMSGBOXES",
            ["EstimatedSize"] = (int)(installedBytes / 1024),
            ["InstallDate"] = DateTime.Now.ToString("yyyyMMdd"),
            ["NoModify"] = 1,
            ["NoRepair"] = 1,
            ["Comments"] = "Internet PC dibagi ke iPhone lewat kabel USB. " +
                           $"Proyek asli {Credits.OriginalAuthor} (dulu {Credits.OriginalAuthorFormerName}), " +
                           $"versi PC ini fork {Credits.ForkAuthor}. MIT.",
        };
    }

    private static void WriteRegistry(Payload payload, string directory, long installedBytes, Log log)
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey)
                        ?? throw new IOException("Kunci registry uninstall tidak bisa dibuat.");
        // Nilai lama milik Inno (Inno Setup: App Path dan kawan-kawannya)
        // dibuang, karena dia menyebut uninstaller yang sudah tidak ada.
        foreach (var name in key.GetValueNames()) key.DeleteValue(name, false);
        foreach (var (name, value) in RegistryValues(payload.Info.Version, directory, installedBytes))
        {
            if (value is int number) key.SetValue(name, number, RegistryValueKind.DWord);
            else key.SetValue(name, value.ToString()!, RegistryValueKind.String);
        }
        log.Write($@"Registry: HKLM\{UninstallKey}");
    }

    // --- Copot --------------------------------------------------------------

    public sealed record UninstallResult(bool DriverFailed, string DriverCode);

    public static UninstallResult Uninstall(string directory, string version, bool removeDriver,
        bool silent, Log log, Action<string, double>? report = null)
    {
        var target = directory.TrimEnd('\\', '/');
        log.Write($"Mencopot USB Share {version} dari {target} (driver={removeDriver} senyap={silent})");

        report?.Invoke("StageCloseApp", 0.05);
        CloseInstalledApp(target, log);

        var driverFailed = false;
        var driverCode = "";
        if (removeDriver)
        {
            report?.Invoke("StageDriver", 0.15);
            (driverFailed, driverCode) = RemoveDriver(target, version, log);
        }

        report?.Invoke("StageData", 0.45);
        DeleteAllData(log);

        report?.Invoke("StageFiles", 0.75);
        // Sapu utuh, termasuk file buatan sendiri dan shortcut desktop
        // bersama. "Bersih" tidak boleh bergantung pada kesopanan masa lalu.
        DeleteQuietly(DesktopShortcut, log);
        DeleteQuietly(StartMenuGroup, log, tree: true);
        DeleteTreeWithRetry(target, log);

        report?.Invoke("StageRegistry", 0.95);
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            log.Write($@"Registry dihapus: HKLM\{UninstallKey}");
        }
        catch (Exception ex)
        {
            log.Write($"Entri registry tidak terhapus: {ex.Message}");
            throw;
        }

        report?.Invoke("StageDone", 1.0);
        log.Write("Bersih: folder aplikasi, kedua shortcut, registry, data semua profil, dan sisa Temp hilang.");
        return new UninstallResult(driverFailed, driverCode);
    }

    private static (bool Failed, string Code) RemoveDriver(string directory, string version, Log log)
    {
        // Aplikasinya mungkin belum pernah dibuka di PC ini, jadi engine-nya
        // dikeluarkan dulu lewat mode yang memang disediakan untuk itu.
        var exe = Path.Combine(directory, AppExe);
        if (File.Exists(exe)) RunHidden(exe, "--extract-engine", log, 120_000);

        var script = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UsbShare", "engine", version, "Uninstall.ps1");
        if (!File.Exists(script))
        {
            log.Write($"Uninstall.ps1 tidak ketemu di {script}; driver ditinggalkan, sisanya tetap dibersihkan.");
            return (true, "engine");
        }

        var driverLog = Path.Combine(Path.GetTempPath(), "usbshare-driver-uninstall.log");
        // <NUL itu wajib: Uninstall.ps1 mengakhiri dirinya dengan "press any
        // key" kalau stdin bukan alihan, dan konsol tersembunyi yang menunggu
        // tombol akan menggantung selamanya.
        var cmd = $"/C powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{script}\" " +
                  $"<NUL >\"{driverLog}\" 2>&1";
        var code = RunHidden(Path.Combine(Environment.SystemDirectory, "cmd.exe"), cmd, log, 600_000);
        log.Write($"Uninstall.ps1 selesai dengan kode {code}.");
        return code == 0 ? (false, "") : (true, code.ToString());
    }

    private static int RunHidden(string file, string arguments, Log log, int timeoutMs)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return -1;
            if (!process.WaitForExit(timeoutMs))
            {
                log.Write($"{Path.GetFileName(file)} tidak selesai dalam {timeoutMs / 1000} detik; dia dihentikan.");
                try { process.Kill(true); } catch { /* sudah pergi */ }
                return -2;
            }
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            log.Write($"{Path.GetFileName(file)} tidak bisa dijalankan: {ex.Message}");
            return -1;
        }
    }

    /// <summary>
    /// Hanya proses dari folder yang sedang dipasang atau dicopot. Salinan
    /// portable atau build dev di tempat lain bukan urusan setup ini, dan
    /// taskkill /IM akan membunuh ketiganya tanpa membedakan.
    /// </summary>
    public static void CloseInstalledApp(string directory, Log log)
    {
        var exe = Path.Combine(directory.TrimEnd('\\'), AppExe);
        foreach (var process in Process.GetProcessesByName("USBShare"))
        {
            using (process)
            {
                string? path = null;
                try { path = process.MainModule?.FileName; }
                catch { /* proses lain yang tidak boleh kita lihat; bukan urusan kita */ }
                if (!string.Equals(path, exe, StringComparison.OrdinalIgnoreCase)) continue;

                log.Write($"Menutup USB Share pid {process.Id} dari {exe}");
                var closed = false;
                try { closed = process.CloseMainWindow(); } catch { /* tanpa jendela */ }
                if (closed && process.WaitForExit(1500)) continue;
                try
                {
                    process.Kill(true);
                    process.WaitForExit(5000);
                }
                catch (Exception ex)
                {
                    log.Write($"  pid {process.Id} tidak mau pergi: {ex.Message}");
                }
            }
        }
    }

    // Pola Temp milik aplikasi ini, diperiksa dari kodenya di
    // INSTALLER-NOTES.md. Jangan dilebarkan: Temp orang lain bukan milik kita.
    public static readonly string[] TempPatterns =
    {
        "usbshare-mode-*", "usbshare-setup-*", "usbshare-selftest.log",
        "usbshare.png", "usbshare-driver-uninstall.log",
        "libusb-win32-bin-1.4.0.2.zip", "USBShare-Setup.log",
    };

    public static readonly string[] TempTrees =
    {
        @".net\USBShare", @".net\USBShare-Portable",
        // Ekstraksi native setup dan uninstaller-nya sendiri. Inno tidak
        // punya ini; setup WPF mandiri punya, jadi bersih harus termasuk ini.
        @".net\USBShare-Setup", @".net\USBShare-Uninstall",
        "libusb-win32-bin-1.4.0.2",
    };

    public static void DeleteDataForLocal(string localDirectory, Log log)
    {
        DeleteQuietly(Path.Combine(localDirectory, "UsbShare"), log, tree: true);
        var temp = Path.Combine(localDirectory, "Temp");
        if (!Directory.Exists(temp)) return;
        foreach (var tree in TempTrees) DeleteQuietly(Path.Combine(temp, tree), log, tree: true);
        // Salinan Temp uninstaller dari pencopotan sebelumnya yang mungkin
        // tertinggal, plus ekstraksi .NET-nya yang namanya ikut nama file itu.
        foreach (var stale in SafeEnumerate(temp, "USBShare-Uninstall-*.exe"))
            if (!string.Equals(stale, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                DeleteQuietly(stale, log);
        var dotnet = Path.Combine(temp, ".net");
        if (Directory.Exists(dotnet))
            foreach (var stale in SafeEnumerateDirectories(dotnet, "USBShare-Uninstall-*"))
                if (!IsOwnExtraction(stale)) DeleteQuietly(stale, log, tree: true);
        foreach (var pattern in TempPatterns)
            foreach (var file in SafeEnumerate(temp, pattern))
                DeleteQuietly(file, log);
    }

    private static bool IsOwnExtraction(string directory)
    {
        var own = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
        return string.Equals(Path.GetFileName(directory), own, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SafeEnumerate(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string dir, string pattern)
    {
        try { return Directory.EnumerateDirectories(dir, pattern).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    public static void DeleteAllData(Log log)
    {
        DeleteDataForLocal(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), log);
        // Pemasangan per-mesin, jadi datanya bisa ada di profil siapa pun yang
        // pernah membukanya, termasuk administrator lain yang menyetujui UAC.
        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Users");
        if (!Directory.Exists(users)) return;
        foreach (var profile in SafeEnumerateDirectories(users, "*"))
            DeleteDataForLocal(Path.Combine(profile, "AppData", "Local"), log);
    }

    public static void DeleteQuietly(string path, Log log, bool tree = false)
    {
        try
        {
            if (tree && Directory.Exists(path))
            {
                ClearReadOnly(path);
                Directory.Delete(path, true);
                log.Write($"  dihapus: {path}");
            }
            else if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                log.Write($"  dihapus: {path}");
            }
        }
        catch (Exception ex)
        {
            log.Write($"  TIDAK terhapus: {path} ({ex.Message})");
        }
    }

    private static void DeleteTreeWithRetry(string path, Log log)
    {
        // Proses yang baru ditutup kadang masih memegang handle sebentar.
        for (var attempt = 0; attempt < 10 && Directory.Exists(path); attempt++)
        {
            DeleteQuietly(path, log, tree: true);
            if (!Directory.Exists(path)) return;
            Thread.Sleep(400);
        }
        if (Directory.Exists(path))
            throw new IOException($"Folder aplikasi {path} tidak bisa dihapus. " +
                                  "Mungkin ada program lain yang masih memegang file di dalamnya.");
    }

    private static void ClearReadOnly(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var attributes = File.GetAttributes(file);
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch { /* penghapusannya sendiri yang akan melaporkan */ }
    }

    /// <summary>
    /// Penghapusan salinan Temp uninstaller itu sendiri, sesudah proses ini
    /// pergi. Proses anak yang menunggu, bukan MoveFileEx tunda-sampai-restart:
    /// "bersih sesudah restart berikutnya" bukan bersih.
    /// </summary>
    public static void ScheduleSelfDeletion(string? defaultLogToRemove)
    {
        var self = Environment.ProcessPath;
        if (self is null) return;
        var extraction = Path.Combine(Path.GetTempPath(), ".net",
            Path.GetFileNameWithoutExtension(self));
        var command = new StringBuilder("/C ping 127.0.0.1 -n 3 >NUL");
        command.Append($" & del /F /Q \"{self}\"");
        command.Append($" & rmdir /S /Q \"{extraction}\"");
        if (defaultLogToRemove is not null) command.Append($" & del /F /Q \"{defaultLogToRemove}\"");
        // Sekali lagi, untuk antivirus yang memegang file-nya sebentar.
        command.Append($" & ping 127.0.0.1 -n 3 >NUL & del /F /Q \"{self}\" & rmdir /S /Q \"{extraction}\"");
        try
        {
            Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), command.ToString())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        catch { /* sisa satu file di Temp lebih baik daripada crash saat keluar */ }
    }
}

/// <summary>Shortcut .lnk lewat IShellLink, tanpa paket dan tanpa WScript.</summary>
public static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
     Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath,
            IntPtr data, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int maxPath,
            out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
     Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file,
            [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }

    public static void Create(string linkPath, string target, string workingDirectory, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(workingDirectory);
        link.SetDescription(description);
        link.SetIconLocation(target, 0);
        ((IPersistFile)link).Save(linkPath, true);
        Marshal.FinalReleaseComObject(link);
    }
}
