using System.Text.Json;

namespace HePedalCurves;

internal enum Pedal { Throttle, Brake, Clutch }
internal enum CurvePreset { Linear, Soft, Fast }

internal readonly record struct CurvePoint(double X, double Y);

internal sealed record PedalCurve(CurvePoint[] Points, decimal LowerDeadzone = 0, decimal UpperDeadzone = 0)
{
    public const int MaxPoints = 6;
    private const double MinGap = .0025;
    public static PedalCurve Linear => new(PresetPoints(CurvePreset.Linear));

    public double InputAt(double mapped) => (double)LowerDeadzone / 100 + UsableRange * mapped;
    public double MapInput(double input) => Math.Clamp((input - InputAt(0)) / UsableRange, 0, 1);
    private double UsableRange => 1 - (double)(LowerDeadzone + UpperDeadzone) / 100;

    public double Evaluate(double input) => EvaluateMapped(MapInput(input));

    private double EvaluateMapped(double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return Points[^1].Y;
        int endIndex = FindSegmentEnd(x);
        var start = Points[endIndex - 1];
        var end = Points[endIndex];
        double span = end.X - start.X;
        double t = (x - start.X) / span;
        double u = 1 - t;
        double firstHandle = start.Y + span * SlopeAt(endIndex - 1) / 3;
        double secondHandle = end.Y - span * SlopeAt(endIndex) / 3;
        return Math.Clamp(u * u * u * start.Y + 3 * u * u * t * firstHandle +
            3 * u * t * t * secondHandle + t * t * t * end.Y, start.Y, end.Y);
    }

    private int FindSegmentEnd(double x)
    {
        int first = 1;
        int last = Points.Length - 1;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (x > Points[middle].X) first = middle + 1;
            else last = middle;
        }
        return first;
    }

    // PCHIP tangents join with a continuous first derivative and preserve monotone output.
    public double SlopeAt(int index)
    {
        if (Points.Length == 2) return Points[^1].Y;
        if (index == 0) return EndpointSlope(0, 1);
        if (index == Points.Length - 1) return EndpointSlope(index - 1, index - 2);

        double leftWidth = Width(index - 1);
        double rightWidth = Width(index);
        double leftSlope = Secant(index - 1);
        double rightSlope = Secant(index);
        if (leftSlope <= 0 || rightSlope <= 0) return 0;
        double leftWeight = 2 * rightWidth + leftWidth;
        double rightWeight = rightWidth + 2 * leftWidth;
        return (leftWeight + rightWeight) / (leftWeight / leftSlope + rightWeight / rightSlope);
    }

    private double Width(int start) => Points[start + 1].X - Points[start].X;
    private double Secant(int start) => (Points[start + 1].Y - Points[start].Y) / Width(start);

    private double EndpointSlope(int edge, int neighbor)
    {
        double width = Width(edge);
        double nextWidth = Width(neighbor);
        double secant = Secant(edge);
        double slope = ((2 * width + nextWidth) * secant - width * Secant(neighbor)) / (width + nextWidth);
        return Math.Clamp(slope, 0, 3 * secant);
    }

    public PedalCurve Move(int index, CurvePoint point)
    {
        if (index <= 0 || index >= Points.Length) return this;
        var previous = Points[index - 1];
        CurvePoint moved;
        if (index == Points.Length - 1)
        {
            moved = new(1, Math.Clamp(point.Y, previous.Y, 1));
        }
        else
        {
            var next = Points[index + 1];
            double low = previous.X + MinGap;
            double high = Math.Max(low, next.X - MinGap);
            moved = new(Math.Clamp(point.X, low, high), Math.Clamp(point.Y, previous.Y, next.Y));
        }
        if (moved == Points[index]) return this;
        var points = (CurvePoint[])Points.Clone();
        points[index] = moved;
        return this with { Points = points };
    }

    public PedalCurve Insert(double x, out int selected)
    {
        selected = 0;
        if (Points.Length >= MaxPoints || x <= 0 || x >= 1) return this;
        int end = FindSegmentEnd(x);
        if (x - Points[end - 1].X < MinGap || Points[end].X - x < MinGap) return this;
        selected = end;
        return this with { Points = [.. Points.AsSpan(0, end), new(x, EvaluateMapped(x)), .. Points.AsSpan(end)] };
    }

    public PedalCurve Remove(int index) => index <= 0 || index >= Points.Length - 1 ? this :
        this with { Points = [.. Points.AsSpan(0, index), .. Points.AsSpan(index + 1)] };

    public PedalCurve WithPreset(CurvePreset preset) => this with
    {
        Points = PresetPoints(preset).Select(point => point with { Y = point.Y * Points[^1].Y }).ToArray()
    };

    public static CurvePoint[] PresetPoints(CurvePreset preset) => preset switch
    {
        CurvePreset.Soft => [new(0, 0), new(.2, .08), new(.4, .24), new(.6, .46), new(.8, .72), new(1, 1)],
        CurvePreset.Fast => [new(0, 0), new(.2, .32), new(.4, .55), new(.6, .74), new(.8, .89), new(1, 1)],
        _ => [new(0, 0), new(.2, .2), new(.4, .4), new(.6, .6), new(.8, .8), new(1, 1)]
    };

    public static PedalCurve Normalize(PedalCurve? saved)
    {
        if (saved?.Points is not { Length: >= 2 and <= MaxPoints } points || points[0] != new CurvePoint(0, 0) ||
            points[^1].X != 1 || points[^1].Y > 1)
            return Linear;

        for (var index = 1; index < points.Length; index++)
        {
            if (!double.IsFinite(points[index].X) || !double.IsFinite(points[index].Y) ||
                points[index].X - points[index - 1].X < MinGap - 1e-10 || points[index].Y < points[index - 1].Y)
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
    public const int MinimumTravel = 64;

    public bool IsValid => Axis is >= 0 and < AxisValues.Count && Math.Abs((long)Pressed - Released) >= MinimumTravel;

    public double Read(AxisValues axes) =>
        Math.Clamp((axes[Axis] - (double)Released) / (Pressed - (double)Released), 0, 1);

    public static AxisMap? Detect(AxisValues released, AxisValues pressed)
    {
        var ranked = Enumerable.Range(0, AxisValues.Count)
            .Select(axis => new AxisMap(axis, released[axis], pressed[axis]))
            .OrderByDescending(map => Math.Abs((long)map.Pressed - map.Released))
            .ToArray();

        if (!ranked[0].IsValid) return null;
        var strongest = ranked[0];
        if (ranked.Length > 1 && Math.Abs((long)ranked[1].Pressed - ranked[1].Released) >=
            Math.Abs((long)strongest.Pressed - strongest.Released) * .5)
            return null;
        return strongest;
    }
}

internal readonly record struct AxisValues(int X, int Y, int Z, int Rx, int Ry, int Rz, int Slider1, int Slider2)
{
    public const int Count = 8;

    public AxisValues(ReadOnlySpan<int> values)
        : this(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7]) { }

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
    AppLanguage Language = AppLanguage.System, bool StartWithWindows = true)
{
    public static Preferences Empty => new(Guid.Empty, 0, []);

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
            OutputId = stored.OutputId <= 16 ? stored.OutputId : 0,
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
