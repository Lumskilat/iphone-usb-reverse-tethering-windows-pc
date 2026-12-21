using System.IO;
using System.Runtime.InteropServices;

namespace UsbShare.Core;

/// <summary>
/// Mode switch iPhone bawaan: panggilan libusb0.dll yang sama persis dengan
/// yang dilakukan iphone_mode.py lewat pyusb, tanpa Python di tengahnya.
///
/// Kenapa ini ada: Python plus pyusb adalah syarat luar yang paling mungkin
/// membuat orang lain menyerah, dan dia juga satu-satunya hal yang menghalangi
/// USBShare jadi satu .exe. Karena helper-nya hidup di dalam USBShare.exe
/// sendiri (mode tersembunyi --iphone-mode), versi portable nanti tinggal
/// menanam script engine; tidak ada interpreter yang perlu dibawa.
///
/// Kontraknya sengaja tidak berubah satu kata pun dari versi Python, supaya
/// engine tidak perlu belajar bahasa baru:
///   USBShare.exe --iphone-mode get
///   USBShare.exe --iphone-mode set 3
///   "GET_MODE 3:3:3:0" / "SET_MODE 3 -> [0] accepted"
///   exit 0 beres, 2 perangkat atau backend tidak terjangkau, 3 switch ditolak.
/// Satu subperintah tambahan, "devices", hanya untuk diagnostik: dia keluar 0
/// begitu libusb0.dll berhasil dimuat dan dienumerasi, walau tidak ada iPhone.
///
/// "get --wait=&lt;detik&gt;" menunggu di dalam proses ini: enumerasi libusb
/// diulang tiap 200 ms sampai iPhone menjawab GET_MODE atau batasnya habis.
/// Engine dulu memutarnya dari luar, satu proses .NET baru plus tidur tetap
/// satu detik per sampel, jadi filter yang kembali dalam 300 ms baru
/// ketahuan beberapa detik kemudian. usb_find_devices memang dibuat untuk
/// dipanggil berulang - dia membandingkan daftar perangkat lama dan baru -
/// jadi memindai ulang dari proses yang sama bukan akal-akalan. "set" tidak
/// pernah menunggu: switch yang ditolak harus dilaporkan, bukan diulang
/// diam-diam di belakang engine.
///
/// Tanda tangan fungsi dan tata letak struct di bawah disalin dari
/// libusb-win32\include\lusb0_usb.h di project ini, termasuk pshpack1-nya.
/// Urutan mode switch-nya sendiri bukan urusan file ini; itu tetap milik
/// USB-Share.ps1 dan tidak diubah.
/// </summary>
public static class IphoneMode
{
    public const int ExitOk = 0;
    public const int ExitUnreachable = 2;
    public const int ExitRejected = 3;

    private const byte RequestType = 0xC0; // CTRL_IN | CTRL_TYPE_VENDOR | CTRL_RECIPIENT_DEVICE
    private const byte GetMode = 0x45;
    private const byte SetMode = 0x52;
    private const ushort AppleVendor = 0x05AC;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    /// <summary>Hasil penguraian argumen, dipisah supaya self-test bisa
    /// memeriksanya tanpa perangkat.</summary>
    public readonly record struct Command(string Verb, int? Mode, string? DllPath, double WaitSeconds = 0);

    /// <summary>
    /// Menerima argumen sesudah --iphone-mode. Seperti versi Python, apa pun
    /// yang bukan "set" dengan angka diperlakukan sebagai "get": engine tidak
    /// pernah mengirim bentuk lain, dan menolak bentuk aneh dengan error baru
    /// hanya akan membuat kontraknya beda.
    /// </summary>
    public static Command Parse(string[] args)
    {
        var rest = args.SkipWhile(a =>
            !a.Equals("--iphone-mode", StringComparison.OrdinalIgnoreCase)).Skip(1).ToArray();
        var dll = rest.FirstOrDefault(a =>
            a.StartsWith("--dll=", StringComparison.OrdinalIgnoreCase))?[6..];
        var plain = rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        // Batas tunggu hanya untuk get, dan dijepit supaya argumen yang salah
        // ketik tidak bisa menggantungkan helper ini selamanya.
        var waitText = rest.FirstOrDefault(a =>
            a.StartsWith("--wait=", StringComparison.OrdinalIgnoreCase))?[7..];
        var wait = double.TryParse(waitText, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 120)
            : 0;

        if (plain.Length >= 1 && plain[0].Equals("devices", StringComparison.OrdinalIgnoreCase))
            return new Command("devices", null, dll);
        if (plain.Length >= 2 && plain[0].Equals("set", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(plain[1], out var mode))
            return new Command("set", mode, dll);
        return new Command("get", null, dll, wait);
    }

    /// <summary>Pemetaan hasil SET_MODE ke exit code, murni supaya bisa diuji:
    /// diterima hanya kalau persis satu byte dan byte itu nol.</summary>
    public static int SetExitCode(int transferred, byte[] buffer) =>
        transferred == 1 && buffer.Length >= 1 && buffer[0] == 0 ? ExitOk : ExitRejected;

    public static int Run(string[] args)
    {
        // Aplikasi ini WinExe. Kalau PowerShell mengalihkan stdout, handle-nya
        // sudah warisan dan Console menuliskannya apa adanya (teruji di PC ini:
        // Start-Process -RedirectStandardOutput menangkap seluruh keluarannya).
        // AttachConsole hanya menutup kasus orang menjalankannya dari konsol
        // yang sudah terbuka, tempat WinExe tidak punya konsol sendiri.
        try { AttachConsole(-1); } catch { }
        var command = Parse(args);
        try
        {
            return RunCore(command);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"libusb0 backend failed: {ex.GetType().Name}: {ex.Message} " +
                              $"elevated={Elevation.IsElevated()}");
            return ExitUnreachable;
        }
    }

    private static int RunCore(Command command)
    {
        var dll = command.DllPath ?? FindDll();
        if (dll is null || !File.Exists(dll))
        {
            Console.WriteLine("libusb0 backend failed to load: dll=" +
                              (dll ?? "(not found next to USBShare.exe or its parents)") +
                              " exists=False elevated=" + Elevation.IsElevated());
            return ExitUnreachable;
        }

        using var lib = LibUsb.Load(dll);
        lib.Init();

        var deadline = DateTimeOffset.UtcNow.AddSeconds(command.WaitSeconds);
        while (true)
        {
            var (code, message) = Attempt(lib, command, dll);
            // Berhasil, atau memang tidak disuruh menunggu, atau waktunya
            // habis: ketiganya mencetak pesan yang sama persis dengan yang
            // dicetak versi sekali jalan. Percobaan yang gagal di tengah
            // penantian tidak dicetak, karena engine membaca keluaran ini
            // dan baris "tidak terjangkau" yang berulang hanya mengotori log.
            if (code == ExitOk || command.WaitSeconds <= 0 ||
                DateTimeOffset.UtcNow >= deadline)
            {
                Console.WriteLine(message);
                return code;
            }
            Thread.Sleep(200);
        }
    }

    /// <summary>Satu enumerasi penuh plus satu percobaan bicara ke iPhone.
    /// Mengembalikan pesan, bukan mencetaknya, supaya penantian bisa
    /// membuang percobaan yang belum berhasil tanpa meninggalkan jejak.</summary>
    private static (int Code, string Message) Attempt(LibUsb lib, Command command, string dll)
    {
        lib.FindBusses();
        lib.FindDevices();
        var devices = lib.Devices();

        if (command.Verb == "devices")
        {
            return (ExitOk,
                $"libusb0 sees {devices.Count} device(s) " +
                $"[{string.Join(", ", devices.Select(d => $"{d.Vendor:x4}:{d.Product:x4}"))}] " +
                $"dll={dll} elevated={Elevation.IsElevated()}");
        }

        var phone = devices.FirstOrDefault(d => d.Vendor == AppleVendor);
        if (phone.Pointer == IntPtr.Zero)
        {
            return (ExitUnreachable,
                "iPhone not reachable through libusb0 filter: " +
                $"libusb0 sees {devices.Count} device(s) " +
                $"[{string.Join(", ", devices.Select(d => $"{d.Vendor:x4}:{d.Product:x4}"))}] " +
                $"dll={dll} elevated={Elevation.IsElevated()}");
        }

        var handle = lib.Open(phone.Pointer);
        if (handle == IntPtr.Zero)
        {
            return (ExitUnreachable,
                $"iPhone found ({phone.Vendor:x4}:{phone.Product:x4}) but usb_open failed: " +
                $"{lib.LastError()} elevated={Elevation.IsElevated()}");
        }

        try
        {
            var current = new byte[4];
            var got = lib.ControlMsg(handle, RequestType, GetMode, 0, 0, current, 4, 1000);
            if (got < 0)
            {
                return (ExitUnreachable,
                    $"GET_MODE control transfer failed: {lib.LastError()} " +
                    $"elevated={Elevation.IsElevated()}");
            }
            var modeLine = "GET_MODE " + string.Join(":", current.Take(got));

            if (command.Verb != "set" || command.Mode is not { } mode) return (ExitOk, modeLine);

            var reply = new byte[1];
            var transferred = lib.ControlMsg(handle, RequestType, SetMode, 0, mode, reply, 1, 2000);
            var code = SetExitCode(transferred, reply);
            var shown = transferred > 0 ? "[" + string.Join(", ", reply.Take(transferred)) + "]" : "[]";
            return (code, modeLine + Environment.NewLine +
                $"SET_MODE {mode} -> {shown} " +
                (code == ExitOk
                    ? "accepted"
                    : "rejected (device not in initial mode?)" +
                      (transferred < 0 ? $" {lib.LastError()}" : "")));
        }
        finally
        {
            lib.Close(handle);
        }
    }

    /// <summary>libusb0.dll di samping .exe dulu, lalu naik folder induk,
    /// sama seperti EngineClient mencari engine-nya. Engine juga boleh
    /// menunjuknya persis lewat --dll=, dan itu yang dilakukan USB-Share.ps1.</summary>
    public static string? FindDll(string? startDirectory = null)
    {
        // Build portable memakai DLL dari bundelnya sendiri, sama seperti
        // engine-nya. Engine memang selalu mengirim --dll= persis, jadi jalur
        // ini untuk orang yang menjalankan --iphone-mode dengan tangan.
        if (startDirectory is null && EngineBundle.IsBundled &&
            EngineBundle.EnsureExtracted() is { } bundled)
        {
            var dll = Path.Combine(bundled, "libusb0.dll");
            if (File.Exists(dll)) return dll;
        }
        var directory = startDirectory ?? AppContext.BaseDirectory;
        for (var depth = 0; depth <= 7 && !string.IsNullOrEmpty(directory); depth++)
        {
            var candidate = Path.Combine(directory, "libusb0.dll");
            if (File.Exists(candidate)) return candidate;
            directory = Path.GetDirectoryName(directory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        return null;
    }

    // --- libusb-win32, sesuai lusb0_usb.h -----------------------------------
    // Header-nya membungkus struct di bawah dengan pshpack1, jadi Pack = 1 di
    // sini bukan hiasan: tanpa itu descriptor-nya dibaca beberapa byte meleset
    // dan vendor ID-nya jadi sampah.

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct UsbDeviceDescriptor
    {
        public byte BLength;
        public byte BDescriptorType;
        public ushort BcdUsb;
        public byte BDeviceClass;
        public byte BDeviceSubClass;
        public byte BDeviceProtocol;
        public byte BMaxPacketSize0;
        public ushort IdVendor;
        public ushort IdProduct;
        public ushort BcdDevice;
        public byte IManufacturer;
        public byte IProduct;
        public byte ISerialNumber;
        public byte BNumConfigurations;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct UsbDevice
    {
        public IntPtr Next;
        public IntPtr Prev;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)] // LIBUSB_PATH_MAX
        public byte[] Filename;
        public IntPtr Bus;
        public UsbDeviceDescriptor Descriptor;
        public IntPtr Config;
        public IntPtr Dev;
        public byte Devnum;
        public byte NumChildren;
        public IntPtr Children;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct UsbBus
    {
        public IntPtr Next;
        public IntPtr Prev;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)]
        public byte[] Dirname;
        public IntPtr Devices;
        public uint Location; // unsigned long Windows itu 32 bit, juga di x64
        public IntPtr RootDev;
    }

    internal readonly record struct FoundDevice(IntPtr Pointer, ushort Vendor, ushort Product);

    /// <summary>
    /// libusb0.dll dimuat dari path persis, bukan lewat pencarian DLL Windows.
    /// DLL itu tinggal di folder project dan arsitekturnya harus cocok; kalau
    /// Windows yang mencarinya, dia bisa menemukan salinan lama di tempat lain
    /// dan gejalanya tidak akan menunjuk ke sana.
    /// </summary>
    private sealed class LibUsb : IDisposable
    {
        private readonly IntPtr _module;

        private delegate void InitFn();
        private delegate int IntFn();
        private delegate IntPtr PtrFn();
        private delegate IntPtr OpenFn(IntPtr dev);
        private delegate int CloseFn(IntPtr dev);
        private delegate int ControlFn(IntPtr dev, int requesttype, int request, int value,
            int index, byte[] bytes, int size, int timeout);

        private readonly InitFn _init;
        private readonly IntFn _findBusses, _findDevices;
        private readonly PtrFn _getBusses, _strerror;
        private readonly OpenFn _open;
        private readonly CloseFn _close;
        private readonly ControlFn _control;

        private LibUsb(IntPtr module)
        {
            _module = module;
            _init = Fn<InitFn>("usb_init");
            _findBusses = Fn<IntFn>("usb_find_busses");
            _findDevices = Fn<IntFn>("usb_find_devices");
            _getBusses = Fn<PtrFn>("usb_get_busses");
            _strerror = Fn<PtrFn>("usb_strerror");
            _open = Fn<OpenFn>("usb_open");
            _close = Fn<CloseFn>("usb_close");
            _control = Fn<ControlFn>("usb_control_msg");
        }

        public static LibUsb Load(string path)
        {
            if (!NativeLibrary.TryLoad(path, out var module))
                throw new DllNotFoundException(
                    $"libusb0.dll at {path} would not load (architecture mismatch?)");
            return new LibUsb(module);
        }

        private T Fn<T>(string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_module, name));

        public void Init() => _init();
        public int FindBusses() => _findBusses();
        public int FindDevices() => _findDevices();
        public IntPtr Open(IntPtr device) => _open(device);
        public int Close(IntPtr handle) => _close(handle);
        public string LastError() => Marshal.PtrToStringAnsi(_strerror()) ?? "unknown libusb error";

        public int ControlMsg(IntPtr handle, int requestType, int request, int value, int index,
            byte[] bytes, int size, int timeout) =>
            _control(handle, requestType, request, value, index, bytes, size, timeout);

        public List<FoundDevice> Devices()
        {
            var found = new List<FoundDevice>();
            // Batas langkahnya jaring pengaman: daftar berantai dari DLL yang
            // rusak tidak boleh menggantungkan helper ini selamanya.
            var steps = 0;
            for (var bus = _getBusses(); bus != IntPtr.Zero && steps < 256; steps++)
            {
                var busStruct = Marshal.PtrToStructure<UsbBus>(bus);
                for (var dev = busStruct.Devices; dev != IntPtr.Zero && steps < 1024; steps++)
                {
                    var device = Marshal.PtrToStructure<UsbDevice>(dev);
                    found.Add(new FoundDevice(dev, device.Descriptor.IdVendor,
                        device.Descriptor.IdProduct));
                    dev = device.Next;
                }
                bus = busStruct.Next;
            }
            return found;
        }

        public void Dispose()
        {
            // Sengaja tidak NativeLibrary.Free: prosesnya selesai sesudah ini,
            // dan membongkar libusb0 selagi handle filternya baru ditutup tidak
            // membeli apa pun selain risiko crash saat keluar.
        }
    }
}
