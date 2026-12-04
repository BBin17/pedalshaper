# PedalShaper · 踏板调校台

给老款 Heusinkveld Pro 和使用原装控制盒的 Ultimate 用的 Windows 踏板曲线工具。油门、刹车、离合各有独立的实时读数、平滑曲线、预设和死区。每块踏板支持 6 个节点，包含 0% 起点、4 个中间点和可调输出上限的终点。中英文界面可即时切换。

Windows x64 安装包 · [GitHub](https://github.com/BBin17/pedalshaper/releases/latest) · [English](#english) · [赞助](#sponsor)

## 使用

1. 打开 PedalShaper，在下拉框选控制盒。点「校准踏板」，按提示为每块踏板踩放两次，再根据实时读数确认松开为 0%、踩到目标力度或行程时为 100%。两踏板套装可以跳过离合。
2. 选择踏板并拖动控制点。双击曲线区添加点位，右键点位或按 Delete 删除。在右侧可输入精确的输入和输出百分比。校准后，曲线右侧的预览条会实时显示当前踏板的曲线输出。配置按设备自动保存，也可点「保存设置」立即写入。
3. 安装时勾选「准备游戏输出」。安装程序会准备虚拟踏板的轴，并按需安装签名版 vJoy 和 HidHide。首次安装驱动时，按 Windows 提示授权并重启。只做校准、预览和保存时可以跳过这一步。
4. 校准完成，或再次打开软件并连接已校准的踏板时，PedalShaper 会自动启动游戏输出。底部显示「HE 输入已隔离」后，再打开游戏，首次将油门、刹车和离合绑定到 vJoy Device。已在运行的游戏请先退出再打开。游戏内踏板曲线设为线性。

运行游戏输出时，PedalShaper 继续读取原装踏板，对通过 DirectInput 新打开设备的游戏隐藏这一路输入。停止输出或退出软件时恢复原装踏板。使用 Windows Raw Input 的游戏可能仍能读到原装踏板。

右上角「设置」可切换界面语言，也可关闭 Windows 登录时自动启动 PedalShaper。自启动默认开启。

驾驶时保持程序运行。原控制盒照常连接，踏板力量与行程由硬件决定。软件启动后会自动检查更新，也可点「检查更新」。确认更新后，程序会下载并验证安装包。「关于」显示当前版本、开发者信息和 GitHub 下载入口。

当前版本的 Windows 界面可脱离硬件体验。HE 实物与 vJoy 联动依赖各自的 Windows 驱动，参见 Release 的验收说明。

## English

An independent Windows x64 tool for Heusinkveld Pro and classic Ultimate pedals with their original controller. Set a separate response curve and end deadzones for each pedal, and save settings per controller. Open Settings to change languages or turn off Windows startup. Startup is enabled by default.

Select the pedal controller and open Calibrate. Press and release each pedal twice, then use the live reading to confirm 0% at rest and 100% at your target force or travel. You can skip the clutch on a two-pedal set. Drag the curve points or pick a preset. Double-click the plot to add a point, right-click a point to delete it, and edit exact coordinates on the right. Each pedal supports up to six nodes, including four intermediate points and an adjustable full-input output ceiling.

Select Prepare game output during setup. Setup prepares the virtual pedal axes and installs signed vJoy and HidHide drivers as needed. Follow any Windows elevation and restart prompts. Game output starts automatically after calibration or when opening the app with calibrated pedals connected. Once the app shows that HE input is isolated, open or restart the game and bind the axes to vJoy Device once.

While game output is active, PedalShaper continues reading the physical pedals and hides them from DirectInput games that open the device after isolation begins. The original pedal input is restored when game output stops or PedalShaper exits. Games using Windows Raw Input may still see the original device.

Settings are saved automatically, and Save settings writes them immediately. The app checks for updates on startup and verifies the signed installer checksum before opening the installer. Open About to see the current version, developer information, and GitHub releases.

## Sponsor

如果这个工具对你有帮助，欢迎支持后续开发。软件内也可以点「赞助」查看二维码。 Sponsorship is optional.

| 微信支付 · WeChat Pay | 支付宝 · Alipay |
| --- | --- |
| <img src="https://raw.githubusercontent.com/BBin17/r3e-zh-tool/b5fea76aaab1cde6e92ce8f53f2dd9dd7e63c0c3/docs/images/donate/wechat-card.png" alt="微信支付赞助二维码" width="250"> | <img src="https://raw.githubusercontent.com/BBin17/r3e-zh-tool/b5fea76aaab1cde6e92ce8f53f2dd9dd7e63c0c3/docs/images/donate/alipay-card.png" alt="支付宝赞助二维码" width="250"> |

## Build and license

Build with .NET 10 SDK. Run `dotnet build -c Release` or `bash tools/prepare-release.sh` for a self-contained Windows x64 distribution. Compile `installer/Setup.iss` with Inno Setup 6 on Windows. See [release instructions](docs/release.md).

Source code is available under the [MIT License](LICENSE). Third-party components retain their own notices. Heusinkveld is used to describe compatible hardware. PedalShaper is a community tool.
