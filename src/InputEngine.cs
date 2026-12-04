using System.Diagnostics;
using SharpGen.Runtime;
using Vortice.DirectInput;

namespace HePedalCurves;

internal sealed record InputDevice(Guid Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record EngineRequest(Guid Device, DeviceSettings Settings, uint OutputId, long ArmToken);

internal sealed record EngineSample(
    Guid Device, bool Connected, AxisValues Axes, PedalReading Throttle, PedalReading Brake,
    PedalReading Clutch, bool OutputActive, Bilingual? InputError = null, Bilingual? OutputError = null,
    uint OutputDevice = 0)
{
    public static EngineSample Empty => new(Guid.Empty, false, default, default, default, default, false);

    public PedalReading Get(Pedal pedal) => pedal switch
    {
        Pedal.Throttle => Throttle, Pedal.Brake => Brake, _ => Clutch
    };
}

internal sealed class InputEngine : IDisposable
{
    private readonly Thread thread;
    private readonly ManualResetEventSlim stop = new(false);
    private readonly InputWait wait;
    private readonly IntPtr window;
    private EngineRequest request = new(Guid.Empty, DeviceSettings.Default, 1, 0);
    private EngineSample sample = EngineSample.Empty;

    public InputEngine(IntPtr window)
    {
        this.window = window;
        wait = new InputWait(stop.WaitHandle);
        thread = new Thread(Run) { IsBackground = true, Name = "踏板输入与输出" };
        thread.Start();
    }

    public EngineSample Sample => Volatile.Read(ref sample);

    public void Apply(EngineRequest value)
    {
        Volatile.Write(ref request, value);
        wait.ConfigurationChanged.Set();
    }

    public static InputDevice[] Discover()
    {
        using var directInput = DInput.DirectInput8Create();
        return directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
            .Where(device => !device.ProductName.Contains("vJoy", StringComparison.OrdinalIgnoreCase) &&
                !device.InstanceName.Contains("vJoy", StringComparison.OrdinalIgnoreCase))
            .Select(device => new InputDevice(device.InstanceGuid,
                string.IsNullOrWhiteSpace(device.InstanceName) ? device.ProductName : device.InstanceName))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private void Run()
    {
        IDirectInput8? directInput = null;
        IDirectInputDevice8? physical = null;
        bool deviceNotification = false;
        VJoyOutput? output = null;
        PedalIsolation? isolation = null;
        var state = new JoystickState();
        var currentDevice = Guid.Empty;
        var retryAt = 0L;
        var isolationRetryAt = 0L;
        var lostToken = 0L;
        var outputToken = 0L;
        Bilingual? inputError = null;
        Bilingual? outputError = null;
        Bilingual? recoveryError = null;

        void ReleaseOutput()
        {
            try { output?.Dispose(); }
            finally
            {
                output = null;
                outputToken = 0;
            }
        }

        void RestorePhysicalOutput()
        {
            if (isolation is null || Stopwatch.GetTimestamp() < isolationRetryAt) return;
            try
            {
                isolation.Dispose();
                isolation = null;
                recoveryError = null;
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException
                or InvalidOperationException or UnauthorizedAccessException)
            {
                isolationRetryAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
                recoveryError = new("正在重试恢复 HE 输入。如打开了 HidHide 配置窗口，请关闭。",
                    "Retrying HE input restoration. Close the HidHide Configuration Client if it is open.");
            }
        }

        void ReleasePhysical()
        {
            if (physical is null) return;
            if (deviceNotification)
            {
                physical.Unacquire();
                physical.SetEventNotification(null);
            }
            physical.Dispose();
            physical = null;
            deviceNotification = false;
        }

        try
        {
            while (!stop.IsSet)
            {
                var active = Volatile.Read(ref request);
                if (active.Device != currentDevice)
                {
                    ReleaseOutput();
                    ReleasePhysical();
                    currentDevice = active.Device;
                    retryAt = 0;
                    inputError = null;
                }

                if (active.ArmToken != outputToken)
                    ReleaseOutput();
                if (output is null)
                    RestorePhysicalOutput();
                if (active.ArmToken == 0 || active.ArmToken != lostToken)
                    outputError = null;

                if (currentDevice == Guid.Empty)
                {
                    Volatile.Write(ref sample, EngineSample.Empty with { OutputError = recoveryError });
                    wait.WaitForConfiguration(35);
                    continue;
                }

                try
                {
                    if (physical is null && Stopwatch.GetTimestamp() >= retryAt)
                    {
                        directInput ??= DInput.DirectInput8Create();
                        physical = OpenPhysical(directInput, currentDevice, out deviceNotification);
                    }

                    if (physical is not null)
                    {
                        physical.Poll().CheckError();
                        physical.GetCurrentJoystickState(ref state);
                        inputError = null;
                    }
                }
                catch (Exception ex) when (IsInputError(ex))
                {
                    ReleasePhysical();
                    retryAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
                    inputError = new($"读不到踏板，请检查 USB 连接（0x{ex.HResult:X8}）。",
                        $"Cannot read pedals. Check the USB connection (0x{ex.HResult:X8}).");
                    if (active.ArmToken != 0)
                    {
                        lostToken = active.ArmToken;
                        outputError = new("踏板连接中断。重新连接后可启动输出。",
                            "Pedals disconnected. Restart output after reconnecting.");
                        ReleaseOutput();
                        RestorePhysicalOutput();
                    }
                }

                if (physical is null)
                {
                    Volatile.Write(ref sample, new(currentDevice, false, default, default, default, default,
                        false, inputError, recoveryError ?? outputError));
                    wait.WaitForConfiguration(25);
                    continue;
                }

                var axes = new AxisValues(state.X, state.Y, state.Z, state.RotationX, state.RotationY,
                    state.RotationZ, state.Sliders[0], state.Sliders[1]);
                var throttle = active.Settings.Throttle.Read(axes);
                var brake = active.Settings.Brake.Read(axes);
                var clutch = active.Settings.Clutch.Read(axes);

                if (recoveryError is null && active.ArmToken != 0 && active.ArmToken != lostToken && active.Settings.Ready)
                {
                    try
                    {
                        if (output is null)
                        {
                            output = VJoyOutput.Open(active.OutputId);
                            isolation = PedalIsolation.Start(physical.Properties.InterfacePath);
                        }
                        outputToken = active.ArmToken;
                        if (!output.Write(throttle.Output, brake.Output, clutch.Output))
                            throw new VJoyException("vJoy 写入失败，已停止输出。", "vJoy write failed. Output stopped.");
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or
                        EntryPointNotFoundException or BadImageFormatException or IOException or
                        System.ComponentModel.Win32Exception or System.Text.Json.JsonException or
                        SharpGenException or UnauthorizedAccessException)
                    {
                        lostToken = active.ArmToken;
                        outputError = ex switch
                        {
                            VJoyException known => known.Description,
                            PedalIsolationException blocked => blocked.Description,
                            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException =>
                                new("请重新运行安装包并勾选「游戏输出」。校准和预览仍可用。",
                                    "Run Setup and select Game output. Calibration and preview still work."),
                            _ => new("无法隔离原装 HE 输入，游戏输出已停止。",
                                "Could not isolate the original HE input. Game output stopped.")
                        };
                        ReleaseOutput();
                        RestorePhysicalOutput();
                    }
                }

                Volatile.Write(ref sample, new(currentDevice, true, axes, throttle, brake, clutch,
                    output is not null, inputError, recoveryError ?? outputError, output?.DeviceId ?? 0));
                wait.WaitForInput(output is not null, deviceNotification);
            }
        }
        catch (Exception ex) when (IsInputError(ex))
        {
            Volatile.Write(ref sample, new(currentDevice, false, default, default, default, default, false,
                new Bilingual($"踏板读数已停止（0x{ex.HResult:X8}）。请重新打开本程序。",
                    $"Input stopped (0x{ex.HResult:X8}). Reopen the app.")));
        }
        finally
        {
            ReleaseOutput();
            isolationRetryAt = 0;
            RestorePhysicalOutput();
            ReleasePhysical();
            directInput?.Dispose();
        }
    }

    private static bool IsInputError(Exception ex) =>
        ex is SharpGenException or InvalidOperationException or System.Runtime.InteropServices.COMException
            or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    private IDirectInputDevice8 OpenPhysical(IDirectInput8 directInput, Guid id, out bool deviceNotification)
    {
        var device = directInput.CreateDevice(id);
        deviceNotification = false;
        try
        {
            device.SetDataFormat<RawJoystickState>().CheckError();
            device.SetCooperativeLevel(window, CooperativeLevel.Background | CooperativeLevel.NonExclusive).CheckError();
            wait.DeviceChanged.Reset();
            var notification = device.SetEventNotification(wait.DeviceChanged);
            deviceNotification = notification.Code == 0;
            if (notification.Success && !deviceNotification)
                device.SetEventNotification(null);
            device.Acquire().CheckError();
            return device;
        }
        catch
        {
            if (deviceNotification) device.SetEventNotification(null);
            device.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        stop.Set();
        thread.Join();
        wait.Dispose();
        stop.Dispose();
    }
}
