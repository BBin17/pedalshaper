using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace HePedalCurves;

internal sealed class VJoyException(string chinese, string english) : InvalidOperationException(english)
{
    public Bilingual Description { get; } = new(chinese, english);
}

internal sealed class VJoyOutput : IDisposable
{
    private const string Library = "vJoyInterface.dll";
    private const uint X = 0x30, Y = 0x31, Z = 0x32;
    private const int DeviceLimit = 16;
    private enum DeviceStatus { Owned, Free, Busy, Missing, Unknown }

    // Shared with Setup.iss; available slot numbers are returned as 32 + device number.
    private const int ProbeMissingDriver = 10;
    private const int ProbeDisabled = 11;
    private const int ProbeNoSlot = 12;
    private const int ProbeSlotBase = 32;
    private static IntPtr libraryHandle;
    private readonly uint id;
    private readonly (int Min, int Max)[] ranges;
    private bool acquired;
    private (int X, int Y, int Z) lastSent;
    private long nextRefresh;

    static VJoyOutput() =>
        NativeLibrary.SetDllImportResolver(typeof(VJoyOutput).Assembly, ResolveLibrary);

    public uint DeviceId => id;

    private VJoyOutput(uint id, (int Min, int Max)[] ranges)
    {
        this.id = id;
        this.ranges = ranges;
        acquired = true;
        if (!Write(0, 0, 0, force: true))
        {
            Dispose();
            throw new VJoyException("无法初始化 vJoy 的三根轴。", "Cannot initialize the three vJoy axes.");
        }
    }

    public static VJoyOutput Open(uint preferred)
    {
        if (!vJoyEnabled())
            throw new VJoyException("虚拟踏板驱动未启用。请检查安装状态。", "The virtual pedal driver is disabled. Check its installation.");

        bool busy = false;
        foreach (uint id in CandidateIds(preferred))
        {
            var status = GetVJDStatus(id);
            if (status is DeviceStatus.Missing or DeviceStatus.Unknown) continue;
            var ranges = ReadRanges(id);
            if (ranges is null) continue;
            if (status != DeviceStatus.Busy && AcquireVJD(id)) return new VJoyOutput(id, ranges);
            busy = true;
            // Once a device is selected, keep the user's game binding if another program takes it.
            if (id == preferred) break;
        }

        if (busy)
            throw new VJoyException("虚拟踏板设备正在使用中。关闭占用它的程序后重试。",
                "The virtual pedal device is in use. Close the other program and try again.");
        throw new VJoyException("找不到可用的虚拟踏板。请重新运行安装包并勾选「游戏输出」。",
            "No compatible virtual pedal was found. Run Setup and select Game output.");
    }

    public static int ProbeForSetup()
    {
        try
        {
            if (!vJoyEnabled()) return ProbeDisabled;
            int vacant = 0;
            foreach (uint id in CandidateIds(0))
            {
                var status = GetVJDStatus(id);
                if (status is DeviceStatus.Owned or DeviceStatus.Free or DeviceStatus.Busy &&
                    ReadRanges(id) is not null)
                    return 0;
                if (status == DeviceStatus.Missing && vacant == 0) vacant = (int)id;
            }
            return vacant == 0 ? ProbeNoSlot : ProbeSlotBase + vacant;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return ProbeMissingDriver;
        }
    }

    private static IEnumerable<uint> CandidateIds(uint preferred)
    {
        if (preferred is >= 1 and <= DeviceLimit) yield return preferred;
        for (uint id = 1; id <= DeviceLimit; id++)
            if (id != preferred) yield return id;
    }

    private static (int Min, int Max)[]? ReadRanges(uint id)
    {
        uint[] axes = [X, Y, Z];
        var ranges = new (int Min, int Max)[axes.Length];
        for (var i = 0; i < axes.Length; i++)
        {
            var axis = axes[i];
            if (!GetVJDAxisExist(id, axis) || !GetVJDAxisMin(id, axis, out var min) ||
                !GetVJDAxisMax(id, axis, out var max) || max <= min)
                return null;
            ranges[i] = (min, max);
        }
        return ranges;
    }

    public bool Write(double throttle, double brake, double clutch, bool force = false)
    {
        var current = (X: ToAxis(throttle, 0), Y: ToAxis(brake, 1), Z: ToAxis(clutch, 2));
        long now = Stopwatch.GetTimestamp();
        // Periodic writes also detect a lost vJoy device while the pedals are stationary.
        bool refresh = force || now >= nextRefresh;
        bool x = (!refresh && current.X == lastSent.X) || SetAxis(current.X, id, X);
        bool y = (!refresh && current.Y == lastSent.Y) || SetAxis(current.Y, id, Y);
        bool z = (!refresh && current.Z == lastSent.Z) || SetAxis(current.Z, id, Z);
        if (!(x && y && z)) return false;

        lastSent = current;
        if (refresh) nextRefresh = now + Stopwatch.Frequency / 10;
        return true;
    }

    private int ToAxis(double value, int axis)
    {
        var (min, max) = ranges[axis];
        return min + (int)Math.Round(Math.Clamp(value, 0, 1) * (max - min));
    }

    public void Dispose()
    {
        if (!acquired) return;
        acquired = false;
        try { Write(0, 0, 0, force: true); }
        finally { RelinquishVJD(id); }
    }

    private static IntPtr ResolveLibrary(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(name, Library, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
        if (libraryHandle != IntPtr.Zero) return libraryHandle;

        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8E31F76F-74C3-47F1-9550-E041EEDC5FBB}_is1");
        var defaultDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "vJoy");
        var installDirectory = key?.GetValue("InstallLocation") as string ?? defaultDirectory;
        string[] directories = [Path.Combine(installDirectory, "x64"), installDirectory,
            Path.Combine(defaultDirectory, "x64"), defaultDirectory, AppContext.BaseDirectory];

        string[] exports = [nameof(vJoyEnabled), nameof(GetVJDStatus), nameof(GetVJDAxisExist),
            nameof(GetVJDAxisMin), nameof(GetVJDAxisMax), nameof(AcquireVJD), nameof(RelinquishVJD), nameof(SetAxis)];
        foreach (var directory in directories)
        {
            if (Path.IsPathFullyQualified(directory) &&
                NativeLibrary.TryLoad(Path.Combine(directory, Library), out var candidate))
            {
                if (exports.All(export => NativeLibrary.TryGetExport(candidate, export, out _)))
                    return libraryHandle = candidate;
                NativeLibrary.Free(candidate);
            }
        }
        throw new DllNotFoundException(Library);
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool vJoyEnabled();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern DeviceStatus GetVJDStatus(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVJDAxisExist(uint id, uint axis);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVJDAxisMin(uint id, uint axis, out int min);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVJDAxisMax(uint id, uint axis, out int max);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AcquireVJD(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void RelinquishVJD(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetAxis(int value, uint id, uint axis);
}
