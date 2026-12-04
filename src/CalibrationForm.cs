namespace HePedalCurves;

internal sealed class CalibrationForm : Form
{
    private readonly Func<EngineSample> read;
    private readonly Guid device;
    private readonly AxisMap?[] maps = new AxisMap?[3];
    private readonly Label stepLabel = Ui.Label("", Ui.Accent, 10, true);
    private readonly Label heading = Ui.Label("", size: 20, bold: true);
    private readonly Label instruction = Ui.Label("", Ui.Muted);
    private readonly Label status = Ui.Label("", Ui.Amber, 9);
    private readonly Button record = Ui.Button("", 188, primary: true);
    private readonly Button skip = Ui.Button(Language.Text("跳过离合", "Skip clutch"), 105);
    private AxisValues? released;
    private int index;

    public CalibrationForm(Guid device, Func<EngineSample> read)
    {
        SuspendLayout();
        this.device = device;
        this.read = read;
        Text = Language.Text("校准踏板", "Pedal calibration");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(516, 300);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Ui.Background;
        ForeColor = Ui.Text;
        Font = Ui.Body();

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 5 };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        grid.Controls.Add(stepLabel, 0, 0);
        grid.Controls.Add(heading, 0, 1);
        instruction.MaximumSize = status.MaximumSize = new Size(456, 0);
        grid.Controls.Add(instruction, 0, 2);
        grid.Controls.Add(status, 0, 3);
        var actions = Ui.Flow();
        var cancel = Ui.Button(Language.Text("取消", "Cancel"), 94);
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([record, skip, cancel]);
        grid.Controls.Add(actions, 0, 4);
        Controls.Add(grid);
        CancelButton = cancel;
        AcceptButton = record;
        record.Click += (_, _) => CapturePosition();
        skip.Click += (_, _) => FinishOrAdvance();
        ShowStep();
        ResumeLayout(true);
    }

    public AxisMap? GetMap(Pedal pedal) => maps[(int)pedal];

    private void ShowStep()
    {
        var pedal = Ui.Name((Pedal)index);
        stepLabel.Text = Language.Text($"校准 {index + 1} / 3", $"Calibration {index + 1} / 3");
        heading.Text = released is null ? Language.Text($"松开{pedal}", $"Release the {pedal.ToLowerInvariant()}") :
            Language.Text($"踩住{pedal}", $"Hold the {pedal.ToLowerInvariant()}");
        instruction.Text = released is null
            ? Language.Text($"松开所有踏板，等{pedal}回到静止位置，再记录 0%。",
                "Release every pedal and wait for it to settle before recording 0%.")
            : Language.Text($"只踩{pedal}，保持在你想作为 100% 的位置，再记录。",
                $"Press only the {pedal.ToLowerInvariant()} and hold it where you want 100% output.");
        record.Text = released is null ? Language.Text("记录松开位置（0%）", "Record released (0%)") :
            Language.Text("记录踩下位置（100%）", "Record pressed (100%)");
        skip.Visible = index == (int)Pedal.Clutch;
        status.Text = "";
    }

    private void CapturePosition()
    {
        var sample = read();
        if (!sample.Connected || sample.Device != device)
        {
            status.Text = Language.Text("踏板已断开。重新连接后，请从头校准。",
                "The pedals disconnected. Reconnect them and restart calibration.");
            record.Enabled = skip.Enabled = false;
            return;
        }

        if (released is null)
        {
            released = sample.Axes;
            ShowStep();
            return;
        }

        var map = AxisMap.Detect(released.Value, sample.Axes, maps);
        if (map is null)
        {
            status.Text = Language.Text("未辨认出单一踏板轴。请只踩当前踏板，再记录一次。",
                "Could not identify a single axis. Press only this pedal and record again.");
            return;
        }

        maps[index] = map;
        FinishOrAdvance();
    }

    private void FinishOrAdvance()
    {
        if (index == (int)Pedal.Clutch)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }
        released = null;
        index++;
        ShowStep();
        record.Focus();
    }
}
