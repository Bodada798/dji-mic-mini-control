# DJI Mic Mini Control · Windows

一个非官方的 Windows 桌面控制面板。通过 USB 连接 DJI Mic Mini 标准接收器，直接调整 Mic Mini 2 发射器的音色、降噪与声道设置。中文界面，无需手机、账号或后台服务。

**Unofficial Windows x64 controller for the DJI Mic Mini receiver and Mic Mini 2 transmitters.** Built with C# and WPF. Run `build.cmd` on Windows to create the standalone app. UI language: Simplified Chinese.

**[下载 Windows x64 单文件版](https://github.com/Bodada798/dji-mic-mini-control/releases/latest/download/MicMini.exe)** · [正式版 ZIP 与 SHA-256 校验值](https://github.com/Bodada798/dji-mic-mini-control/releases/latest)

下载后运行 `MicMini.exe` 即可，无需安装。程序未做代码签名。请从本仓库的 Releases 下载，使用 PowerShell `Get-FileHash .\MicMini.exe -Algorithm SHA256` 与同一版本的 `SHA256SUMS.txt` 核对后运行。

![控制面板预览：使用模拟数据，非真实设备信息](docs/preview.png)

## 支持范围

- **系统**：Windows 11 x64，使用系统自带的 .NET Framework 4.x、WPF 和 WinUSB。
- **硬件**：一台 DJI Mic Mini 标准接收器，USB ID `2CA3:4011`，社区称 v2 协议。暂不适配手机版接收器、旧协议及其他 USB ID。
- **验证情况**：在 RX 和单支 TX1 固件均为 `02.03.17.00` 的组合上验证过 13 项硬件参数读写。双发状态解析使用样例报文验证；第二支实物、相机联动、手机外放、充电联动和 15 分钟定时关机未做完整场景验证。

## 构建与运行

下载并解压源码，进入项目根目录，在 PowerShell 中运行：

```powershell
.\build.cmd
.\MicMini.exe
```

也可以双击 `build.cmd` 后运行生成的 `MicMini.exe`。程序内嵌所需资源，无需安装 NuGet 包、Python 或 Visual Studio。运行程序本身不需要管理员权限。若找不到编译器，请检查系统是否包含 `%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。

## 首次连接

使用 USB 数据线连接接收器，开启并配对发射器。**录音和硬件调参是两条独立通路**：上半区通过 Windows 音频端点 `Wireless Mic Rx` 工作；下半区需要 WinUSB。看到“硬件已连接”就可以调参，不需要重装驱动。

| 接口 | 用途 | 操作 |
| --- | --- | --- |
| MI_00 | HID 按键 | 保留系统驱动 |
| MI_01 | USB 音频 | 保留系统驱动 |
| MI_06 | 厂商控制接口 | 仅缺驱动（代码 28）时考虑安装 WinUSB |

如果只需要收音，无需安装控制驱动。若需要调参且 MI_06 报代码 28：

1. 关闭录音和会议程序，只连接一台接收器。可从 [Zadig 官网](https://zadig.akeo.ie/) 获取工具。安装驱动需要管理员权限。
2. 在 **Options → List All Devices** 中只选 **Wireless Mic Rx (Interface 6)**，核对设备管理器硬件 ID 为 `USB\VID_2CA3&PID_4011&MI_06`。
3. 仅在接口精确匹配且原来没有驱动时，选择 **WinUSB → Install Driver**。若编号不一致、已有其他驱动或无法辨认，请停止操作。**不要替换 USB 复合设备、MI_00 或 MI_01**，误选可能导致按键或收音失效。
4. 重新插拔接收器。若需要撤销，在设备管理器确认硬件 ID 后只卸载该设备实例，再重新插拔；不要删除 Windows 自带的 WinUSB 驱动包。

## 使用说明

- **RX**：单声道、立体声、安全音轨、接收器超时关机、跟随相机开关机、免插拔外放。安全音轨仅限单声道；修改外放可能重启接收器并中断录音。重连后请再次核实状态。
- **TX**：选择 TX1 或 TX2，切换降噪、弱/强降噪及常规/饱满/明亮音色。音色需识别到 Mic Mini 2。低切、按键降噪、指示灯和 TX 超时关机为广播设置；自动防爆音属于接收器全局设置。增益旋钮仅显示读数。
- **电平表**：绿条为设备上报值，竖线为峰值保持（0.9 秒），不是降噪阈值。TX 电平不是校准后的 dBFS。电量为协议档位估读。
- **Windows 输入**：可调音量、静音和测试收音。音量与静音会影响其他应用；点击测试才会启动音频采集，最长 30 秒，不保存录音。不会自动切换系统默认设备。
- **充电时自动静音**：在 TX → 更多中开启，默认关闭。面板运行时，全部在线发射器均上报充电才静音 Windows 输入，停止充电后只恢复面板自己设置的静音。手动取消静音会跳过本轮充电。断连或退出后可能需要手动取消静音。此功能不关闭 TX，不保证加快充电。
- **隐私**：程序不上传设备数据。自动静音偏好保存在 `%LOCALAPPDATA%\MicMiniPanel\charge-mute.txt`。“关于设备”会显示序列号，分享截图或提交问题前请遮挡。

### 常见问题

**显示接口被占用？** 关闭其他 USB 调参工具，等待自动重连。重复启动本程序会唤起原窗口。

**开了安全音轨却左右一样响？** 在录音软件里选择双声道，尝试关闭 Windows「设置 → 系统 → 声音 → 输入 → Wireless Mic Rx → 音频增强」，然后重新打开录音软件。单机实测关闭增强后，安全音轨右侧约低 6 dB。部分应用仍会自行混为单声道。

**设置未确认？** 面板按设备回报更新开关。超时不一定代表写入失败，请先核对实际状态，不要在重要录音中更改参数。

## 开发与测试

```powershell
.\build.cmd test
```

测试无需接收器，使用样例报文验证解析、控制指令、状态互锁、充电静音、峰值及界面渲染，不会写入硬件。测试程序和预览 PNG 生成在 `src\` 下，不纳入版本控制。

| 文件 | 内容 |
| --- | --- |
| `src/Protocol.cs` | v2 帧校验、状态解析和指令编码 |
| `src/Receiver.cs` | WinUSB 通信、重连、设置回读 |
| `src/Audio.cs`、`src/ChargeMute.cs` | Windows 音频端点、收音测试与静音策略 |
| `src/Main.xaml`、`src/Panel.cs` | 界面与交互 |
| `src/Tests.cs` | 离线测试 |

## 构建发布包

在 Windows PowerShell 中运行 `./scripts/package.ps1 -Tag v1.0.0` 即可先跑离线测试，再生成版本化的可执行文件、包含使用说明和许可证的 ZIP、SHA-256 清单。输出目录为 `dist/v1.0.0/`。省略标签生成不发布的 snapshot 构建。

[GitHub Actions](https://github.com/Bodada798/dji-mic-mini-control/actions/workflows/windows.yml) 在分支推送、Pull Request 和手动运行时执行测试并上传构建产物，保留 14 天，不创建正式版。维护者推送新的稳定标签（例如 `git tag v1.0.1` 后执行 `git push origin v1.0.1`）时，工作流在测试通过后校验产物并创建 GitHub Release。只允许发布作业写入仓库。

## 参考与许可

- [DJI Mic Control 协议文档](https://github.com/ShadowBitBasher/DJI-Mic-Control/blob/9ba76880807a71d4eaba74c785dbee186a98f43b/PROTOCOL.md)（Unlicense）
- [Mic Mini 2 双 TX 状态解析与测试报文](https://github.com/lanaswbj/Dji-mic-mini-2-control/blob/e9166b3e5eb0888762fa53199c08af0b68aa470f/crates/protocol/src/models/mic_mini.rs)（Unlicense）
- [dji-mic-mo](https://github.com/usokawa/dji-mic-mo)（RX 电量字段交叉参考）
- [DJI Mic Mini 2 官方常见问题](https://www.dji.com/cn/mic-mini-2/faq)

项目原创代码和插图按 [MIT License](LICENSE) 开源。DJI 及相关产品名称和商标归各自所有者所有，仅用于说明兼容性。本项目与 DJI 无隶属关系，未经其认证或背书。
