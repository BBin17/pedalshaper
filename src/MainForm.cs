using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace HePedalCurves;

internal sealed class MainForm : Form
{
    private readonly ComboBox devices = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Standard,
        BackColor = Ui.Panel, ForeColor = Ui.Text, Width = 265,
        AccessibleName = "输入设备", Margin = new Padding(0, 6, 8, 0), DropDownWidth = 440
    };
    private readonly Label deviceStatus = Ui.Label("选择踏板控制盒", Ui.Muted, 9);
    private readonly Label curveTitle = Ui.Label("刹车输出曲线", size: 17, bold: true);
    private readonly Label axisStatus = Ui.Label("", Ui.Muted, 9);
    private readonly Label outputStatus = Ui.Label("输出已停止", Ui.Muted, 9);
    private readonly Label saveStatus = Ui.Label("", Ui.Muted, 9);
    private readonly Button calibrate = Ui.Button("校准踏板", 103);
    private readonly Button arm = Ui.Button("启动游戏输出", 145, primary: true);
    private readonly Button save = Ui.Button("保存设置", 108).Caption("保存设置", "Save settings");
    private readonly Button update = Ui.Button("检查更新", 118);
    private readonly Button support = Ui.Button("赞助", 83).Caption("赞助", "Sponsor");
    private readonly Button about = Ui.Button("关于", 78).Caption("关于", "About");
    private readonly Button settingsButton = Ui.Button("设置", 92).Caption("设置", "Settings");
    private readonly NumericUpDown lower = Ui.Number(0, 30, "起始死区百分比");
    private readonly NumericUpDown upper = Ui.Number(0, 30, "末端死区百分比");
    private readonly CurveControl chart = new();
    private readonly Button addPoint = Ui.Button("添加点", 108).Caption("+ 添加点", "+ Add point");
    private readonly Button removePoint = Ui.Button("删除点", 108).Caption("删除点", "Remove point");
    private readonly Label pointCount = Ui.Label("", Ui.Muted, 9);
    private readonly NumericUpDown pointInput = Ui.Number(0, 100, "控制点输入百分比");
    private readonly NumericUpDown pointOutput = Ui.Number(0, 100, "控制点输出百分比");
    private readonly PedalTile[] tiles = Enum.GetValues<Pedal>().Select(pedal => new PedalTile(pedal)).ToArray();
    private readonly Panel viewport = new() { Dock = DockStyle.Fill, Margin = new Padding(0), AutoScroll = true };
    private TableLayoutPanel page = null!;
    private TableLayoutPanel workspace = null!;
    private TableLayoutPanel editor = null!;
    private TableLayoutPanel inspector = null!;
    private TableLayoutPanel header = null!;
    private FlowLayoutPanel headerActions = null!;
    private FlowLayoutPanel controller = null!;
    private bool reflowing;
    private bool? compactLayout;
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
    private bool showSaved;
    private bool updating;
    private bool manualUpdateRequested;
    private bool updateAvailable;
    private bool startOutputWhenReady;
    private bool wasConnected;
    private long nextDeviceDiscovery;
    private Bilingual? discoveryError;
    private readonly CancellationTokenSource updateLifetime = new();

    public MainForm(bool previewOnly = false)
    {
        SuspendLayout();
        this.previewOnly = previewOnly;
        Text = "PedalShaper";
        if (Environment.ProcessPath is { } executable)
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(executable);
        Font = Ui.Body();
        ForeColor = Ui.Text;
        BackColor = Ui.Background;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(620, 395);
        ClientSize = new Size(1110, 731);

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
        foreach (var coordinate in new[] { pointInput, pointOutput })
        {
            coordinate.DecimalPlaces = 1;
            coordinate.Increment = .1m;
            coordinate.Width = 68;
        }
        Controls.Add(BuildLayout());
        BindEvents();
        RefreshLanguage();
        ResumeLayout(true);
        viewport.ClientSizeChanged += (_, _) => ReflowLayout();
        DpiChanged += (_, _) => BeginInvoke(ReflowLayout);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var workArea = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
        ReflowLayout();
        if (previewOnly) return;
        try { WindowsStartup.SetEnabled(preferences.StartWithWindows); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            saveStatus.Text = Language.Text("无法应用开机自启动设置", "Could not apply Windows startup settings");
            saveStatus.ForeColor = Ui.Amber;
        }
        engine = new InputEngine(Handle);
        DiscoverDevices();
        refreshTimer.Start();
        _ = CheckForUpdate(manual: false);
    }

    private TableLayoutPanel BuildLayout()
    {
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 83));
        page = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Padding = new Padding(18, 18, 18, 8), ColumnCount = 1, RowCount = 4,
            Margin = new Padding(0), Height = 675
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 410));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var brand = Ui.Label("PedalShaper", size: 27, bold: true);
        brand.Font = new Font("Segoe UI", 27, FontStyle.Bold);
        brand.ForeColor = Ui.Accent;
        header.Controls.Add(brand, 0, 0);
        headerActions = Ui.Flow();
        headerActions.Padding = new Padding(0, 5, 0, 0);
        headerActions.FlowDirection = FlowDirection.RightToLeft;
        headerActions.Controls.AddRange([about, settingsButton, support, update]);
        update.TabIndex = 0;
        support.TabIndex = 1;
        settingsButton.TabIndex = 2;
        about.TabIndex = 3;
        header.Controls.Add(headerActions, 1, 0);
        page.Controls.Add(header, 0, 0);

        controller = Ui.Flow();
        controller.WrapContents = true;
        controller.BackColor = Ui.Panel;
        controller.Padding = new Padding(13, 7, 8, 0);
        controller.Margin = new Padding(0, 0, 0, 12);
        Ui.AddCaption(controller, "踏板设备", "Controller");
        var refresh = Ui.Button("刷新", 72).Caption("刷新", "Refresh");
        refresh.Click += (_, _) => DiscoverDevices();
        controller.Controls.AddRange([devices, refresh, calibrate]);
        deviceStatus.Margin = new Padding(5, 9, 0, 0);
        controller.Controls.Add(deviceStatus);
        page.Controls.Add(controller, 0, 1);

        var pedals = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
        for (int i = 0; i < tiles.Length; i++)
        {
            pedals.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / tiles.Length));
            tiles[i].Margin = new Padding(0, 0, i == tiles.Length - 1 ? 0 : 10, 10);
            pedals.Controls.Add(tiles[i], i, 0);
        }
        page.Controls.Add(pedals, 0, 2);

        workspace = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 264));

        editor = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Ui.Panel, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(13, 10, 13, 8), Margin = new Padding(0, 0, 10, 0)
        };
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        editor.Controls.Add(curveTitle, 0, 0);
        var presets = Ui.Flow();
        foreach (var (chinese, english, preset) in new[]
        {
            ("线性", "Linear", CurvePreset.Linear), ("前段柔和", "Soft start", CurvePreset.Soft),
            ("前段灵敏", "Fast start", CurvePreset.Fast)
        })
        {
            var button = Ui.Button(chinese, 88).Caption(chinese, english);
            button.Click += (_, _) => UpdateCurve(CurrentCurve.WithPreset(preset));
            presets.Controls.Add(button);
        }
        axisStatus.Margin = new Padding(5, 8, 0, 0);
        presets.Controls.Add(axisStatus);
        editor.Controls.Add(presets, 0, 1);
        editor.Controls.Add(chart, 0, 2);
        readings.Margin = new Padding(4, 4, 0, 0);
        editor.Controls.Add(readings, 0, 3);
        workspace.Controls.Add(editor, 0, 0);

        inspector = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Ui.Panel, ColumnCount = 1, RowCount = 8,
            Padding = new Padding(14, 12, 12, 0), Margin = new Padding(0)
        };
        foreach (int height in new[] { 31, 29, 44, 44, 55, 32, 42, 42 })
            inspector.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        inspector.Controls.Add(Ui.Label("", size: 13, bold: true).Caption("控制点", "Control points"), 0, 0);
        inspector.Controls.Add(pointCount, 0, 1);
        var coordinates = Ui.Flow();
        Ui.AddCaption(coordinates, "入 %", "In %");
        coordinates.Controls.Add(pointInput);
        Ui.AddCaption(coordinates, "出 %", "Out %");
        coordinates.Controls.Add(pointOutput);
        inspector.Controls.Add(coordinates, 0, 2);
        var edit = Ui.Flow();
        edit.Controls.AddRange([addPoint, removePoint]);
        inspector.Controls.Add(edit, 0, 3);
        var chartHint = Ui.Label("", Ui.Muted, 8.5f).Caption(
            "双击曲线区添加，拖动调整。\n右键点位或按 Delete 删除。",
            "Double-click to add. Drag to move.\nRight-click or press Delete.");
        chartHint.MaximumSize = new Size(235, 0);
        inspector.Controls.Add(chartHint, 0, 4);
        inspector.Controls.Add(Ui.Label("", size: 13, bold: true).Caption("死区", "Deadzones"), 0, 5);
        var startDeadzone = Ui.Flow();
        Ui.AddCaption(startDeadzone, "起始（%）", "Start (%)");
        startDeadzone.Controls.Add(lower);
        inspector.Controls.Add(startDeadzone, 0, 6);
        var endDeadzone = Ui.Flow();
        Ui.AddCaption(endDeadzone, "末端（%）", "End (%)");
        endDeadzone.Controls.Add(upper);
        inspector.Controls.Add(endDeadzone, 0, 7);
        workspace.Controls.Add(inspector, 1, 0);
        page.Controls.Add(workspace, 0, 3);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0), Padding = new Padding(18, 8, 18, 4) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 272));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var footerActions = Ui.Flow();
        footerActions.FlowDirection = FlowDirection.RightToLeft;
        footerActions.Controls.AddRange([arm, save]);
        save.TabIndex = 0;
        arm.TabIndex = 1;
        footer.Controls.Add(footerActions, 1, 0);
        outputStatus.AutoSize = saveStatus.AutoSize = false;
        outputStatus.Dock = saveStatus.Dock = DockStyle.Fill;
        saveStatus.TextAlign = ContentAlignment.MiddleRight;
        saveStatus.Margin = new Padding(0, 0, 8, 0);
        footer.Controls.Add(outputStatus, 0, 0);
        footer.SetRowSpan(outputStatus, 2);
        footer.Controls.Add(saveStatus, 1, 1);
        viewport.Controls.Add(page);
        shell.Controls.Add(viewport, 0, 0);
        shell.Controls.Add(footer, 0, 1);
        return shell;
    }

    private void ReflowLayout()
    {
        if (!IsHandleCreated || reflowing) return;
        reflowing = true;
        try
        {
            bool compact = ClientSize.Width < Ui.Pixels(this, 820);
            page.RowStyles[0].Height = Ui.Pixels(this, compact ? 99 : 62);
            page.RowStyles[1].Height = Ui.Pixels(this, compact ? 88 : 63);
            header.ColumnStyles[1].Width = Ui.Pixels(this, compact ? 0 : 410);
            devices.Width = Ui.Pixels(this, compact ? 190 : 265);
            controller.SetFlowBreak(calibrate, compact);
            if (compactLayout != compact)
            {
                header.SuspendLayout();
                header.SetColumnSpan(headerActions, 1);
                header.SetCellPosition(headerActions, new TableLayoutPanelCellPosition(compact ? 0 : 1, compact ? 1 : 0));
                header.SetColumnSpan(headerActions, compact ? 2 : 1);
                header.ResumeLayout(true);
                workspace.SuspendLayout();
                workspace.Controls.Clear();
                workspace.ColumnStyles.Clear();
                workspace.RowStyles.Clear();
                workspace.ColumnCount = compact ? 1 : 2;
                workspace.RowCount = compact ? 2 : 1;
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                editor.Margin = compact ? new Padding(0, 0, 0, Ui.Pixels(this, 10)) :
                    new Padding(0, 0, Ui.Pixels(this, 10), 0);
                if (compact)
                    workspace.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.Pixels(this, 330)));
                else
                    workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.Pixels(this, 264)));
                workspace.Controls.Add(editor, 0, 0);
                workspace.Controls.Add(inspector, compact ? 0 : 1, compact ? 1 : 0);
                workspace.ResumeLayout(true);
                compactLayout = compact;
            }
            if (compact) workspace.RowStyles[1].Height = Ui.Pixels(this, 330);
            else workspace.ColumnStyles[1].Width = Ui.Pixels(this, 264);
            page.Height = Math.Max(viewport.ClientSize.Height, Ui.Pixels(this, compact ? 880 : 650));
        }
        finally
        {
            reflowing = false;
        }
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
        chart.SelectionChanged += RefreshPointControls;
        addPoint.Click += (_, _) => chart.AddPoint();
        removePoint.Click += (_, _) => chart.RemovePoint();
        pointInput.ValueChanged += (_, _) =>
        {
            if (!configuring) chart.SetPoint(chart.SelectedPoint with { X = CurrentCurve.MapInput((double)pointInput.Value / 100) });
        };
        pointOutput.ValueChanged += (_, _) =>
        {
            if (!configuring) chart.SetPoint(chart.SelectedPoint with { Y = (double)pointOutput.Value / 100 });
        };
        arm.Click += (_, _) => ToggleOutput();
        calibrate.Click += (_, _) => Calibrate();
        update.Click += async (_, _) => await CheckForUpdate(manual: true);
        support.Click += (_, _) => ShowSponsor();
        about.Click += (_, _) => ShowAbout();
        settingsButton.Click += (_, _) => ShowSettings();
        save.Enabled = !previewOnly;
        save.Click += (_, _) =>
        {
            showSaved = FlushPreferences(force: true);
            RefreshSaveStatus();
        };
        refreshTimer.Tick += (_, _) =>
        {
            if (selectedDevice == Guid.Empty && Environment.TickCount64 >= nextDeviceDiscovery)
                DiscoverDevices();
            else
                RefreshReadings();
        };
        saveTimer.Tick += (_, _) => FlushPreferences();
    }

    private void RefreshLanguage()
    {
        Language.RefreshTree(this);
        Text = Language.Text("PedalShaper 踏板调校台", "PedalShaper");
        devices.AccessibleName = Language.Text("输入设备", "Input device");
        lower.AccessibleName = Language.Text("起始死区百分比", "Start deadzone percent");
        upper.AccessibleName = Language.Text("末端死区百分比", "End deadzone percent");
        pointInput.AccessibleName = Language.Text("控制点输入百分比", "Control point input percent");
        pointOutput.AccessibleName = Language.Text("控制点输出百分比", "Control point output percent");
        calibrate.Text = Language.Text("校准踏板", "Calibrate");
        if (!updating) RefreshUpdateButton();
        RefreshSaveStatus();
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
        RefreshPointControls();
        RefreshReadings();
    }

    private void UpdateCurve(PedalCurve curve)
    {
        settings = settings.Replace(selectedPedal, settings.Get(selectedPedal) with { Curve = curve });
        chart.RefreshCurve(curve);
        RefreshPointControls();
        PublishSettings();
        MarkDirty();
        RefreshReadings();
    }

    private void RefreshPointControls()
    {
        configuring = true;
        var point = chart.SelectedPoint;
        pointInput.Value = Math.Clamp((decimal)(chart.SelectedInput * 100), 0, 100);
        pointOutput.Value = Math.Clamp((decimal)(point.Y * 100), 0, 100);
        pointInput.Enabled = removePoint.Enabled = chart.CanEditInput;
        pointOutput.Enabled = chart.CanEditOutput;
        addPoint.Enabled = chart.Count < PedalCurve.MaxPoints;
        pointCount.Text = Language.Text($"已使用 {chart.Count} / {PedalCurve.MaxPoints} 个点",
            $"{chart.Count} / {PedalCurve.MaxPoints} points");
        configuring = false;
    }

    private void DiscoverDevices()
    {
        if (previewOnly) return;
        nextDeviceDiscovery = Environment.TickCount64 + 2000;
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
            ?? found.FirstOrDefault(device => device.Name.Contains("Heusinkveld", StringComparison.OrdinalIgnoreCase) ||
                device.Name.Contains("HE SIM PEDALS", StringComparison.OrdinalIgnoreCase))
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
        wasConnected = false;
        selectedDevice = id;
        settings = preferences.Devices.GetValueOrDefault(id)
            ?? preferences.Devices.GetValueOrDefault(Guid.Empty) ?? DeviceSettings.Default;
        startOutputWhenReady = settings.Ready;
        PublishSettings();
        MarkDirty();
        SelectPedal(selectedPedal);
    }

    private EngineSample CurrentSample => engine?.Sample ?? EngineSample.Empty;

    private void RefreshReadings()
    {
        var sample = CurrentSample;
        bool connected = sample.Connected && selectedDevice != Guid.Empty && sample.Device == selectedDevice;
        if (wasConnected && !connected && armToken != 0 && settings.Ready)
            startOutputWhenReady = true;
        wasConnected = connected;
        if (startOutputWhenReady && connected && settings.Ready)
        {
            startOutputWhenReady = false;
            armToken = ++nextToken;
            PublishSettings();
        }
        var map = settings.Get(selectedPedal).Map;
        var measured = map is not null && connected;
        var reading = measured ? sample.Get(selectedPedal) : (PedalReading?)null;
        for (var i = 0; i < tiles.Length; i++)
        {
            var pedal = (Pedal)i;
            var pedalMap = settings.Get(pedal).Map;
            tiles[i].ShowReading(pedal == selectedPedal,
                pedalMap is not null ? Language.Text($"{AxisValues.Name(pedalMap.Axis)} 轴已校准",
                    $"{AxisValues.Name(pedalMap.Axis)} calibrated") : Language.Text("待校准", "Needs calibration"),
                connected && pedalMap is not null, sample.Get(pedal));
        }
        axisStatus.Text = map is not null ? Language.Text($"输入 {AxisValues.Name(map.Axis)} 轴 → 游戏 {Ui.Axis(selectedPedal)} 轴",
            $"{AxisValues.Name(map.Axis)} → game {Ui.Axis(selectedPedal)}") :
            Language.Text($"游戏输出 {Ui.Axis(selectedPedal)} 轴", $"Game output {Ui.Axis(selectedPedal)}");
        readings.Text = reading is { } live
            ? Language.Text($"实时踩踏 {live.Input:P0}   |   输出 {live.Output:P0}", $"Live input {live.Input:P0}   |   Output {live.Output:P0}")
            : "";
        chart.ShowReading(reading);
        calibrate.Enabled = connected;
        if (connected && sample.OutputDevice != 0 && preferences.OutputId != sample.OutputDevice)
        {
            preferences = preferences with { OutputId = sample.OutputDevice };
            MarkDirty();
        }
        arm.Enabled = (connected && settings.Ready) || sample.OutputActive;
        var outputFailed = sample.Device == selectedDevice && sample.OutputError is not null;
        arm.Text = armToken != 0 && !outputFailed ? Language.Text("停止游戏输出", "Stop game output") :
            Language.Text("启动游戏输出", "Start game output");
        outputStatus.Text = sample.OutputError?.Text ?? (sample.OutputActive
            ? Language.Text("HE 输入已隔离。启动游戏并绑定 vJoy Device。",
                "HE input isolated. Open the game and bind vJoy Device.")
            : Language.Text("游戏输出已停止", "Game output stopped"));
        outputStatus.ForeColor = sample.OutputActive ? Ui.Accent : outputFailed ? Ui.Amber : Ui.Muted;
        deviceStatus.Text = discoveryError?.Text ?? (connected ? Language.Text("输入设备已连接", "Input device connected") : selectedDevice != Guid.Empty ?
            sample.InputError?.Text ?? Language.Text("正在读取踏板…", "Connecting to pedals…") :
            Language.Text("等待踏板连接", "Waiting for pedals"));
        deviceStatus.ForeColor = connected ? Ui.Accent : Ui.Muted;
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
            startOutputWhenReady = false;
            armToken = ++nextToken;
            PublishSettings();
        }
        RefreshReadings();
    }

    private void StopOutput()
    {
        startOutputWhenReady = false;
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
        startOutputWhenReady = settings.Ready;
        PublishSettings();
        MarkDirty();
        RefreshReadings();
    }

    private void RefreshUpdateButton()
    {
        update.Text = updateAvailable
            ? Language.Text("有新版本", "Update available")
            : Language.Text("检查更新", "Check updates");
    }

    private async Task CheckForUpdate(bool manual)
    {
        if (manual)
        {
            manualUpdateRequested = true;
            update.Enabled = false;
        }
        if (updating) return;
        updating = true;
        update.Text = Language.Text("正在检查…", "Checking…");
        var token = updateLifetime.Token;
        try
        {
            var service = new UpdateService();
            var release = await service.CheckAsync(token);
            if (IsDisposed || token.IsCancellationRequested) return;
            updateAvailable = release is not null;
            if (!manualUpdateRequested) return;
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
            var launch = new ProcessStartInfo(installer)
            {
                UseShellExecute = true, Arguments = Language.Chinese ? "/LANG=zhcn" : "/LANG=en"
            };
            using var process = Process.Start(launch) ?? throw new InvalidOperationException("Installer did not start.");
            Close();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or CryptographicException
            or FormatException or InvalidOperationException or KeyNotFoundException or Win32Exception
            or UnauthorizedAccessException or OperationCanceledException)
        {
            if (token.IsCancellationRequested || IsDisposed || !manualUpdateRequested) return;
            var message = ex is CryptographicException or InvalidDataException or FormatException
                ? Language.Text("更新包未通过校验。请稍后重试。", "The update could not be verified. Try again later.")
                : Language.Text("更新未完成。请检查网络或稍后再试。", "Update failed. Check your connection or try again later.");
            MessageBox.Show(this, message, Language.Text("更新未完成", "Update failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            updating = false;
            manualUpdateRequested = false;
            if (!IsDisposed)
            {
                update.Enabled = true;
                RefreshUpdateButton();
            }
        }
    }

    private void ShowSettings()
    {
        using var dialog = CreateInfoDialog(Language.Text("设置", "Settings"), 3, out var content);
        var names = new[]
        {
            Language.Text("跟随系统", "System default"), "简体中文", "English"
        };
        var language = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 190,
            AccessibleName = Language.Text("界面语言", "Interface language")
        };
        language.Items.AddRange(names);
        language.SelectedIndex = (int)Language.Selection;
        var languageTitle = Ui.Label(Language.Text("界面语言", "Interface language"));
        languageTitle.Margin = new Padding(0, 7, 12, 0);
        content.Controls.Add(InfoRow(languageTitle, language), 0, 0);

        var startup = new CheckBox
        {
            AutoSize = true, Checked = preferences.StartWithWindows,
            Text = Language.Text("登录 Windows 时启动 PedalShaper", "Start PedalShaper when I sign in to Windows"),
            Margin = new Padding(0, 12, 0, 17)
        };
        content.Controls.Add(startup, 0, 1);
        var apply = InfoButton(Language.Text("保存", "Save"), 85);
        var cancel = InfoButton(Language.Text("取消", "Cancel"), 85);
        apply.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        content.Controls.Add(InfoRow(apply, cancel), 0, 2);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        dialog.ResumeLayout(true);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (!previewOnly)
        {
            try { WindowsStartup.SetEnabled(startup.Checked); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                MessageBox.Show(this, Language.Text("无法写入 Windows 自启动设置。", "Could not change Windows startup settings."),
                    dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        preferences = preferences with { StartWithWindows = startup.Checked };
        Language.Selection = (AppLanguage)language.SelectedIndex;
        RefreshLanguage();
        MarkDirty();
        FlushPreferences();
    }

    private void ShowAbout()
    {
        const string developer = "BBin17";
        const string qqGroup = "1128386065";
        using var dialog = CreateInfoDialog(Language.Text("关于 PedalShaper", "About PedalShaper"), 5, out var content);
        var title = Ui.Label("PedalShaper", Ui.Accent, 20, true);
        title.Margin = new Padding(0, 0, 0, 4);
        var version = Ui.Label(Language.Text($"版本 {UpdateService.CurrentVersion} · Windows x64",
            $"Version {UpdateService.CurrentVersion} · Windows x64"), Ui.Muted);
        version.Margin = new Padding(0, 0, 0, 4);
        var author = Ui.Label(Language.Text($"开发者 {developer}", $"Developer {developer}"), Ui.Muted);
        author.Margin = new Padding(0, 0, 0, 8);
        content.Controls.Add(title, 0, 0);
        content.Controls.Add(version, 0, 1);
        content.Controls.Add(author, 0, 2);
        var group = Ui.Label(Language.Text($"QQ 交流群  {qqGroup}", $"QQ group  {qqGroup}"));
        group.Margin = new Padding(0, 8, 10, 0);
        var copy = InfoButton(Language.Text("复制群号", "Copy group ID"), 112);
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(qqGroup);
                copy.Text = Language.Text("已复制", "Copied");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                copy.Text = Language.Text("复制失败", "Copy failed");
            }
        };
        var contact = InfoRow(group, copy);
        contact.Margin = new Padding(0, 0, 0, 14);
        content.Controls.Add(contact, 0, 3);

        var github = InfoButton(Language.Text("GitHub 下载", "GitHub releases"), 122);
        var license = InfoButton(Language.Text("使用许可", "License"), 112);
        var close = InfoButton(Language.Text("关闭", "Close"), 85);
        github.Click += (_, _) => OpenWebPage(dialog, UpdateService.ReleasesUrl, github.Text);
        license.Click += (_, _) => OpenWebPage(dialog, UpdateService.LicenseUrl, license.Text);
        content.Controls.Add(InfoRow(github, license, close), 0, 4);
        ShowInfoDialog(dialog, close);
    }

    private void ShowSponsor()
    {
        using var wechat = LoadSponsorCard("wechat-card.png");
        using var alipay = LoadSponsorCard("alipay-card.png");
        using var dialog = CreateInfoDialog(Language.Text("赞助", "Sponsor"), 3, out var content);
        var invitation = Ui.Label(Language.Text("如果 PedalShaper 对你有帮助，欢迎自愿赞助后续开发。",
            "If PedalShaper helps you, you can support its development."), Ui.Muted);
        invitation.Margin = new Padding(0, 0, 0, 12);
        content.Controls.Add(invitation, 0, 0);

        var workingArea = Screen.FromControl(this).WorkingArea;
        var scale = DeviceDpi / 96d;
        var width = Math.Min(250, (int)((workingArea.Width / scale - 64) / 2));
        var height = Math.Min(300, (int)(workingArea.Height / scale) - 150);
        width = Math.Max(80, Math.Min(width, height * wechat.Width / wechat.Height));
        var cardSize = new Size(width, width * wechat.Height / wechat.Width);
        var cards = InfoRow(
            new PictureBox { Image = wechat, Size = cardSize, SizeMode = PictureBoxSizeMode.Zoom,
                AccessibleName = Language.Text("微信支付赞助码", "WeChat Pay sponsorship QR code"), Margin = new Padding(0, 0, 10, 0) },
            new PictureBox { Image = alipay, Size = cardSize, SizeMode = PictureBoxSizeMode.Zoom,
                AccessibleName = Language.Text("支付宝赞助码", "Alipay sponsorship QR code"), Margin = new Padding(0) });
        cards.Margin = new Padding(0, 0, 0, 12);
        content.Controls.Add(cards, 0, 1);
        var close = InfoButton(Language.Text("关闭", "Close"), 85);
        content.Controls.Add(InfoRow(close), 0, 2);
        ShowInfoDialog(dialog, close);
    }

    private static Image LoadSponsorCard(string fileName)
    {
        using var resource = typeof(MainForm).Assembly.GetManifestResourceStream($"HePedalCurves.Donate.{fileName}")
            ?? throw new InvalidOperationException("Sponsor card resource missing.");
        using var source = Image.FromStream(resource);
        return new Bitmap(source);
    }

    private static Form CreateInfoDialog(string title, int rows, out TableLayoutPanel content)
    {
        var dialog = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, BackColor = Ui.Background, ForeColor = Ui.Text, Font = Ui.Body()
        };
        dialog.SuspendLayout();
        dialog.AutoScaleDimensions = new SizeF(96, 96);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        dialog.AutoSize = true;
        dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        content = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            Padding = new Padding(20), ColumnCount = 1, RowCount = rows, Margin = new Padding(0)
        };
        dialog.Controls.Add(content);
        return dialog;
    }

    private static FlowLayoutPanel InfoRow(params Control[] controls)
    {
        var row = Ui.Flow();
        row.AutoSize = true;
        row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        row.Controls.AddRange(controls);
        return row;
    }

    private static Button InfoButton(string text, int width)
    {
        var button = Ui.Button(text, width);
        button.MinimumSize = button.Size;
        button.Padding = new Padding(8, 3, 8, 3);
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.AutoSize = true;
        return button;
    }

    private void ShowInfoDialog(Form dialog, Button close)
    {
        close.DialogResult = DialogResult.OK;
        dialog.AcceptButton = dialog.CancelButton = close;
        dialog.ActiveControl = close;
        dialog.ResumeLayout(true);
        dialog.ShowDialog(this);
    }

    private static void OpenWebPage(Form owner, string url, string title)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            MessageBox.Show(owner, url, title);
        }
    }

    private void PublishSettings() =>
        engine?.Apply(new(selectedDevice, settings, preferences.OutputId, armToken));

    private void MarkDirty()
    {
        if (previewOnly) return;
        dirty = true;
        if (showSaved)
        {
            showSaved = false;
            RefreshSaveStatus();
        }
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void RefreshSaveStatus()
    {
        saveStatus.Text = savingError
            ? Language.Text("读取或保存设置失败", "Could not read or save settings")
            : showSaved ? Language.Text("设置已保存", "Settings saved") : "";
        saveStatus.ForeColor = savingError ? Ui.Amber : Ui.Accent;
    }

    private bool FlushPreferences(bool force = false)
    {
        saveTimer.Stop();
        if (!dirty && !force) return !savingError;
        preferences.Devices[selectedDevice] = settings;
        preferences = preferences with
        {
            SelectedDevice = selectedDevice == Guid.Empty ? preferences.SelectedDevice : selectedDevice,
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
        RefreshSaveStatus();
        return !savingError;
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
