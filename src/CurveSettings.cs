using System.Text.Json;

namespace HePedalCurves;

internal enum Pedal { Throttle, Brake, Clutch }
internal enum CurvePreset { Linear, Soft, Fast }

internal readonly record struct CurvePoint(double X, double Y);

internal sealed record PedalCurve(CurvePoint[] Points, decimal LowerDeadzone = 0, decimal UpperDeadzone = 0)
{
    public static PedalCurve Linear => new(PresetPoints(CurvePreset.Linear));

    public double Evaluate(double input)
    {
        var lower = (double)LowerDeadzone / 100;
        var usable = 1 - lower - (double)UpperDeadzone / 100;
        var x = Math.Clamp((input - lower) / usable, 0, 1);
        for (var index = 1; index < Points.Length; index++)
        {
            var upper = Points[index];
            if (x > upper.X) continue;
            var start = Points[index - 1];
            return start.Y + (upper.Y - start.Y) * (x - start.X) / (upper.X - start.X);
        }

        return 1;
    }

    public PedalCurve Move(int index, CurvePoint point)
    {
        var points = (CurvePoint[])Points.Clone();
        var previous = points[index - 1];
        var next = points[index + 1];
        points[index] = new(
            Math.Clamp(point.X, Math.Round(previous.X + .03, 2), Math.Round(next.X - .03, 2)),
            Math.Clamp(point.Y, previous.Y, next.Y));
        return this with { Points = points };
    }

    public static CurvePoint[] PresetPoints(CurvePreset preset) => preset switch
    {
        CurvePreset.Soft => [new(0, 0), new(.25, .12), new(.50, .35), new(.75, .65), new(1, 1)],
        CurvePreset.Fast => [new(0, 0), new(.25, .38), new(.50, .65), new(.75, .85), new(1, 1)],
        _ => [new(0, 0), new(.25, .25), new(.50, .50), new(.75, .75), new(1, 1)]
    };

    public static PedalCurve Normalize(PedalCurve? saved)
    {
        if (saved?.Points is not { Length: 5 } points || points[0] != new CurvePoint(0, 0) || points[^1] != new CurvePoint(1, 1))
            return Linear;

        for (var index = 1; index < points.Length; index++)
        {
            if (!double.IsFinite(points[index].X) || !double.IsFinite(points[index].Y) ||
                points[index].X - points[index - 1].X < .029999 || points[index].Y < points[index - 1].Y)
                return Linear;
        }

        return saved with
        {
            LowerDeadzone = Math.Clamp(saved.LowerDeadzone, 0, 30),
            UpperDeadzone = Math.Clamp(saved.UpperDeadzone, 0, 30)
        };
    }
}

internal sealed record AxisMap(int Axis, int Released, int Pressed)
{
    public bool IsValid => Axis is >= 0 and < 8 && Math.Abs((long)Pressed - Released) >= 64;

    public double Read(AxisValues axes) =>
        Math.Clamp((axes[Axis] - (double)Released) / (Pressed - (double)Released), 0, 1);

    public static AxisMap? Detect(AxisValues released, AxisValues pressed, IEnumerable<AxisMap?> used)
    {
        var usedAxes = used.OfType<AxisMap>().Select(map => map.Axis).ToHashSet();
        var ranked = Enumerable.Range(0, 8)
            .Where(axis => !usedAxes.Contains(axis))
            .Select(axis => new AxisMap(axis, released[axis], pressed[axis]))
            .OrderByDescending(map => Math.Abs((long)map.Pressed - map.Released))
            .ToArray();

        if (ranked.Length == 0 || !ranked[0].IsValid) return null;
        var strongest = ranked[0];
        if (ranked.Length > 1 && Math.Abs((long)ranked[1].Pressed - ranked[1].Released) >=
            Math.Abs((long)strongest.Pressed - strongest.Released) * .5)
            return null;
        return strongest;
    }
}

internal readonly record struct AxisValues(int X, int Y, int Z, int Rx, int Ry, int Rz, int Slider1, int Slider2)
{
    public int this[int axis] => axis switch
    {
        0 => X, 1 => Y, 2 => Z, 3 => Rx, 4 => Ry, 5 => Rz, 6 => Slider1, 7 => Slider2,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    public static string Name(int axis) => axis switch
    {
        0 => "X", 1 => "Y", 2 => "Z", 3 => "Rx", 4 => "Ry", 5 => "Rz",
        6 => Language.Text("滑块 1", "Slider 1"), _ => Language.Text("滑块 2", "Slider 2")
    };
}

internal sealed record PedalSetting(AxisMap? Map, PedalCurve Curve)
{
    public static PedalSetting Default => new(null, PedalCurve.Linear);

    public static PedalSetting Normalize(PedalSetting? saved) =>
        new(saved?.Map is { IsValid: true } map ? map : null, PedalCurve.Normalize(saved?.Curve));

    public PedalReading Read(AxisValues axes)
    {
        if (Map is null) return default;
        var input = Map.Read(axes);
        return new(input, Curve.Evaluate(input));
    }
}

internal sealed record DeviceSettings(PedalSetting Throttle, PedalSetting Brake, PedalSetting Clutch)
{
    public static DeviceSettings Default => new(PedalSetting.Default, PedalSetting.Default, PedalSetting.Default);

    public bool Ready => Throttle.Map is not null && Brake.Map is not null;

    public PedalSetting Get(Pedal pedal) => pedal switch
    {
        Pedal.Throttle => Throttle, Pedal.Brake => Brake, _ => Clutch
    };

    public DeviceSettings Replace(Pedal pedal, PedalSetting setting) => pedal switch
    {
        Pedal.Throttle => this with { Throttle = setting },
        Pedal.Brake => this with { Brake = setting },
        _ => this with { Clutch = setting }
    };

    public static DeviceSettings Normalize(DeviceSettings? saved)
    {
        var throttle = PedalSetting.Normalize(saved?.Throttle);
        var brake = PedalSetting.Normalize(saved?.Brake);
        var clutch = PedalSetting.Normalize(saved?.Clutch);
        if (brake.Map?.Axis == throttle.Map?.Axis) brake = brake with { Map = null };
        if (clutch.Map?.Axis == throttle.Map?.Axis || clutch.Map?.Axis == brake.Map?.Axis)
            clutch = clutch with { Map = null };
        return new(throttle, brake, clutch);
    }
}

internal readonly record struct PedalReading(double Input, double Output);

internal sealed record Preferences(Guid SelectedDevice, uint OutputId, Dictionary<Guid, DeviceSettings> Devices,
    AppLanguage Language = AppLanguage.System)
{
    public static Preferences Empty => new(Guid.Empty, 1, []);

    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HePedalCurves", "settings.json");

    public static Preferences Load()
    {
        if (!File.Exists(FilePath)) return Empty;
        var stored = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath));
        if (stored?.Devices is null) return Empty;
        return stored with
        {
            OutputId = Math.Clamp(stored.OutputId, 1u, 16u),
            Language = Enum.IsDefined(stored.Language) ? stored.Language : AppLanguage.System,
            Devices = stored.Devices.ToDictionary(pair => pair.Key, pair => DeviceSettings.Normalize(pair.Value))
        };
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, true);
    }
}
