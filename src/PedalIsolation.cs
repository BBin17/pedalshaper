using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace HePedalCurves;

internal sealed class PedalIsolationException(Bilingual description) : InvalidOperationException(description.English)
{
    public Bilingual Description { get; } = description;
}

internal sealed class PedalIsolation : IDisposable
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly string StatePath = Path.Combine(Path.GetDirectoryName(Preferences.FilePath)!, "pedal-isolation.json");
    private static bool guardianStarted;

    public static PedalIsolation Start(string interfacePath)
    {
        using var sync = AcquireStateMutex();
        using var process = Process.GetCurrentProcess();
        long started = process.StartTime.ToUniversalTime().Ticks;
        var pending = ReadState();
        if (pending is not null)
        {
            using var owner = GetOwner(pending.Owner, pending.OwnerStarted);
            if (owner is not null && (pending.Owner != process.Id || pending.OwnerStarted != started))
                throw new IOException("Another PedalShaper session owns pedal isolation.");
            RestorePending(pending.Owner, pending.OwnerStarted);
        }

        using var driver = HidHide.Open();
        var device = GetFilterInstanceId(interfacePath);
        var executable = process.MainModule?.FileName ?? throw new IOException("Application path unavailable.");
        var image = GetDriverImagePath(executable);
        var blocked = driver.ReadList(HidHide.Blocked);
        bool active = driver.ReadFlag(HidHide.Active);
        if (driver.ReadFlag(HidHide.Inverse) || (!active && blocked.Any(id => !IdComparer.Equals(id, device))))
            throw new PedalIsolationException(new("现有 HidHide 设置不能自动切换。请检查隐藏模式后重试。",
                "The existing HidHide settings cannot be switched automatically. Check the hiding mode and try again."));

        var state = new State(process.Id, started, device, image,
            !blocked.Contains(device, IdComparer), !driver.ReadList(HidHide.Applications).Contains(image, IdComparer), !active);
        StartGuardian(executable, state);
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        var temporary = StatePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, StatePath, true);
        try
        {
            if (state.AddedApplication) driver.ChangeList(HidHide.Applications, image, add: true);
            if (state.AddedDevice) driver.ChangeList(HidHide.Blocked, device, add: true);
            if (state.EnabledCloak) driver.WriteFlag(HidHide.Active, true);
        }
        catch
        {
            Restore(driver, state);
            throw;
        }
        return new PedalIsolation(state);
    }

    private readonly State state;

    private PedalIsolation(State state) => this.state = state;

    public void Dispose()
    {
        using var sync = AcquireStateMutex();
        RestorePending(state.Owner, state.OwnerStarted);
    }

    public static void Recover()
    {
        using var sync = AcquireStateMutex();
        var previous = ReadState();
        if (previous is null) return;
        using var owner = GetOwner(previous.Owner, previous.OwnerStarted);
        if (owner is null)
            RestorePending(previous.Owner, previous.OwnerStarted);
    }

    public static int WatchOwner(int id, long started)
    {
        using var owner = GetOwner(id, started);
        owner?.WaitForExit();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var sync = AcquireStateMutex();
                RestorePending(id, started);
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception
                or InvalidOperationException or JsonException)
            {
                Thread.Sleep(500);
            }
        }
        return 1;
    }

    private static State? ReadState() =>
        File.Exists(StatePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) : null;

    private static void RestorePending(int id, long started)
    {
        var previous = ReadState();
        if (previous is null || previous.Owner != id || previous.OwnerStarted != started) return;
        using var driver = HidHide.Open();
        Restore(driver, previous);
    }

    private static void Restore(HidHide driver, State previous)
    {
        if (previous.EnabledCloak && driver.ReadList(HidHide.Blocked).All(id => IdComparer.Equals(id, previous.Device)))
            driver.WriteFlag(HidHide.Active, false);
        if (previous.AddedDevice) driver.ChangeList(HidHide.Blocked, previous.Device, add: false);
        if (previous.AddedApplication) driver.ChangeList(HidHide.Applications, previous.Image, add: false);
        File.Delete(StatePath);
    }

    private static void StartGuardian(string executable, State state)
    {
        if (guardianStarted) return;
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--watch-isolation");
        start.ArgumentList.Add(state.Owner.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add(state.OwnerStarted.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var guardian = Process.Start(start) ?? throw new IOException("Could not start pedal recovery.");
        guardianStarted = true;
    }

    private static Process? GetOwner(int id, long started)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(id);
            if (!process.HasExited && process.StartTime.ToUniversalTime().Ticks == started) return process;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        process?.Dispose();
        return null;
    }

    private static MutexScope AcquireStateMutex()
    {
        var mutex = new Mutex(false, @"Local\HePedalCurves-Isolation");
        try
        {
            if (mutex.WaitOne(TimeSpan.FromSeconds(3))) return new MutexScope(mutex);
        }
        catch (AbandonedMutexException) { return new MutexScope(mutex); }
        mutex.Dispose();
        throw new IOException("Timed out waiting for pedal recovery.");
    }

    private static string GetDriverImagePath(string executable)
    {
        string root = Path.GetPathRoot(executable) ?? throw new IOException("Application drive unavailable.");
        var target = new StringBuilder(4096);
        if (QueryDosDevice(root[..^1], target, target.Capacity) == 0) throw new Win32Exception();
        return target.ToString().Split('\0')[0] + executable[(root.Length - 1)..];
    }

    private static string GetFilterInstanceId(string interfacePath)
    {
        var instanceProperty = new DeviceProperty(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);
        var buffer = new byte[4096];
        uint size = (uint)buffer.Length;
        if (CM_Get_Device_Interface_Property(interfacePath, ref instanceProperty, out _, buffer, ref size, 0) != 0)
            throw new IOException("Could not identify the selected pedal interface.");
        string instanceId = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        if (!instanceId.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The selected pedal is not a HID device.");

        var stackProperty = new DeviceProperty(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 14);
        size = (uint)buffer.Length;
        if (CM_Locate_DevNode(out var node, instanceId, 0) != 0 ||
            CM_Get_DevNode_Property(node, ref stackProperty, out _, buffer, ref size, 0) != 0 ||
            !Encoding.Unicode.GetString(buffer, 0, (int)size).Contains(@"\Driver\HidHide", StringComparison.OrdinalIgnoreCase))
            throw new PedalIsolationException(new("踏板隔离尚未生效。请重新插拔 HE USB，或重启 Windows 后再试。",
                "Pedal isolation is not active for this device yet. Reconnect the HE USB cable or restart Windows."));

        return instanceId;
    }

    private sealed record State(int Owner, long OwnerStarted, string Device, string Image, bool AddedDevice,
        bool AddedApplication, bool EnabledCloak);

    private sealed class MutexScope(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceProperty(Guid format, uint property)
    {
        public Guid Format = format;
        public uint Property = property;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDevice(string deviceName, StringBuilder target, int length);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_Property(string deviceInterface, ref DeviceProperty key,
        out uint type, [Out] byte[] buffer, ref uint size, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNode(out uint node, string instanceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_Property(uint node, ref DeviceProperty key,
        out uint type, [Out] byte[] buffer, ref uint size, uint flags);
}
