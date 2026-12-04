using System.Drawing.Drawing2D;
using System.Globalization;

namespace HePedalCurves;

internal static class Ui
{
    public static readonly Color Background = Color.FromArgb(239, 244, 249);
    public static readonly Color Panel = Color.FromArgb(255, 255, 255);
    public static readonly Color Chart = Color.FromArgb(255, 255, 255);
    public static readonly Color Border = Color.FromArgb(209, 220, 232);
    public static readonly Color Text = Color.FromArgb(32, 49, 69);
    public static readonly Color Muted = Color.FromArgb(80, 100, 122);
    public static readonly Color Accent = Color.FromArgb(26, 94, 197);
    public static readonly Color AccentWash = Color.FromArgb(227, 239, 254);
    public static readonly Color Amber = Color.FromArgb(149, 63, 12);

    public static int Pixels(Control control, int logical) => (int)Math.Round(logical * control.DeviceDpi / 96d);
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
            BackColor = primary ? Accent : Panel,
            ForeColor = primary ? Color.White : Text,
            Cursor = Cursors.Hand,
            Font = Body(9, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 0)
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(17, 74, 168) : Color.FromArgb(233, 241, 252);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(14, 59, 135) : Color.FromArgb(222, 235, 250);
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
        using var panel = new SolidBrush(selected ? Ui.AccentWash : Ui.Panel);
        using var border = new Pen(Focused ? Ui.Text : selected ? Ui.Accent : Ui.Border);
        using var accent = new SolidBrush(Ui.Accent);
        using var track = new SolidBrush(Ui.Border);
        using var nameFont = Ui.Body(13, FontStyle.Bold);
        using var infoFont = Ui.Body(8.5f);
        using var number = Ui.Numeric(19, FontStyle.Bold);
        g.FillRectangle(panel, bounds);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        int pad = Ui.Pixels(this, 13);
        int trackY = Height - Ui.Pixels(this, 12);
        if (selected) g.FillRectangle(accent, 0, 0, Ui.Pixels(this, 3), Height);
        TextRenderer.DrawText(g, Ui.Name(pedal), nameFont, new Point(pad, Ui.Pixels(this, 8)), Ui.Text);
        TextRenderer.DrawText(g, available ? Language.Text($"{input:0}% 输入", $"{input:0}% input") : mapping,
            infoFont, new Point(pad, Ui.Pixels(this, 35)), Ui.Muted);
        TextRenderer.DrawText(g, available ? $"{output:0}%" : "—", number,
            new Rectangle(Ui.Pixels(this, 64), Ui.Pixels(this, 7), Math.Max(1, Width - Ui.Pixels(this, 77)), Ui.Pixels(this, 33)),
            available ? Ui.Accent : Ui.Muted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        if (available && Width > 2 * pad)
        {
            int trackHeight = Ui.Pixels(this, 3);
            g.FillRectangle(track, pad, trackY, Width - 2 * pad, trackHeight);
            g.FillRectangle(accent, pad, trackY, (float)((Width - 2 * pad) * output / 100), trackHeight);
        }
    }
}

internal sealed class CurveControl : Control
{
    private bool dragging;
    private PedalCurve curve = PedalCurve.Linear;
    private PedalReading? feedback;
    private GraphicsPath? curvePath;
    private int selectedPoint = 2;

    public event Action<PedalCurve>? CurveChanged;
    public event Action? SelectionChanged;
    public int Count => curve.Points.Length;
    public bool CanEditInput => selectedPoint > 0 && selectedPoint < Count - 1;
    public bool CanEditOutput => selectedPoint > 0;
    public CurvePoint SelectedPoint => curve.Points[selectedPoint];
    public double SelectedInput => curve.InputAt(SelectedPoint.X);

    public CurveControl()
    {
        AccessibleRole = AccessibleRole.Graphic;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw |
            ControlStyles.StandardDoubleClick, true);
        BackColor = Ui.Chart;
        ForeColor = Ui.Text;
        Dock = DockStyle.Fill;
        TabStop = true;
    }

    public void RefreshLanguage()
    {
        AccessibleName = Language.Text("踏板曲线编辑器", "Pedal curve editor");
        AccessibleDescription = Language.Text(
            "双击添加，右键删除。Page Up 和 Page Down 切换控制点，方向键微调。",
            "Double-click to add, right-click to remove. Page Up and Page Down select a point. Use arrow keys to move it.");
        Invalidate();
    }

    private RectangleF Plot
    {
        get
        {
            var scale = DeviceDpi / 96f;
            return new(63 * scale, 39 * scale, Math.Max(1, Width - 149 * scale), Math.Max(1, Height - 92 * scale));
        }
    }

    public void RefreshCurve(PedalCurve value)
    {
        if (!ReferenceEquals(curve.Points, value.Points) || curve.LowerDeadzone != value.LowerDeadzone ||
            curve.UpperDeadzone != value.UpperDeadzone)
            ClearPath();
        curve = value;
        selectedPoint = Math.Clamp(selectedPoint, 0, Count - 1);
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
        return At(curve.InputAt(point.X), point.Y);
    }

    private GraphicsPath CreateCurvePath()
    {
        var path = new GraphicsPath();
        path.AddLine(At(0, 0), HandleAt(0));
        for (int i = 0; i < Count - 1; i++)
        {
            var left = curve.Points[i];
            var right = curve.Points[i + 1];
            double span = (right.X - left.X) / 3;
            path.AddBezier(HandleAt(i),
                At(curve.InputAt(left.X + span), left.Y + span * curve.SlopeAt(i)),
                At(curve.InputAt(right.X - span), right.Y - span * curve.SlopeAt(i + 1)),
                HandleAt(i + 1));
        }
        path.AddLine(HandleAt(Count - 1), At(1, curve.Points[^1].Y));
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int Px(int logical) => Ui.Pixels(this, logical);
        var bounds = Plot;
        using var grid = new Pen(Ui.Border);
        using var reference = new Pen(Color.FromArgb(116, 137, 164)) { DashStyle = DashStyle.Dash };
        using var accent = new Pen(Ui.Accent, 2.7f * DeviceDpi / 96f) { LineJoin = LineJoin.Round };
        using var secondaryPoint = new Pen(Ui.Accent, 1.3f * DeviceDpi / 96f);
        using var pointBrush = new SolidBrush(Ui.Accent);
        using var inner = new SolidBrush(Ui.Chart);
        using var deadzone = new SolidBrush(Color.FromArgb(29, 217, 131, 49));
        using var curveFill = new SolidBrush(Color.FromArgb(17, Ui.Accent));
        using var ticks = Ui.Numeric(10);
        using var labelFont = Ui.Body(10);
        TextRenderer.DrawText(g, Language.Text("游戏输出", "Game output"), labelFont, new Point((int)bounds.Left, Px(10)), Ui.Muted);

        var lowerEdge = At(curve.InputAt(0), 0);
        var upperEdge = At(curve.InputAt(1), 0);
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
            TextRenderer.DrawText(g, text, ticks, new Rectangle(0, (int)left.Y - Px(12), (int)bounds.Left - Px(9), Px(24)),
                Ui.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, text, ticks, new Rectangle((int)bottom.X - Px(26), (int)bounds.Bottom + Px(5), Px(52), Px(24)),
                Ui.Muted, TextFormatFlags.HorizontalCenter);
        }
        g.DrawLines(reference, [At(0, 0), lowerEdge, At(curve.InputAt(1), 1), At(1, 1)]);
        TextRenderer.DrawText(g, Language.Text("踏板输入", "Pedal input"), labelFont,
            new Rectangle((int)bounds.Left, Height - Px(25), (int)bounds.Width, Px(24)), Ui.Muted,
            TextFormatFlags.HorizontalCenter);

        curvePath ??= CreateCurvePath();
        using var area = (GraphicsPath)curvePath.Clone();
        area.AddLine(At(1, curve.Points[^1].Y), At(1, 0));
        area.CloseFigure();
        g.FillPath(curveFill, area);
        g.DrawPath(accent, curvePath);

        for (int index = 0; index < Count; index++)
        {
            if (index == selectedPoint) continue;
            var point = HandleAt(index);
            float radius = Px(4);
            var box = new RectangleF(point.X - radius, point.Y - radius, radius * 2, radius * 2);
            g.FillEllipse(inner, box);
            g.DrawEllipse(secondaryPoint, box);
        }

        if (feedback is { } reading)
        {
            var current = At(reading.Input, reading.Output);
            g.DrawEllipse(secondaryPoint, current.X - Px(7), current.Y - Px(7), Px(14), Px(14));
        }

        var chosen = HandleAt(selectedPoint);
        g.FillEllipse(inner, chosen.X - Px(7), chosen.Y - Px(7), Px(14), Px(14));
        g.DrawEllipse(accent, chosen.X - Px(6), chosen.Y - Px(6), Px(12), Px(12));
        g.FillEllipse(pointBrush, chosen.X - Px(2), chosen.Y - Px(2), Px(4), Px(4));

        var meter = new RectangleF(bounds.Right + Px(42), bounds.Top, Px(13), bounds.Height);
        using var meterTrack = new SolidBrush(Ui.AccentWash);
        g.FillRectangle(meterTrack, meter);
        if (feedback is { } live)
        {
            float filled = meter.Height * (float)Math.Clamp(live.Output, 0, 1);
            g.FillRectangle(pointBrush, meter.Left, meter.Bottom - filled, meter.Width, filled);
        }
        int meterLabelLeft = (int)bounds.Right + Px(14);
        int meterLabelWidth = Width - meterLabelLeft;
        TextRenderer.DrawText(g, Language.Text("输出预览", "Preview"), labelFont,
            new Rectangle(meterLabelLeft, Px(10), meterLabelWidth, Px(24)), Ui.Muted,
            TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, feedback is { } preview ? preview.Output.ToString("P0") : "—", ticks,
            new Rectangle(meterLabelLeft, (int)bounds.Bottom + Px(5), meterLabelWidth, Px(24)), Ui.Accent,
            TextFormatFlags.HorizontalCenter);

        if (Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Px(3), -Px(3)), Ui.Accent, Ui.Chart);
    }

    private int HitTest(Point location)
    {
        int nearest = -1;
        float radius = 12 * DeviceDpi / 96f;
        float closestSquared = radius * radius;
        for (int index = 0; index < Count; index++)
        {
            var point = HandleAt(index);
            float dx = location.X - point.X;
            float dy = location.Y - point.Y;
            float distanceSquared = dx * dx + dy * dy;
            if (distanceSquared >= closestSquared) continue;
            closestSquared = distanceSquared;
            nearest = index;
        }
        return nearest;
    }

    private void SelectPoint(int index)
    {
        selectedPoint = Math.Clamp(index, 0, Count - 1);
        SelectionChanged?.Invoke();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int index = HitTest(e.Location);
        if (index < 0) return;
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
        Focus();
        SelectPoint(index);
        if (e.Button == MouseButtons.Right)
        {
            RemovePoint();
            return;
        }
        if (!CanEditOutput) return;
        dragging = true;
        Capture = true;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var bounds = Plot;
        if (e.Button != MouseButtons.Left || !bounds.Contains(e.Location) || HitTest(e.Location) >= 0) return;
        InsertAt(curve.MapInput((e.X - bounds.Left) / bounds.Width));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = dragging || HitTest(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
        if (!dragging) return;
        var bounds = Plot;
        SetPoint(new(curve.MapInput((e.X - bounds.Left) / bounds.Width), (bounds.Bottom - e.Y) / bounds.Height));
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

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Insert or Keys.Delete ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.PageUp: SelectPoint(selectedPoint - 1); break;
            case Keys.PageDown: SelectPoint(selectedPoint + 1); break;
            case Keys.Insert: AddPoint(); break;
            case Keys.Delete: RemovePoint(); break;
            default:
                var step = e.Shift ? .01 : .001;
                var point = SelectedPoint;
                CurvePoint? moved = e.KeyCode switch
                {
                    Keys.Left => point with { X = point.X - step },
                    Keys.Right => point with { X = point.X + step },
                    Keys.Up => point with { Y = point.Y + step },
                    Keys.Down => point with { Y = point.Y - step },
                    _ => null
                };
                if (moved is not { } value) return;
                SetPoint(value);
                break;
        }
        e.Handled = true;
    }

    public void AddPoint()
    {
        if (Count >= PedalCurve.MaxPoints) return;
        int left = Math.Clamp(selectedPoint, 0, Count - 2);
        double best = curve.Points[left + 1].X - curve.Points[left].X;
        // Prefer the selected segment unless it is too narrow to hold another point.
        if (best < .005)
        {
            for (int i = 0; i < Count - 1; i++)
            {
                double width = curve.Points[i + 1].X - curve.Points[i].X;
                if (width <= best) continue;
                left = i;
                best = width;
            }
        }
        InsertAt((curve.Points[left].X + curve.Points[left + 1].X) / 2);
    }

    private void InsertAt(double mapped)
    {
        var updated = curve.Insert(mapped, out int index);
        if (ReferenceEquals(updated, curve)) return;
        UpdatePoints(updated, index);
    }

    public void RemovePoint()
    {
        if (!CanEditInput) return;
        UpdatePoints(curve.Remove(selectedPoint), Math.Min(selectedPoint, Count - 3));
    }

    public void SetPoint(CurvePoint point)
    {
        var moved = curve.Move(selectedPoint, point);
        if (ReferenceEquals(moved, curve)) return;
        UpdatePoints(moved, selectedPoint);
    }

    private void UpdatePoints(PedalCurve updated, int index)
    {
        RefreshCurve(updated);
        SelectPoint(index);
        CurveChanged?.Invoke(updated);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnResize(EventArgs e) { ClearPath(); base.OnResize(e); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearPath();
        base.Dispose(disposing);
    }

    private void ClearPath()
    {
        curvePath?.Dispose();
        curvePath = null;
    }
}
