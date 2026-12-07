# RocoRecorder · 洛克王国世界录屏

窗口 / 整屏录制工具：Windows Graphics Capture + GDI 回退捕获，WASAPI 系统声音，FFmpeg 编码（MKV 录制 → 停止后转 MP4）。v0.3.1 起只保留录制模块，原图鉴/对比/收藏功能归档在 tag `v0.2.0-full`。

## 功能

- **两种录制目标**：选择游戏窗口，或勾选「录全屏」直接录整块显示器（多显示器可选）。
- **对局自动录制**：点击「开始预览」后自动检测；出现「确认首发」自动开录，出现「我方战况」3 秒后自动停止并保存。窗口/整屏均可用，不要求游戏前台。
- **同名窗口选择**：启动器与游戏同名时按进程名优先，再按窗口面积选择，避免误选 `nrc_launcher`。
- **系统声音**：WASAPI loopback（48 kHz / 16 bit / 立体声），与画面按同一时钟对齐；无声自动降级为纯视频，不中断录制。
- **全局热键**：`F9` 开始、`F10` 停止；注册冲突（错误码 1409）会在状态栏提示。
- **倒计时与指示窗**：F9 后可选 0/3/5 秒倒计时；录制中屏幕角落显示 REC 计时，指示窗通过 `WDA_EXCLUDEFROMCAPTURE` 排除在录像之外，位置可选四角或整体关闭。
- **崩溃安全**：录制写 MKV，进程被杀也能播；下次启动扫描未完成录像，可一键 remux 修复并校验 SHA-256。
- **自动转 MP4**：停止后用 `-c copy` 秒级转封装，成功即删除 MKV；损坏文件移入 `recover/`。
- **磁盘守护**：开始前剩余空间 < 2 GB 警告、< 1 GB 拒绝；录制中 < 1 GB 自动停止并保存。
- **命名规则**：`{进程名}_{yyyyMMdd_HHmmss}.mp4`，同名自动追加 `_2`…`_999`。
- **可配置**：保存目录、分辨率（原始/1080p/720p/480p，只缩小不放大）、帧率（30/60/120）、码率（500–100000 kbps）、提示音、托盘通知、关闭到托盘。

## 环境要求

- Windows 10 2004 (19041) 或更高
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（仅构建需要；发布可自包含）
- FFmpeg 8/9（需含 `h264_nvenc` / `libx264`）。程序按以下顺序查找：
  1. 设置过的路径 / 程序目录 `tools\ffmpeg.exe`
  2. `PATH`
  3. WinGet 安装目录

  推荐：`winget install Gyan.FFmpeg`

> 程序启动时会请求管理员权限（`requireAdministrator`），用于窗口捕获、全局热键与托盘。

## 构建

```powershell
dotnet build .\RocoRecorder.sln -c Debug
# 产物：src\RocoRecorder.App\bin\x64\Debug\net8.0-windows10.0.19041.0\RocoRecorder.exe
```

首次构建需要能访问 NuGet（项目仅用框架自带库，无第三方包）。

## 发布（便携版）

```powershell
dotnet publish .\src\RocoRecorder.App\RocoRecorder.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false -o .\dist\RocoRecorder-v0.3.1-win-x64
```

发布目录结构：

```
RocoRecorder-v0.3.1-win-x64\
  RocoRecorder.exe
  D3DCompiler_47_cor3.dll
  PenImc_cor3.dll
  PresentationNative_cor3.dll
  vcruntime140_cor3.dll
  wpfgfx_cor3.dll
  VERSION.txt
  SHA256SUMS.txt
```

主程序单文件约 74 MB，另带 5 个 WPF 原生 DLL。原生 DLL 不打包进 exe，因此启动时不会解压到 `%TEMP%`，避免临时目录受限的机器无法启动。

## 使用

1. 启动后托盘常驻；选择窗口或勾选「录全屏」→「开始预览」确认画面。最小化窗口也会列在下拉里（标注「最小化」），选中后开始预览会自动还原。预览时不显示 Windows 的黄色捕获提示框。预览期间自动检测对局：出现「确认首发」自动开录，出现「我方战况」3 秒后自动停止。
2. 也可 `F9` 手动开始、`F10` 手动停止；异常局（掉线/闪退）不会自动停，请按 `F10`。
3. 录制中可最小化到托盘；停止后自动转 MP4 并写入保存目录（默认 `视频\洛克王国复盘`）。

## 自检命令（开发用）

| 命令 | 用途 |
|---|---|
| `RocoRecorder.exe --rectest <json> <秒数> [hwnd\|monitor\|self] [audio:0\|1] [fps:NN] [size:NNN]` | 无窗口录制自检：验证 h264+aac、时长、音量、命名 |
| `RocoRecorder.exe --uitest <json> [screen:1]` | 端到端 UI 自检：倒计时 → 录制 → 停止 → 校验产物 |
| `RocoRecorder.exe --hotkeytest <json> [次数] [screen:1]` | F9/F10 延迟与重复文件检查（E-R-01） |
| `RocoRecorder.exe --recovertest <目录> <json>` | 崩溃恢复：孤儿 MKV → MP4 + SHA-256 |
| `RocoRecorder.exe --settingstest <json>` | 设置页构造与保存/读取往返 |
| `RocoRecorder.exe --hotkeyprobe <json>` | 热键注册与冲突检测 |
| `RocoRecorder.exe --selftest <json> [hwnd\|monitor]` | 捕获链路自检（WGC/GDI 回退、完整性） |
| `RocoRecorder.exe --autorecordtest <json> <start.png> <end.png>` | 自动录制离线自检：首发/结算检测 + 状态机 |
| `RocoRecorder.exe --autorecordlive <json> "窗口标题"` | 自动录制端到端自检：预览 → 自动开录 → 自动停止 → MP4 |
| `RocoRecorder.exe --winshow "标题" <秒数> <start.png> <切换秒> <end.png>` | 生成自动录制测试窗口，定时切换首发/结算图 |
| `RocoRecorder.exe --settingsshot <png>` | 设置页离屏渲染截图 |

日志：`%LOCALAPPDATA%\RocoRecorder\capture.log`（不可写时回退 exe 目录 / 临时目录）。

## 目录结构

```
RocoRecorder.sln
src/RocoRecorder.App/          外壳 exe：App、ShellWindow、托盘、自检、单实例、热键
src/RocoRecorder.Recorder/     录制：WGC/GDI、Recorder(FFmpeg)、WASAPI、设置页、RecorderView
docs/                          技术方案、实施记录、需求分析
```

## 文档

- [技术方案](docs/阶段一-录屏模块-技术方案.md)
- [实施记录（T0–T11，含验收数据）](docs/阶段一-实施记录.md)
- [自动录制执行文档](docs/自动录制-执行文档.md)
- [需求分析](docs/洛克王国世界-赛后复盘工具-需求分析.md)

完整版（含图鉴/对比/收藏/Studio）见 tag `v0.2.0-full`。

## 已知限制

- 自动录制的“确认首发”依赖系统中文 OCR 语言包；结算“我方战况”用左上角黄色斜幅+白色块版面判定，官方大改结算 UI 后需校准阈值。
- 全屏独占的 D3D 游戏无法捕获（窗口与整屏模式相同），请使用无边框窗口/窗口化。
- 低完整性进程（如受限环境）下 WGC 会失败并回退 GDI，帧率约 30 fps。
- 发布包未做代码签名，首次运行可能触发 Windows SmartScreen；FFmpeg 仍需用户自行安装或放入 `tools\ffmpeg.exe`。
- 便携版必须把 5 个原生 DLL 与 `RocoRecorder.exe` 放在同一目录，不能单独删除或移动。
- 大分辨率源 + 高帧率 + 缩放同时使用时，编码管道吞吐可能不足（输出帧率仍稳定，源帧会重复）；建议 1080p 源用 60 fps，或整屏用 30 fps。

## 许可

暂未指定许可证。如需开源请补充 `LICENSE`（注意 FFmpeg 的 LGPL/GPL 合规：本程序仅以子进程调用 FFmpeg，不静态链接）。
