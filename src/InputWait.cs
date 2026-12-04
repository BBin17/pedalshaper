using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace HePedalCurves;

internal sealed class InputWait : IDisposable
{
    private const int OutputIntervalMs = 2;
    private const int CalibratingIntervalMs = 12;
    private readonly WaitHandle[] ordinary;
    private readonly WaitHandle[] withDevice;
    private readonly WaitHandle[] withTimer;
    private readonly WaitHandle[] withDeviceAndTimer;
    private HighResolutionTimer? timer;
    private bool fallbackResolutionRequested;

    public AutoResetEvent ConfigurationChanged { get; } = new(false);
    public AutoResetEvent DeviceChanged { get; } = new(false);

    public InputWait(WaitHandle stop)
    {
        timer = HighResolutionTimer.TryCreate();
        ordinary = [stop, ConfigurationChanged];
        withDevice = [stop, ConfigurationChanged, DeviceChanged];
        withTimer = timer is null ? ordinary : [.. ordinary, timer];
        withDeviceAndTimer = timer is null ? withDevice : [.. withDevice, timer];
    }

    public void WaitForInput(bool outputActive, bool acceptDeviceNotifications)
    {
        if (!outputActive)
        {
            EndFallbackResolution();
            WaitHandle.WaitAny(acceptDeviceNotifications ? withDevice : ordinary, CalibratingIntervalMs);
            return;
        }

        if (timer?.Arm(OutputIntervalMs) == true)
        {
            WaitHandle.WaitAny(acceptDeviceNotifications ? withDeviceAndTimer : withTimer);
            return;
        }

        timer?.Dispose();
        timer = null;
        if (!fallbackResolutionRequested)
            fallbackResolutionRequested = TimeBeginPeriod(1) == 0;
        WaitHandle.WaitAny(acceptDeviceNotifications ? withDevice : ordinary, OutputIntervalMs);
    }

    public void WaitForConfiguration(int milliseconds)
    {
        EndFallbackResolution();
        WaitHandle.WaitAny(ordinary, milliseconds);
    }

    public void Dispose()
    {
        EndFallbackResolution();
        timer?.Dispose();
        DeviceChanged.Dispose();
        ConfigurationChanged.Dispose();
    }

    private void EndFallbackResolution()
    {
        if (!fallbackResolutionRequested) return;
        TimeEndPeriod(1);
        fallbackResolutionRequested = false;
    }

    private sealed class HighResolutionTimer : WaitHandle
    {
        private HighResolutionTimer(SafeWaitHandle handle) => SafeWaitHandle = handle;

        public static HighResolutionTimer? TryCreate()
        {
            const uint highResolution = 0x00000002;
            const uint synchronizeAndModify = 0x00100002;
            var handle = CreateWaitableTimer(IntPtr.Zero, null, highResolution, synchronizeAndModify);
            if (!handle.IsInvalid) return new HighResolutionTimer(handle);
            handle.Dispose();
            return null;
        }

        public bool Arm(int milliseconds)
        {
            long relativeDueTime = -milliseconds * TimeSpan.TicksPerMillisecond;
            return SetWaitableTimer(SafeWaitHandle, in relativeDueTime, 0, IntPtr.Zero, IntPtr.Zero, false);
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern SafeWaitHandle CreateWaitableTimer(IntPtr attributes, string? name, uint flags, uint access);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long dueTime, int period,
            IntPtr completion, IntPtr argument, [MarshalAs(UnmanagedType.Bool)] bool resume);
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint period);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint period);
}
