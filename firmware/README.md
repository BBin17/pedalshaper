# PedalShaper 板载曲线固件

PedalShaper is an MIT-licensed USB HID firmware for the EFM8UB10F16G-QFN28 on compatible, existing Heusinkveld sim-pedal controllers. This project publishes its own firmware source, not the original controller firmware or PCB design. The USB product ID identifies controllers running this firmware so Windows and the PedalShaper configuration tool can distinguish them from stock devices.

`1.20.0` 使用芯片出厂写入的 128 位 UUID 生成 USB 序列号。同一型号的控制盒共用 VID/PID，每只盒子会自动报告自己的序列号。 [EFM8UB1 芯片说明](https://www.silabs.com/documents/public/reference-manuals/efm8ub1-rm.pdf#page=47)

`1.19.0` 是为老款蓝色 HE SIM PEDALS 控制板构建的候选版，配套 PedalShaper 0.2.15。USB 产品名为 `HE SIM PEDALS`，沿用自定义固件 USB 标识 `1209:0002`。测试板照片显示 `HE SIM PEDALS`、`Rev 1.3`、`LC 1–3`、`AXES INPUTS`、`BUTTON INPUTS` 和 `FW/reset`。追加的 U4 特写清楚显示 `EFM8` 和 `UB10F16G`，封装每边七个触点，符合候选版的 `EFM8UB10F16G-QFN28` 目标。Windows 已读取到原装运行固件的 USB `10C4:8B02`、`bcdDevice=0x0100` 和 17 字节 Input、0 字节 Output、0 字节 Feature 报告，与公开记录一致。 [芯片数据手册](https://www.silabs.com/documents/public/data-sheets/efm8ub1-datasheet.pdf) · [上游硬件记录](https://github.com/IIPoliII/OpenPedalControl/blob/0ce2f77f9f19dcd45e8fe6dcfb1e55e95b045e39/firmware/HARDWARE.md)

## 功能

- 读取三路 LC 传感器，对应 ADC 多路选择通道 `14 / 13 / 12`。向 Windows 提供 X、Y、Z 三根轴，分别用于油门、刹车、离合。
- 每个轴可以单独选择 LC 插口、校准方向和端点、设置死区和曲线。新板无有效配置时三个输出均为 0，仍可读原始传感器值。只配置一个轴时，其余输出保持 0。
- 曲线在板内按保形分段三次插值（PCHIP）计算。每条曲线包含 0% 和 100% 的端点以及最多四个可移动的中间点，输入位置与输出以 1% 为步长。升级时自动读取旧格式，保留校准、死区和原来的六个点。首次保存后使用新格式。
- 1.17.0 起每 4 毫秒采样，通过内置 ADC 对八次 12 位转换取平均。游戏轴使用三点中值剔除单次尖峰，并根据变化量选择指数滤波速度。诊断和校准继续读取未经数字滤波的 ADC 均值。滤波后仍在控制盒内计算平滑曲线。 [ADC 寄存器说明](https://www.silabs.com/documents/public/reference-manuals/efm8ub1-rm.pdf#page=144)
- 候选版在 OpenPedalControl 的 HID 配置协议基础上增加可变点位，Windows Feature 报告长度为 63 字节。PedalShaper 的「保存到控制盒」会写入并读回配置。固件通过 CRC 与双槽保存配置，游戏可绑定物理控制盒。 [板载配置协议](https://github.com/IIPoliII/OpenPedalControl/blob/0ce2f77f9f19dcd45e8fe6dcfb1e55e95b045e39/firmware/README.md#using-the-profile)

当前候选版的四根外接模拟轴和 12 个按键输入尚未实现。`1209:0002` 是共用的内部测试编号，在不同项目之间可能重复。下方测试构建只用于内部台架，客户版使用分配给 PedalShaper 的专用 USB 编号。 [pid.codes 测试编号](https://pid.codes/1209/0002/)

## 多盒盘点

在 Windows 本机登录桌面运行 `Inventory-HE.cmd`。给盒子贴编号，逐个接入测试机，按回车扫描并记录编号。透过透明外壳能看见板号时，附记 `Rev 1.3` 等丝印。结果追加到「文档」里的 `HE-controller-inventory.csv`，可以按 `GroupKey` 分组。工具只读取设备标识和 HID 报告布局。USB 没提供可靠序列号时，序列号留空，用实物标签对应记录。

`Matches Rev 1.3 sample USB profile` 表示 USB 名称、VID/PID、设备版本及游戏控制器报告与已核对的 Rev 1.3 样机一致。丝印和实际芯片需要依靠可见标记或批次抽查确认。用于刷写前的单机核验还需要核对芯片、引导程序和可用的恢复备份。

## 本地构建与核验

在仓库根目录执行。候选包使用 SDCC 4.6.0 构建。

```sh
python3 firmware/test_profile.py -v
python3 -B firmware/efm8/build.py --vid 0x1209 --pid 0x0002 --out artifacts/firmware/build
python3 -B firmware/efm8/image_check.py artifacts/firmware/build/pedals.ihx
```

主机测试执行固件的实际 C 代码，覆盖无配置输出、三个踏板角色与三个插口任意组合、正反向、死区、输出上限和无效配置拒绝。等距与不等距曲线逐一核对 4096 个 ADC 读数，检查控制点、单调性和与桌面算法的输出差。镜像检查验证 Intel HEX 校验和、复位向量和程序地址范围。

## 实机验证

U4 型号已核对。USB 首次刷入会覆盖原厂应用，且向导无法恢复原厂程序。公开源码和安装包不包含原厂程序或设备备份。

2026-12-07，已对首台 Rev 1.3 样机执行 1.14.0 应用区更新。USB 引导程序确认了芯片型号，写入范围为 `0x0000–0x21FF`，17 页和整段应用 CRC 均通过。重启后 Windows 识别为 `OpenPedalControl Pedals`（`1209:0002`，`bcdDevice=0x0114`），HID 配置可读，三轴初始均未启用。日志位于 `artifacts/firmware/rev1.3-first-unit/`。

同日升级到 1.15.0。引导程序核对了此前的 1.14.0 应用区 CRC，再写入 `0x0000–0x2BFF`。22 页和整段应用 CRC 均通过。重启后识别为 `bcdDevice=0x0115`，升级前后的 45 字节配置完全一致。使用临时校准范围测试已连接的 LC1，16 份 Windows USB 游戏轴报告均显示 X 轴有输出，Y 与 Z 为 0。同步读取的板载输出与 PCHIP 参考值相差不到 1 个 12 位计数，测试后原配置完整恢复。日志位于 `artifacts/firmware/rev1.3-first-unit/1.15.0/`。

同日刷入 1.17.0 后，实物踏板在松开时连续采样 973 次，板载油门输出均为 0。随后以相同的 399 个 ADC 计数校准跨度临时测试约 25% 固定输入，429 份 Windows USB 游戏报告的中间 90% 输出宽度为 0.147 个百分点。测试结束后读回原配置，逐字节核对一致。日志位于 `artifacts/firmware/rev1.3-first-unit/1.17.0/`。

同日升级到 1.19.0。样机的旧校准和六个曲线点均迁移成功。用 PedalShaper 0.2.15 新增、横移和删除中间点后，保存的 37% 输入点在 USB 软重启后仍可读回。关闭软件后读取 20 份游戏轴报告，X 轴输出与板载平滑曲线快照一致。测试后已写回原配置。日志位于 `artifacts/firmware/rev1.3-first-unit/1.19.0/`。

全行程踩踏、实际游戏和物理断电重插仍需实测。该样机的原厂恢复路径尚未验证。

固件基于 MIT 授权的 [OpenPedalControl 0ce2f77](https://github.com/IIPoliII/OpenPedalControl/tree/0ce2f77f9f19dcd45e8fe6dcfb1e55e95b045e39/firmware)，许可证见 `LICENSE-OpenPedalControl`。
