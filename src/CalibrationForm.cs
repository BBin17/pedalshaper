namespace HePedalCurves;

internal sealed class CalibrationForm : Form
{
    private readonly Func<EngineSample> read;
    private readonly Guid device;
    private readonly AxisMap?[] maps = new AxisMap?[3];
    private readonly System.Windows.Forms.Timer sampleTimer = new() { Interval = 25 };
    private readonly Label stepLabel = Ui.Label("", Ui.Accent, 10, true);
    private readonly Label heading = Ui.Label("", size: 20, bold: true);
    private readonly Label instruction = Ui.Label("", Ui.Muted);
    private readonly Label status = Ui.Label("", Ui.Muted, 10);
    private readonly ProgressBar preview = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 2) };
    private readonly Button confirm = Ui.Button("", 145, primary: true);
    private readonly Button retry = Ui.Button(Language.Text("重新采样", "Sample again"), 104);
    private readonly Button skip = Ui.Button(Language.Text("跳过离合", "Skip clutch"), 92);
    private PedalCalibration? calibration;
    private EngineSample? lastSample;
    private int index;

    public CalibrationForm(Guid device, Func<EngineSample> read)
    {
        SuspendLayout();
        this.device = device;
        this.read = read;
        Text = Language.Text("校准踏板", "Pedal calibration");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(516, 266);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Ui.Background;
        ForeColor = Ui.Text;
        Font = Ui.Body();

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 7 };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        grid.Controls.Add(stepLabel, 0, 0);
        grid.Controls.Add(heading, 0, 1);
        instruction.AutoSize = status.AutoSize = false;
        instruction.Dock = status.Dock = DockStyle.Fill;
        instruction.TextAlign = status.TextAlign = ContentAlignment.TopLeft;
        grid.Controls.Add(instruction, 0, 2);
        grid.Controls.Add(status, 0, 3);
        preview.AccessibleName = Language.Text("校准后踏板输入", "Calibrated pedal input");
        grid.Controls.Add(preview, 0, 4);
        var actions = Ui.Flow();
        var cancel = Ui.Button(Language.Text("取消", "Cancel"), 82);
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([confirm, retry, skip, cancel]);
        grid.Controls.Add(actions, 0, 6);
        Controls.Add(grid);
        CancelButton = cancel;
        AcceptButton = confirm;
        confirm.Click += (_, _) => Confirm();
        retry.Click += (_, _) => StartSampling();
        skip.Click += (_, _) =>
        {
            if (CurrentSample() is not null) FinishOrAdvance();
        };
        sampleTimer.Tick += (_, _) => ReadPedal();
        ShowStep();
        ResumeLayout(true);
    }

    public AxisMap? GetMap(Pedal pedal) => maps[(int)pedal];

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        sampleTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) sampleTimer.Dispose();
        base.Dispose(disposing);
    }

    private void ShowStep()
    {
        var pedal = Ui.Name((Pedal)index);
        calibration = null;
        lastSample = null;
        stepLabel.Text = Language.Text($"校准 {index + 1} / 3", $"Calibration {index + 1} / 3");
        heading.Text = pedal;
        instruction.Text = Language.Text("松开所有踏板。开始采样后，等提示再踩。",
            "Release all pedals. After starting, wait for the prompt before pressing.");
        confirm.Text = Language.Text("开始采样", "Start sampling");
        confirm.Enabled = true;
        retry.Visible = preview.Visible = false;
        skip.Visible = index == (int)Pedal.Clutch;
        status.Text = "";
    }

    private EngineSample? CurrentSample()
    {
        var sample = read();
        if (sample.Connected && sample.Device == device) return sample;

        sampleTimer.Stop();
        preview.Visible = false;
        status.ForeColor = Ui.Amber;
        status.Text = Language.Text("踏板已断开。请重新连接，再打开校准。",
            "The pedals disconnected. Reconnect them and reopen calibration.");
        confirm.Enabled = retry.Enabled = skip.Enabled = false;
        return null;
    }

    private void StartSampling()
    {
        if (CurrentSample() is null) return;
        calibration = new PedalCalibration(maps);
        lastSample = null;
        instruction.Text = Language.Text("保持所有踏板松开，等提示再踩。",
            "Keep all pedals released until prompted to press.");
        status.ForeColor = Ui.Muted;
        status.Text = Language.Text("正在采集松开位置…", "Reading the released position…");
        confirm.Text = Language.Text("采样中", "Sampling");
        confirm.Enabled = false;
        retry.Visible = true;
        preview.Visible = false;
    }

    private void ReadPedal()
    {
        var sample = CurrentSample();
        if (sample is null || calibration is null || ReferenceEquals(sample, lastSample)) return;
        lastSample = sample;

        switch (calibration.Observe(sample.Axes))
        {
            case CalibrationUpdate.RestRecorded:
                instruction.Text = index == (int)Pedal.Brake
                    ? Language.Text("只踩刹车。踩到你平时想用作满刹的力度，稍停后完全松开，做两次。",
                        "Press only the brake. Hold your intended full braking force briefly, then release fully. Do this twice.")
                    : Language.Text($"只踩{heading.Text}。踩到目标位置，稍停后完全松开，做两次。",
                        $"Press only the {heading.Text.ToLowerInvariant()}. Hold at your target briefly, then release fully. Do this twice.");
                ShowProgress(calibration.CompletedStrokes);
                break;
            case CalibrationUpdate.StrokeRecorded:
                ShowProgress(calibration.CompletedStrokes);
                break;
            case CalibrationUpdate.InvalidStroke:
                status.ForeColor = Ui.Amber;
                status.Text = Language.Text($"已记录 {calibration.CompletedStrokes} / {PedalCalibration.RequiredStrokes} 次。请只踩当前踏板。",
                    $"{calibration.CompletedStrokes} of {PedalCalibration.RequiredStrokes} recorded. Press only this pedal.");
                break;
            case CalibrationUpdate.Complete:
                instruction.Text = Language.Text("再踩一遍，确认松开为 0%，踩到目标力度或行程时为 100%。",
                    "Press once more. Check for 0% when released and 100% at your intended force or travel.");
                confirm.Text = index == (int)Pedal.Clutch
                    ? Language.Text("保存校准", "Save calibration")
                    : Language.Text("确认并继续", "Confirm and continue");
                confirm.Enabled = true;
                status.ForeColor = Ui.Accent;
                preview.Visible = true;
                break;
        }

        if (calibration.Result is { } map)
        {
            double input = map.Read(sample.Axes);
            int percent = input is 0 or 1 ? (int)(input * 100) : Math.Clamp((int)Math.Round(input * 100), 1, 99);
            preview.Value = percent;
            status.Text = Language.Text($"校准输入  {percent}%", $"Calibrated input  {percent}%");
        }
    }

    private void ShowProgress(int strokes)
    {
        status.ForeColor = Ui.Muted;
        status.Text = Language.Text($"已记录 {strokes} / {PedalCalibration.RequiredStrokes} 次踩放",
            $"{strokes} of {PedalCalibration.RequiredStrokes} presses recorded");
    }

    private void Confirm()
    {
        if (calibration is null)
            StartSampling();
        else if (calibration.Result is { } map && CurrentSample() is not null)
        {
            maps[index] = map;
            FinishOrAdvance();
        }
    }

    private void FinishOrAdvance()
    {
        if (index == (int)Pedal.Clutch)
        {
            sampleTimer.Stop();
            DialogResult = DialogResult.OK;
            Close();
            return;
        }
        index++;
        ShowStep();
        confirm.Focus();
    }
}
