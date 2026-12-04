using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace HePedalCurves;

internal sealed class MainForm : Form
{
    private readonly ComboBox devices = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
        BackColor = Ui.Panel, ForeColor = Ui.Text, Width = 348,
        AccessibleName = "输入设备", Margin = new Padding(0, 4, 8, 0), DropDownWidth = 440
    };
    private readonly Label deviceStatus = Ui.Label("选择踏板控制盒", Ui.Muted, 9);
    private readonly Label curveTitle = Ui.Label("刹车输出曲线", size: 17, bold: true);
    private readonly Label axisStatus = Ui.Label("", Ui.Muted, 9);
    private readonly Label outputStatus = Ui.Label("输出已停止", Ui.Muted, 9);
    private readonly Button calibrate = Ui.Button("校准踏板", 103);
    private readonly Button arm = Ui.Button("启动游戏输出", 145, primary: true);
    private readonly Button update = Ui.Button("检查更新", 118);
    private readonly Button support = Ui.Button("赞助", 83).Caption("赞助", "Sponsor");
    private readonly Button language = Ui.Button("English", 80);
    private readonly NumericUpDown outputId = Ui.Number(1, 16, "vJoy 设备编号");
    private readonly NumericUpDown lower = Ui.Number(0, 30, "起始死区百分比");
    private readonly NumericUpDown upper = Ui.Number(0, 30, "末端死区百分比");
    private readonly CurveControl chart = new();
    private readonly PedalTile[] tiles = Enum.GetValues<Pedal>().Select(pedal => new PedalTile(pedal)).ToArray();
    private readonly TrackBar simulator = new()
    {
        Minimum = 0, Maximum = 100, Value = 50, TickStyle = TickStyle.None, Dock = DockStyle.Fill,
        AutoSize = false, Height = 28, Margin = new Padding(0), AccessibleName = "模拟踩踏百分比"
    };
    private readonly Label readings = Ui.Label("", Ui.Muted, 9);
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 400 };
    private readonly bool previewOnly;
    private Preferences preferences = Preferences.Empty;
    private DeviceSettings settings = DeviceSettings.Default;
    private InputEngine? engine;
    private Guid selectedDevice;
    private Pedal selectedPedal = Pedal.Brake;
    private long armToken;
    private long nextToken;
    private bool configuring;
    private bool dirty;
    private bool savingError;
    private bool updating;
    private Bilingual? discoveryError;
    private readonly CancellationTokenSource updateLifetime = new();

    public MainForm(bool previewOnly = false)
    {
        this.previewOnly = previewOnly;
        Text = "HE 踏板曲线";
        Font = Ui.Body();
        ForeColor = Ui.Text;
        BackColor = Ui.Background;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(920, 675);
        ClientSize = new Size(1060, 725);

        if (!previewOnly)
        {
            try { preferences = Preferences.Load(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                savingError = true;
            }
        }
        Language.Selection = preferences.Language;
        if (preferences.Devices.TryGetValue(Guid.Empty, out var demo)) settings = demo;
        outputId.Value = preferences.OutputId;
        Controls.Add(BuildLayout());
        BindEvents();
        RefreshLanguage();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (previewOnly) return;
        engine = new InputEngine(Handle);
        DiscoverDevices();
        refreshTimer.Start();
    }

    private TableLayoutPanel BuildLayout()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(24, 20, 24, 15), ColumnCount = 2, RowCount = 3
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 216));
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 101));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 59));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 0, 0, 13)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 450));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(Ui.Label("HE 踏板曲线", size: 23, bold: true).Caption("HE 踏板曲线", "HE Pedal Curves"), 0, 0);
        var refresh = Ui.Button("刷新设备", 86).Caption("刷新设备", "Refresh");
        refresh.Click += (_, _) => DiscoverDevices();
        var inputControls = Ui.Flow();
        inputControls.Controls.AddRange([devices, refresh]);
        var actions = Ui.Flow();
        actions.FlowDirection = FlowDirection.RightToLeft;
        actions.Controls.AddRange([language, support, update]);
        header.Controls.Add(actions, 1, 0);
        header.Controls.Add(inputControls, 1, 1);
        deviceStatus.Margin = new Padding(0, 10, 8, 0);
        header.Controls.Add(deviceStatus, 0, 1);
        page.Controls.Add(header, 0, 0);
        page.SetColumnSpan(header, 2);

        var side = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Margin = new Padding(0, 0, 19, 0)
        };
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        for (var i = 0; i < 3; i++) side.RowStyles.Add(new RowStyle(SizeType.Absolute, 83));
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        side.Controls.Add(Ui.Label("踏板", Ui.Muted, 9, true).Caption("踏板", "Pedals"), 0, 0);
        for (var i = 0; i < tiles.Length; i++) side.Controls.Add(tiles[i], 0, i + 1);
        calibrate.Dock = DockStyle.Fill;
        calibrate.Margin = new Padding(0, 4, 0, 5);
        side.Controls.Add(calibrate, 0, 4);
        page.Controls.Add(side, 0, 1);

        var editor = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Margin = new Padding(0)
        };
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        editor.Controls.Add(curveTitle, 0, 0);
        var presets = Ui.Flow();
        foreach (var (chinese, english, preset) in new[]
        {
            ("线性", "Linear", CurvePreset.Linear), ("前段柔和", "Soft start", CurvePreset.Soft),
            ("前段灵敏", "Fast start", CurvePreset.Fast)
        })
        {
            var button = Ui.Button(chinese, 92).Caption(chinese, english);
            button.Click += (_, _) => UpdateCurve(CurrentCurve with { Points = PedalCurve.PresetPoints(preset) });
            presets.Controls.Add(button);
        }
        axisStatus.Margin = new Padding(5, 9, 0, 0);
        presets.Controls.Add(axisStatus);
        editor.Controls.Add(presets, 0, 1);
        editor.Controls.Add(chart, 0, 2);
        var chartHint = Ui.Label("", Ui.Muted, 8.5f).Caption("拖动方点调整曲线。虚线是线性参考。",
            "Drag the control points. The dashed line shows a 1:1 response.");
        chartHint.Margin = new Padding(2, 5, 0, 0);
        editor.Controls.Add(chartHint, 0, 3);
        readings.Margin = new Padding(2, 7, 0, 0);
        editor.Controls.Add(readings, 0, 4);
        editor.Controls.Add(simulator, 0, 5);
        var deadzones = Ui.Flow();
        Ui.AddCaption(deadzones, "起始死区（%）", "Start deadzone (%)");
        deadzones.Controls.Add(lower);
        Ui.AddCaption(deadzones, "末端死区（%）", "End deadzone (%)");
        deadzones.Controls.Add(upper);
        editor.Controls.Add(deadzones, 0, 6);
        page.Controls.Add(editor, 1, 1);

        var footer = Ui.Flow();
        footer.Padding = new Padding(0, 13, 0, 0);
        Ui.AddCaption(footer, "vJoy 设备", "vJoy device");
        footer.Controls.Add(outputId);
        footer.Controls.Add(arm);
        outputStatus.Margin = new Padding(5, 8, 0, 0);
        footer.Controls.Add(outputStatus);
        page.Controls.Add(footer, 0, 2);
        page.SetColumnSpan(footer, 2);
        return page;
    }

    private PedalCurve CurrentCurve => settings.Get(selectedPedal).Curve;

    private void BindEvents()
    {
        for (var i = 0; i < tiles.Length; i++)
        {
            var pedal = (Pedal)i;
            tiles[i].Click += (_, _) => SelectPedal(pedal);
        }
        devices.SelectedIndexChanged += (_, _) =>
        {
            if (!configuring && devices.SelectedItem is InputDevice device)
                SetDevice(device.Id);
        };
        lower.ValueChanged += (_, _) =>
        {
            if (!configuring) UpdateCurve(CurrentCurve with { LowerDeadzone = lower.Value });
        };
        upper.ValueChanged += (_, _) =>
        {
            if (!configuring) UpdateCurve(CurrentCurve with { UpperDeadzone = upper.Value });
        };
        chart.CurveChanged += UpdateCurve;
        simulator.ValueChanged += (_, _) => RefreshReadings();
        outputId.ValueChanged += (_, _) => { StopOutput(); MarkDirty(); };
        arm.Click += (_, _) => ToggleOutput();
        calibrate.Click += (_, _) => Calibrate();
        update.Click += async (_, _) => await CheckForUpdate();
        support.Click += (_, _) => OpenSponsorPage();
        language.Click += (_, _) =>
        {
            Language.Selection = Language.Chinese ? AppLanguage.English : AppLanguage.Chinese;
            RefreshLanguage();
            MarkDirty();
        };
        refreshTimer.Tick += (_, _) => RefreshReadings();
        saveTimer.Tick += (_, _) => FlushPreferences();
    }

    private void RefreshLanguage()
    {
        Language.RefreshTree(this);
        Text = Language.Text("HE 踏板曲线", "HE Pedal Curves");
        language.Text = Language.Text("English", "中文");
        devices.AccessibleName = Language.Text("输入设备", "Input device");
        outputId.AccessibleName = Language.Text("vJoy 设备编号", "vJoy device number");
        lower.AccessibleName = Language.Text("起始死区百分比", "Start deadzone percent");
        upper.AccessibleName = Language.Text("末端死区百分比", "End deadzone percent");
        simulator.AccessibleName = Language.Text("模拟踩踏百分比", "Simulated pedal input percent");
        calibrate.Text = Language.Text("校准踏板", "Calibrate pedals");
        if (!updating) update.Text = Language.Text("检查更新", "Check updates");
        foreach (var tile in tiles) tile.RefreshLanguage();
        chart.RefreshLanguage();
        SelectPedal(selectedPedal);
    }

    private void SelectPedal(Pedal pedal)
    {
        selectedPedal = pedal;
        curveTitle.Text = Language.Text($"{Ui.Name(pedal)}输出曲线", $"{Ui.Name(pedal)} output curve");
        configuring = true;
        lower.Value = CurrentCurve.LowerDeadzone;
        upper.Value = CurrentCurve.UpperDeadzone;
        configuring = false;
        chart.RefreshCurve(CurrentCurve);
        RefreshReadings();
    }

    private void UpdateCurve(PedalCurve curve)
    {
        settings = settings.Replace(selectedPedal, settings.Get(selectedPedal) with { Curve = curve });
        chart.RefreshCurve(curve);
        PublishSettings();
        MarkDirty();
        RefreshReadings();
    }

    private void DiscoverDevices()
    {
        if (previewOnly) return;
        InputDevice[] found;
        try
        {
            found = InputEngine.Discover();
            discoveryError = null;
        }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or InvalidOperationException or
            System.Runtime.InteropServices.COMException or DllNotFoundException)
        {
            discoveryError = new($"无法读取控制器列表（0x{ex.HResult:X8}）。",
                $"Cannot list controllers (0x{ex.HResult:X8}).");
            RefreshReadings();
            return;
        }
        var desired = selectedDevice != Guid.Empty ? selectedDevice : preferences.SelectedDevice;
        var preferred = found.FirstOrDefault(device => device.Id == desired)
            ?? found.FirstOrDefault(device => device.Name.Contains("Heusinkveld", StringComparison.OrdinalIgnoreCase))
            ?? (found.Length == 1 ? found[0] : null);
        configuring = true;
        devices.BeginUpdate();
        devices.Items.Clear();
        devices.Items.AddRange(found);
        devices.SelectedItem = preferred;
        devices.EndUpdate();
        configuring = false;
        if (preferred is not null)
            SetDevice(preferred.Id);
        else if (selectedDevice != Guid.Empty)
            SetDevice(Guid.Empty);
        RefreshReadings();
    }

    private void SetDevice(Guid id)
    {
        if (selectedDevice == id) return;
        preferences.Devices[selectedDevice] = settings;
        armToken = 0;
        selectedDevice = id;
        settings = preferences.Devices.GetValueOrDefault(id)
            ?? preferences.Devices.GetValueOrDefault(Guid.Empty) ?? DeviceSettings.Default;
        PublishSettings();
        MarkDirty();
        SelectPedal(selectedPedal);
    }

    private EngineSample CurrentSample => engine?.Sample ?? EngineSample.Empty;

    private void RefreshReadings()
    {
        var sample = CurrentSample;
        bool connected = sample.Connected && selectedDevice != Guid.Empty && sample.Device == selectedDevice;
        var map = settings.Get(selectedPedal).Map;
        var measured = map is not null && connected;
        double fakeInput = simulator.Value / 100d;
        var reading = measured ? sample.Get(selectedPedal) : new PedalReading(fakeInput, CurrentCurve.Evaluate(fakeInput));
        for (var i = 0; i < tiles.Length; i++)
        {
            var pedal = (Pedal)i;
            var pedalMap = settings.Get(pedal).Map;
            tiles[i].ShowReading(pedal == selectedPedal,
                pedalMap is not null ? Language.Text($"{AxisValues.Name(pedalMap.Axis)} 轴已校准",
                    $"{AxisValues.Name(pedalMap.Axis)} calibrated") : Language.Text("待校准", "Needs calibration"),
                connected && pedalMap is not null, sample.Get(pedal));
        }
        axisStatus.Text = map is not null ? Language.Text($"输入 {AxisValues.Name(map.Axis)} 轴 → vJoy {Ui.Axis(selectedPedal)} 轴",
            $"{AxisValues.Name(map.Axis)} → vJoy {Ui.Axis(selectedPedal)}") :
            Language.Text($"输出 vJoy {Ui.Axis(selectedPedal)} 轴", $"vJoy {Ui.Axis(selectedPedal)} output");
        var inputLabel = measured ? Language.Text("实时踩踏", "Live input") : Language.Text("模拟踩踏", "Simulated input");
        var outputLabel = sample.OutputActive && measured ? Language.Text("游戏输出", "Game output") : Language.Text("曲线输出", "Curve output");
        readings.Text = $"{inputLabel} {reading.Input:P0}     |     {outputLabel} {reading.Output:P0}";
        simulator.Enabled = !measured;
        chart.ShowReading(reading);
        calibrate.Enabled = connected;
        outputId.Enabled = armToken == 0 || sample.OutputError is not null;
        arm.Enabled = (connected && settings.Ready) || sample.OutputActive;
        var outputFailed = sample.Device == selectedDevice && sample.OutputError is not null;
        arm.Text = armToken != 0 && !outputFailed ? Language.Text("停止游戏输出", "Stop game output") :
            Language.Text("启动游戏输出", "Start game output");
        outputStatus.Text = sample.OutputError?.Text ?? (sample.OutputActive ? Language.Text($"正在输出到 vJoy {outputId.Value}", $"Sending to vJoy {outputId.Value}") :
            savingError ? Language.Text("读取或保存设置失败", "Could not read or save settings") : Language.Text("输出已停止", "Output stopped"));
        outputStatus.ForeColor = sample.OutputActive ? Ui.Mint : outputFailed || savingError ? Ui.Amber : Ui.Muted;
        deviceStatus.Text = discoveryError?.Text ?? (connected ? Language.Text("输入设备已连接", "Input device connected") : selectedDevice != Guid.Empty ?
            sample.InputError?.Text ?? Language.Text("正在读取踏板…", "Connecting to pedals…") :
            Language.Text("连接踏板后刷新设备", "Connect the pedals, then refresh the device list"));
        deviceStatus.ForeColor = connected ? Ui.Mint : Ui.Muted;
    }

    private void ToggleOutput()
    {
        var sample = CurrentSample;
        if (armToken != 0 && sample.OutputError is null)
        {
            StopOutput();
        }
        else if (sample.Connected && sample.Device == selectedDevice && settings.Ready)
        {
            armToken = ++nextToken;
            PublishSettings();
        }
        RefreshReadings();
    }

    private void StopOutput()
    {
        armToken = 0;
        PublishSettings();
    }

    private void Calibrate()
    {
        if (!CurrentSample.Connected || CurrentSample.Device != selectedDevice) return;
        StopOutput();
        using var dialog = new CalibrationForm(selectedDevice, () => CurrentSample);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var pedal in Enum.GetValues<Pedal>())
            settings = settings.Replace(pedal, settings.Get(pedal) with { Map = dialog.GetMap(pedal) });
        PublishSettings();
        MarkDirty();
        RefreshReadings();
    }

    private async Task CheckForUpdate()
    {
        if (updating) return;
        updating = true;
        update.Enabled = false;
        update.Text = Language.Text("正在检查…", "Checking…");
        var token = updateLifetime.Token;
        try
        {
            var service = new UpdateService();
            var release = await service.CheckAsync(token);
            if (IsDisposed || token.IsCancellationRequested) return;
            if (release is null)
            {
                MessageBox.Show(this, Language.Text($"当前版本 {UpdateService.CurrentVersion} 已是最新正式版。",
                    $"You have the latest stable version ({UpdateService.CurrentVersion})."),
                    Language.Text("检查更新", "Check updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var prompt = Language.Text($"发现新版本 {release.Tag}。是否下载并打开安装程序？\n打开安装程序后，踏板输出将停止，本程序会关闭。",
                $"Version {release.Tag} is available. Download and open its installer?\nPedal output will stop and the app will close when the installer opens.");
            if (MessageBox.Show(this, prompt, Language.Text("软件更新", "Software update"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            update.Text = Language.Text("正在下载…", "Downloading…");
            var progress = new Progress<int>(percent =>
            {
                if (updating && !IsDisposed && !token.IsCancellationRequested)
                    update.Text = Language.Text($"下载 {percent}%", $"Download {percent}%");
            });
            var installer = await service.DownloadAsync(release, progress, token);
            if (IsDisposed || token.IsCancellationRequested) return;
            var launch = new ProcessStartInfo(installer) { UseShellExecute = true };
            using var process = Process.Start(launch) ?? throw new InvalidOperationException("Installer did not start.");
            Close();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or CryptographicException
            or FormatException or InvalidOperationException or KeyNotFoundException or Win32Exception
            or UnauthorizedAccessException or OperationCanceledException)
        {
            if (token.IsCancellationRequested || IsDisposed) return;
            var message = ex is CryptographicException or InvalidDataException or FormatException
                ? Language.Text("更新包未通过校验。请稍后重试。", "The update could not be verified. Try again later.")
                : Language.Text("更新未完成。请检查网络或稍后再试。", "Update failed. Check your connection or try again later.");
            MessageBox.Show(this, message, Language.Text("更新未完成", "Update failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            updating = false;
            if (!IsDisposed)
            {
                update.Enabled = true;
                update.Text = Language.Text("检查更新", "Check updates");
            }
        }
    }

    private void OpenSponsorPage()
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(UpdateService.SponsorUrl) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            MessageBox.Show(this, UpdateService.SponsorUrl, Language.Text("赞助", "Sponsor"));
        }
    }

    private void PublishSettings() =>
        engine?.Apply(new(selectedDevice, settings, (uint)outputId.Value, armToken));

    private void MarkDirty()
    {
        if (previewOnly) return;
        dirty = true;
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void FlushPreferences()
    {
        saveTimer.Stop();
        if (!dirty) return;
        preferences.Devices[selectedDevice] = settings;
        preferences = preferences with
        {
            SelectedDevice = selectedDevice == Guid.Empty ? preferences.SelectedDevice : selectedDevice,
            OutputId = (uint)outputId.Value,
            Language = Language.Selection
        };
        try
        {
            preferences.Save();
            dirty = savingError = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            savingError = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        updateLifetime.Cancel();
        refreshTimer.Stop();
        engine?.Dispose();
        engine = null;
        FlushPreferences();
        refreshTimer.Dispose();
        saveTimer.Dispose();
    }
}
