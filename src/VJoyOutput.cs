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
    private const uint X = 0x30;
    private const uint Y = 0x31;
    private const uint Z = 0x32;
    private static IntPtr libraryHandle;
    private readonly uint id;
    private readonly (int Min, int Max)[] ranges;
    private bool acquired;
    private (int X, int Y, int Z) lastSent;
    private long nextRefresh;

    static VJoyOutput() =>
        NativeLibrary.SetDllImportResolver(typeof(VJoyOutput).Assembly, ResolveLibrary);

    public VJoyOutput(uint id)
    {
        this.id = id;
        if (!vJoyEnabled())
            throw new VJoyException("vJoy 驱动未启用。请先确认驱动状态。", "The vJoy driver is disabled. Check its status.");

        var status = GetVJDStatus(id);
        if (status == 2)
            throw new VJoyException($"vJoy 设备 {id} 正忙。请换一个设备编号。", $"vJoy device {id} is busy. Select another device.");
        if (status is not (0 or 1))
            throw new VJoyException($"找不到 vJoy 设备 {id}。请在 Configure vJoy 中启用它。",
                $"vJoy device {id} is missing. Enable it in Configure vJoy.");

        ranges = [ReadRange(X), ReadRange(Y), ReadRange(Z)];
        if (!AcquireVJD(id))
            throw new VJoyException($"无法取得 vJoy 设备 {id}。请检查它是否正被使用。",
                $"Cannot acquire vJoy device {id}. Check whether it is in use.");
        acquired = true;
        if (!Write(0, 0, 0, force: true))
        {
            Dispose();
            throw new VJoyException("无法初始化 vJoy 的三根轴。", "Cannot initialize the three vJoy axes.");
        }
    }

    private (int Min, int Max) ReadRange(uint axis)
    {
        if (GetVJDAxisExist(id, axis) && GetVJDAxisMin(id, axis, out int min) &&
            GetVJDAxisMax(id, axis, out int max) && max > min)
            return (min, max);
        throw new VJoyException($"请在 Configure vJoy 为设备 {id} 启用 X、Y、Z 轴。",
            $"Enable X, Y and Z for device {id} in Configure vJoy.");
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
    private static extern int GetVJDStatus(uint id);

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
