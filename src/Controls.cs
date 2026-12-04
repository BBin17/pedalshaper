using System.Drawing.Drawing2D;
using System.Globalization;

namespace HePedalCurves;

internal static class Ui
{
    public static readonly Color Background = Color.FromArgb(18, 23, 28);
    public static readonly Color Panel = Color.FromArgb(26, 33, 39);
    public static readonly Color Chart = Color.FromArgb(14, 19, 23);
    public static readonly Color Border = Color.FromArgb(55, 68, 77);
    public static readonly Color Text = Color.FromArgb(235, 240, 243);
    public static readonly Color Muted = Color.FromArgb(167, 182, 190);
    public static readonly Color Mint = Color.FromArgb(108, 229, 193);
    public static readonly Color Amber = Color.FromArgb(255, 200, 127);

    public static Font Body(float size = 10, FontStyle style = FontStyle.Regular) => new("Microsoft YaHei UI", size, style);
    public static Font Numeric(float size, FontStyle style = FontStyle.Regular) => new("Consolas", size, style);

    public static Label Label(string text, Color? color = null, float size = 10, bool bold = false)
    {
        return new Label
        {
            Text = text,
            ForeColor = color ?? Text,
            Font = Body(size, bold ? FontStyle.Bold : FontStyle.Regular),
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
        };
    }

    public static Button Button(string text, int width = 104, bool primary = false)
    {
        var button = new StatusButton
        {
            Text = text,
            Width = width,
            Height = 35,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = primary ? Mint : Panel,
            ForeColor = primary ? Chart : Text,
            Cursor = Cursors.Hand,
            Font = Body(9, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 0)
        };
        button.FlatAppearance.BorderColor = primary ? Mint : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(147, 242, 213) : Color.FromArgb(36, 46, 54);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(89, 202, 170) : Color.FromArgb(41, 55, 62);
        return button;
    }

    public static FlowLayoutPanel Flow() => new()
    {
        Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(0),
        WrapContents = false, FlowDirection = FlowDirection.LeftToRight
    };

    public static NumericUpDown Number(int min, int max, string name) => new()
    {
        Minimum = min, Maximum = max, Width = 57, Height = 32, TextAlign = HorizontalAlignment.Center,
        BorderStyle = BorderStyle.FixedSingle, BackColor = Chart, ForeColor = Text, Font = Numeric(12),
        AccessibleName = name, Margin = new Padding(0, 4, 8, 0)
    };

    public static void AddCaption(FlowLayoutPanel flow, string chinese, string english)
    {
        var label = Label(chinese, Muted, 9).Caption(chinese, english);
        label.Margin = new Padding(0, 8, 9, 0);
        flow.Controls.Add(label);
    }

    public static string Name(Pedal pedal) => pedal switch
    {
        Pedal.Throttle => Language.Text("油门", "Throttle"),
        Pedal.Brake => Language.Text("刹车", "Brake"), _ => Language.Text("离合", "Clutch")
    };

    public static string Axis(Pedal pedal) => pedal switch
    {
        Pedal.Throttle => "X", Pedal.Brake => "Y", _ => "Z"
    };
}

internal sealed class StatusButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled)
        {
            base.OnPaint(e);
            return;
        }

        e.Graphics.Clear(Ui.Panel);
        using var border = new Pen(Ui.Border);
        e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Ui.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

internal sealed class PedalTile : Button
{
    private readonly Pedal pedal;
    private bool selected;
    private bool available;
    private double input;
    private double output;
    private string mapping = "";

    public PedalTile(Pedal pedal)
    {
        this.pedal = pedal;
        Text = Ui.Name(pedal);
        AccessibleName = Ui.Name(pedal);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 0, 9);
        DoubleBuffered = true;
    }

    public void RefreshLanguage()
    {
        Text = AccessibleName = Ui.Name(pedal);
        Invalidate();
    }

    public void ShowReading(bool isSelected, string axis, bool hasReading, PedalReading reading)
    {
        var nextInput = Math.Round(reading.Input * 100);
        var nextOutput = Math.Round(reading.Output * 100);
        if (selected == isSelected && mapping == axis && available == hasReading &&
            input == nextInput && output == nextOutput) return;
        selected = isSelected;
        mapping = axis;
        available = hasReading;
        input = nextInput;
        output = nextOutput;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        var bounds = ClientRectangle;
        using var panel = new SolidBrush(selected ? Color.FromArgb(26, 45, 44) : Ui.Panel);
        using var border = new Pen(Focused ? Ui.Text : selected ? Ui.Mint : Ui.Border);
        using var accent = new SolidBrush(Ui.Mint);
        using var track = new SolidBrush(Ui.Border);
        using var nameFont = Ui.Body(13, FontStyle.Bold);
        using var infoFont = Ui.Body(8.5f);
        using var number = Ui.Numeric(19, FontStyle.Bold);
        g.FillRectangle(panel, bounds);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        if (selected) g.FillRectangle(accent, 0, 0, 3, Height);
        TextRenderer.DrawText(g, Ui.Name(pedal), nameFont, new Point(13, 9), Ui.Text);
        TextRenderer.DrawText(g, available ? Language.Text($"{input:0}% 输入", $"{input:0}% input") : mapping,
            infoFont, new Point(13, 36), Ui.Muted);
        TextRenderer.DrawText(g, available ? $"{output:0}%" : "—", number,
            new Rectangle(75, 8, Width - 88, 34), available ? Ui.Mint : Ui.Muted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        g.FillRectangle(track, 13, Height - 14, Width - 26, 3);
        if (available) g.FillRectangle(accent, 13, Height - 14, (float)((Width - 26) * output / 100), 3);
    }
}

internal sealed class CurveControl : Control
{
    private bool dragging;
    private int selectedPoint = 2;
    private PedalCurve curve = PedalCurve.Linear;
    private PedalReading? feedback;

    public event Action<PedalCurve>? CurveChanged;

    public CurveControl()
    {
        AccessibleRole = AccessibleRole.Graphic;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Chart;
        ForeColor = Ui.Text;
        Dock = DockStyle.Fill;
        TabStop = true;
    }

    public void RefreshLanguage()
    {
        AccessibleName = Language.Text("踏板曲线编辑器", "Pedal curve editor");
        AccessibleDescription = Language.Text("按数字 1 到 3 选择控制点，方向键调整位置。也可以直接拖动控制点。",
            "Drag the control points, or press 1 through 3 to select a point and use the arrow keys.");
        Invalidate();
    }

    private RectangleF Plot
    {
        get
        {
            var scale = DeviceDpi / 96f;
            return new(59 * scale, 34 * scale, Math.Max(1, Width - 84 * scale), Math.Max(1, Height - 85 * scale));
        }
    }

    private double Lower => (double)curve.LowerDeadzone / 100;
    private double WidthAfterDeadzone => 1 - Lower - (double)curve.UpperDeadzone / 100;

    public void RefreshCurve(PedalCurve value)
    {
        curve = value;
        Invalidate();
    }

    public void ShowReading(PedalReading? value)
    {
        if (value == feedback) return;
        feedback = value;
        Invalidate();
    }

    private PointF At(double x, double y)
    {
        var bounds = Plot;
        return new(bounds.Left + (float)x * bounds.Width, bounds.Bottom - (float)y * bounds.Height);
    }

    private PointF HandleAt(int index)
    {
        var point = curve.Points[index];
        return At(Lower + WidthAfterDeadzone * point.X, point.Y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Plot;
        using var grid = new Pen(Ui.Border);
        using var reference = new Pen(Ui.Muted) { DashStyle = DashStyle.Dash };
        using var accent = new Pen(Ui.Mint, 2.5f) { LineJoin = LineJoin.Round };
        using var selected = new Pen(Ui.Text, 1.4f);
        using var pointBrush = new SolidBrush(Ui.Mint);
        using var inner = new SolidBrush(Ui.Chart);
        using var deadzone = new SolidBrush(Color.FromArgb(31, Ui.Amber));
        using var ticks = Ui.Numeric(9);
        using var labelFont = Ui.Body(9);
        TextRenderer.DrawText(g, Language.Text("游戏输出", "Game output"), labelFont, new Point((int)bounds.Left, 8), Ui.Muted);

        var lowerEdge = At(Lower, 0);
        var upperEdge = At(Lower + WidthAfterDeadzone, 0);
        g.FillRectangle(deadzone, bounds.Left, bounds.Top, lowerEdge.X - bounds.Left, bounds.Height);
        g.FillRectangle(deadzone, upperEdge.X, bounds.Top, Math.Max(0, bounds.Right - upperEdge.X), bounds.Height);
        for (var tick = 0; tick <= 4; tick++)
        {
            var value = tick / 4d;
            var left = At(0, value);
            var bottom = At(value, 0);
            var text = value.ToString("P0", CultureInfo.InvariantCulture).Replace(" ", "");
            g.DrawLine(grid, left, At(1, value));
            g.DrawLine(grid, bottom, At(value, 1));
            TextRenderer.DrawText(g, text, ticks, new Rectangle(0, (int)left.Y - 9, (int)bounds.Left - 8, 18),
                Ui.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, text, ticks, new Rectangle((int)bottom.X - 24, (int)bounds.Bottom + 4, 48, 19),
                Ui.Muted, TextFormatFlags.HorizontalCenter);
        }
        g.DrawLine(reference, At(0, 0), At(1, 1));
        TextRenderer.DrawText(g, Language.Text("踏板输入", "Pedal input"), labelFont,
            new Rectangle((int)bounds.Left, Height - 25, (int)bounds.Width, 20), Ui.Muted,
            TextFormatFlags.HorizontalCenter);

        var points = Enumerable.Range(0, curve.Points.Length).Select(HandleAt).ToList();
        points.Insert(0, At(0, 0));
        points.Add(At(1, 1));
        g.DrawLines(accent, [.. points]);
        for (var index = 1; index <= 3; index++)
        {
            var point = HandleAt(index);
            var box = new RectangleF(point.X - 5, point.Y - 5, 10, 10);
            g.FillRectangle(inner, box);
            g.DrawRectangle(Focused && selectedPoint == index ? selected : accent, box);
        }

        if (feedback is { } reading)
        {
            var current = At(reading.Input, reading.Output);
            g.FillEllipse(pointBrush, current.X - 2, current.Y - 2, 4, 4);
            g.DrawEllipse(selected, current.X - 8, current.Y - 8, 16, 16);
        }

        if (Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), Ui.Muted, Ui.Chart);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        for (var index = 1; index <= 3; index++)
        {
            var point = HandleAt(index);
            var distance = Math.Pow(e.X - point.X, 2) + Math.Pow(e.Y - point.Y, 2);
            if (distance > Math.Pow(13 * DeviceDpi / 96d, 2)) continue;
            Focus();
            selectedPoint = index;
            dragging = true;
            Capture = true;
            Invalidate();
            return;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = dragging || Enumerable.Range(1, 3).Any(index =>
        {
            var point = HandleAt(index);
            return Math.Abs(e.X - point.X) <= 12 && Math.Abs(e.Y - point.Y) <= 12;
        }) ? Cursors.Hand : Cursors.Default;
        if (!dragging) return;
        var bounds = Plot;
        SetPoint(new(((e.X - bounds.Left) / bounds.Width - Lower) / WidthAfterDeadzone,
            (bounds.Bottom - e.Y) / bounds.Height));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) dragging = false;
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is >= Keys.D1 and <= Keys.D3)
        {
            selectedPoint = e.KeyCode - Keys.D0;
            Invalidate();
            e.Handled = true;
            return;
        }

        var step = e.Shift ? .05 : .01;
        var point = curve.Points[selectedPoint];
        CurvePoint? moved = e.KeyCode switch
        {
            Keys.Left => point with { X = point.X - step },
            Keys.Right => point with { X = point.X + step },
            Keys.Up => point with { Y = point.Y + step },
            Keys.Down => point with { Y = point.Y - step },
            _ => null
        };
        if (moved is { } value)
        {
            SetPoint(value);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private void SetPoint(CurvePoint point)
    {
        curve = curve.Move(selectedPoint, new(Math.Round(point.X, 2), Math.Round(point.Y, 2)));
        CurveChanged?.Invoke(curve);
        Invalidate();
    }
}
