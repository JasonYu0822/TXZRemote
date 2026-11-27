# WinUI 3 验收记录

日期：2026-11-25  
应用：同行者设备测试助手 WinUI 3 + .NET 10  
环境：Windows 10.0.19045 x64，.NET SDK 10.0.404

## 离线验证

| 项 | 命令 | 结果 |
|---|---|---|
| 全量构建 | `dotnet build TXZRemote.sln -c Debug -p:Platform=x64` | 通过，0 warning / 0 error |
| Core 测试 | 干净 PATH 下 `dotnet test TXZRemote.sln` | 78 / 78 |
| Infrastructure 测试 | 同上 | 63 / 63 |
| Media 测试 | 同上 | 42 / 42，总计 183 |
| DeviceHarness adb | `dotnet run --project tools/TXZRemote.DeviceHarness -- --suite adb` | ADB 路径与版本 PASS；当前无连接设备，按设计 FAIL，退出码 2 |
| Windows App SDK / XAML | Debug x64 编译 | 通过 |
| Release 发布 | `dotnet publish ... -o artifacts\release` | 通过，目录内仅 `TXZRemote.App.exe` |

发布产物：`artifacts\release\TXZRemote.App.exe`，277,727,856 B，SHA-256
`70D858543364AAFF42DD20CF602B7C613FA04F7A1539344DD8EC7DD87BE4F2F7`。
该 EXE 为 Windows x64 GUI 单文件，Windows App SDK 自包含；首次启动会将 bundle
内容解压到 `%TEMP%\.net\TXZRemote.App\<id>`，运行时资源另行解压到
`%LOCALAPPDATA%\TXZRemote\runtime`。

## 尚未执行

当前没有连接的 Android 设备，因此以下真机项目未验证，不能标记为通过：

- USB/无线/mDNS 发现、目标迁移和配对。
- scrcpy 首帧、主画面与独立查看双路解码、旋转、DPI 与 resize。
- 只读/控制切换、触摸、滚轮、键盘与粘贴。
- 虚拟麦克风 READY、20 ms PCM、目标应用重启、录音选路和重新注册 mix。
- Edge TTS、本机试听、物理麦克风隔离和恢复。
- 位置 test provider、GPS/fused、停止恢复和失败重试。
- 单应用/整机录音静音退出恢复。
- 退出后 forward、远端 JAR/PID、scrcpy server、mix、AppOps、`sensor_privacy` 和定位残留检查。
- Win11 22H2+ Mica、Snap Layouts 与标题栏视觉验收。

## 设备到位后的最小回归顺序

1. `--suite adb`、`--suite broadcast`，确认设备解析和目标过滤。
2. 打开设备画面，验证首帧、独立查看、控制开关、旋转和窗口缩放。
3. 运行 `--suite mirror`，再检查 forward、远端 JAR/PID 和 scrcpy 进程清理。
4. 启动语音注入，验证 READY、选路、PCM、TTS 和停止恢复。
5. 运行 `--suite vmic`，再检查 forward、JAR/PID、mix 和物理麦克风。
6. 启用定位和录音静音，退出应用，检查 provider、AppOps 和 `sensor_privacy`。
7. 运行 `--suite cleanup`；只有确认目标后才使用 `--execute`。

真机状态改变后必须执行 `docs/winui-parity.md` §14 的残留检查。
