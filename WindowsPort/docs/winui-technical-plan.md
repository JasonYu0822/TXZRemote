# 同行者设备测试助手 WinUI 3 + .NET 10 技术方案

| 项 | 值 |
|---|---|
| 文档版本 | 1.0 |
| 日期 | 2026-11-24 |
| 状态 | 待实施 |
| 适用范围 | 将 WindowsPort 从 Electron + React + TypeScript 迁移为纯 WinUI 3 + .NET 10 |
| 行为基线 | 当前 `WindowsPort` 源码、测试和 `docs/logic-spec.md`、`docs/ui-spec.md` |
| 目标产物 | 单一 WinUI 3 桌面应用，不保留 Electron、React、WebView2 兼容层 |

---

## 1. 背景与决策

当前工作区已经没有 macOS 源码，`WindowsPort` 是唯一可构建实现，也是后续行为基线。Windows 版使用 Electron 39、React 19、TypeScript 5.9，功能已经基本可用，并新增了尚未在旧文档中完整记录的功能。

本方案决定直接迁移到最终形态：

- UI 使用 WinUI 3 / Windows App SDK。
- 业务运行时使用 .NET 10。
- 设备交互继续使用 ADB、scrcpy 5.0.1 和现有 `txz-vmic.jar`。
- 投屏使用 Media Foundation + D3D11 原生解码渲染。
- 地图使用 Mapsui.WinUI + 高德瓦片。
- 不引入 WebView2、React、Electron bridge 或双栈运行时。

“没有中间版本”指不发布 Electron/WinUI 双栈产品或过渡包；开发仍然需要按依赖和风险顺序推进。内部工作包不是产品版本。

---

## 2. 目标与非目标

### 2.1 目标

1. 功能与当前 WindowsPort 对齐，包括新增功能。
2. 保留现有设备协议、命令语义、设置兼容性和清理规则。
3. 获得原生 Windows 窗口、Mica、系统圆角、Snap Layouts 和更低的运行时开销。
4. 用纯 .NET 业务层替代 Electron 主进程和 preload IPC。
5. 用原生 H.264 解码渲染替代 WebCodecs。
6. 用 Mapsui 替代 Leaflet，同时保留高德瓦片和 GCJ-02/WGS-84 转换。
7. 保持非打包、自包含、单文件 EXE 的 portable 分发方式。
8. 建立可重复的单元测试、契约测试和真机回归工具。

### 2.2 非目标

1. 不恢复 macOS 代码或跨平台支持。
2. 不重新设计产品界面；外观和交互以现有 UI 规格为准。
3. 不重写 scrcpy server 或虚拟麦克风 Java helper。
4. 不引入云端后端、数据库或账号体系。
5. 不使用 WebView2 承载最终 UI、地图或投屏。
6. 不为了迁移而引入微服务、MediatR、Prism 等重架构。
7. 不新增无关功能，不顺手修复与迁移无关的旧问题。

---

## 3. 当前工作区盘点

### 3.1 目录

```text
E:\MyDevApp\TXZRemote
├─ AGENTS.md
├─ README.md
├─ 源码使用说明.txt
└─ WindowsPort
   ├─ src/main           Electron 主进程、ADB、投屏、虚拟麦克风、文件
   ├─ src/preload        contextBridge IPC
   ├─ src/renderer       React 十页界面、地图、投屏画布
   ├─ src/shared         领域类型、纯函数、命令构造、测试
   ├─ resources          随包 ADB、scrcpy server、虚拟麦克风 jar、图标
   ├─ docs               业务规格、界面规格、构建记录
   └─ package.json       Electron/Vite/React/Vitest
```

当前仓库没有 `.git`。迁移前必须初始化 Git 或做完整离线备份，否则没有可靠回滚点。

### 3.2 现有技术栈

| 项 | 当前值 |
|---|---|
| 桌面容器 | Electron 39.2.7 |
| UI | React 19.3.1 + ReactDOM |
| 语言 | TypeScript 5.9.3 |
| 构建 | electron-vite 5 + Vite 7 |
| 测试 | Vitest 5 |
| 打包 | electron-builder 26.18.0，Windows x64 portable |
| 地图 | Leaflet + 高德栅格瓦片 |
| 投屏 | scrcpy 5.0.1 server + WebCodecs H.264 |
| 虚拟麦克风 | `txz-vmic.jar` + `adb forward` + PCM socket |
| TTS | Edge 在线神经语音 + Web Audio MP3 解码 |
| 设置 | Electron userData 下 `settings.json` |

### 3.3 功能范围

当前共有十页：

1. 文字指令
2. 语音注入
3. 设备画面
4. 连接管理
5. 位置模拟
6. 场景测试
7. 应用管理
8. 文件与录音
9. ADB 命令
10. 操作记录

关键能力包括：

- USB/无线 ADB 设备发现、稳定键、目标自动选择。
- ADB 二维码配对、mDNS 服务和六位码。
- 文本广播、历史收藏、Action/URI 参数。
- scrcpy 投屏、只读/控制、独立查看窗口、锁屏/熄屏/断线状态。
- 虚拟麦克风能力检测、自动重启目标、Edge TTS、48 kHz PCM、录音选路、重新注册 mix、物理麦克风隔离。
- 高德地图、地点搜索、反向地址解析、拖动选点、Android test provider、停止恢复。
- 倒车、调试页、模拟通话、单应用/整机录音静音。
- 进程、应用操作、APK 安装、截图、ZIP 导出、RF 转 WAV、本地播放。
- 自由 ADB 子命令、快捷命令、完整操作记录。

### 3.4 代码与测试规模

| 区域 | 约行数 |
|---|---:|
| `src/main` | 8,618 |
| `src/renderer` | 5,278 |
| `src/shared` | 4,747 |
| 合计 | 18,839 |

测试：12 个测试文件，55 项测试。现有测试主要覆盖纯函数、命令构造、投屏协议、虚拟麦克风解析、RF、日志解析。

UI 侧：

- 十个页面约 2.5k 行 TSX。
- `styles.css` 约 2,305 行。
- 侧栏、标题栏、卡片、表单行、响应式布局都有明确规格。

### 3.5 当前验证状态

根据 `WindowsPort/docs/build.md`：

- `npm run typecheck` 通过。
- `npm test` 通过。
- `npm run build` 通过。
- 投屏首帧、独立查看、Edge TTS、位置模拟、高德底图、二维码、Mica、单应用录音静音、portable 启动均已验证。

真机约束仍然有效：

- 不 root、不改系统分区、不安装 APK。
- 真机操作后清理 forward、远端 jar、pid、mix 和助手进程状态。
- 用户正在使用语音助手时先询问。
- TTS 只使用中性文本。

### 3.6 文档与环境债务

1. `docs/logic-spec.md` 仍把 macOS Swift 源码列为基线；macOS 代码删除后，应以 `WindowsPort` TS 实现和测试为准。
2. `AGENTS.md` 仍有大量 macOS 历史说明；迁移前应更新或明确标注 WindowsPort 为唯一基线。
3. 新增功能尚未系统化写入迁移清单；开工前必须从当前代码和 README 盘点。
4. 当前机器没有 `dotnet`、`winapp` 或 WinUI workload；需要安装 .NET 10 SDK 和 Visual Studio 2026 的 WinUI 开发工作负载。
5. 仓库没有 Git；必须先建立版本控制或完整备份。

---

## 4. 不可破坏的业务不变量

迁移可以重写代码，但不能破坏以下语义：

1. `AdbDevice` 解析必须从右往左剥离 `key:value` 字段，serial 可能包含空格。
2. 目标选择按 `stableKey` 记忆；换 USB/TCP/mDNS 通道时迁移选择。
3. 投屏和虚拟麦克风运行期间固定 serial，设备列表顺序变化不得改变目标。
4. 全局 `busy` 只允许一个 adb 操作；投屏/虚拟麦克风建立首帧或 socket 后必须释放。
5. 屏幕状态查询失败时保留同一 serial 的上次结果，换设备才重置。
6. 二维码内容是 `WIFI:T:ADB;S:<mDNS 服务名>;P:<配对码>;;`，不是 IP 或 Wi-Fi 密码。
7. 文字广播使用参数数组，不能让 URI 中的 `?` 或中文经过 shell 展开。
8. 虚拟麦克风必须先等待 `TXZ_VMIC_READY`，再连接 socket；连接成功后立即持续发送 20 ms 静音/PCM 帧。
9. 设备端 helper 的 AudioTrack 约 700 ms 没有 PCM 会被移除；不能先等选路再开始送音频。
10. 目标应用重启按“连续存活 14 秒”判断，最多 3 次；冷启动崩溃与注入无关。
11. 录音选路监控持续运行；重新注册 mix 是恢复手段，不能只看一次选路结果。
12. 物理麦克风隔离使用 `sensor_privacy`；停止或异常退出必须恢复，恢复失败要保留待恢复记录。
13. scrcpy 会话使用随机 SCID、独立远端 JAR/PID、`adb forward tcp:0`；控制通道默认关闭。
14. 独立查看窗口使用第二路解码/渲染，不与主窗口共享同一个 swap chain。
15. 主窗口关闭等于退出应用；清理只能由统一 ShutdownCoordinator 执行。
16. 单应用静音恢复必须 `default` → 读回 → 必要时 `allow`，只有读回确认后才清记录。
17. `AdbMode`、`MicMuteMode` 等持久化原始值不能改，否则旧设置失效。
18. 退出时清理 forward、远端 jar/pid、mix、虚拟定位和麦克风恢复，全部有界超时。

---

## 5. 目标技术架构

### 5.1 版本基线

| 组件 | 目标 |
|---|---|
| 运行时 | .NET 10 LTS |
| UI | WinUI 3 / Windows App SDK 2.7 稳定版 |
| 目标框架 | `net10.0-windows10.0.19041.0` |
| 架构 | x64 优先，ARM64 后续可选 |
| MVVM | CommunityToolkit.Mvvm 8.4.x |
| DI | Microsoft.Extensions.DependencyInjection |
| 日志 | Microsoft.Extensions.Logging + 自定义 LogStore |
| JSON | System.Text.Json |
| 地图 | Mapsui.WinUI 5.2.x |
| 音频 | NAudio 3.3.x + NLayer |
| 二维码 | QRCoder 1.9.x |
| 媒体 | Media Foundation + D3D11 + SwapChainPanel |
| 发布 | 非打包、自包含、`PublishSingleFile` |

### 5.2 解决方案结构

```text
TXZRemote.sln
├─ src/
│  ├─ TXZRemote.App
│  ├─ TXZRemote.Core
│  ├─ TXZRemote.Infrastructure
│  ├─ TXZRemote.Media
│  └─ TXZRemote.Platform
├─ tools/
│  └─ TXZRemote.DeviceHarness
└─ tests/
   ├─ TXZRemote.Core.Tests
   ├─ TXZRemote.Infrastructure.Tests
   └─ TXZRemote.Media.Tests
```

### 5.3 项目职责

#### TXZRemote.Core

纯 .NET 类库，不引用 WinUI、Windows App SDK 或具体 UI 类型。

包含：

- 领域模型：设备、目标、日志、语音历史、进程、定位、RF、虚拟麦克风状态。
- 命令构造：广播、按键、进程、APK、截图、录音、定位、麦克风静音。
- 解析器：`adb devices -l`、`dumpsys window`、`dumpsys media.audio_policy`、`ps`、`resolve-activity`。
- scrcpy 纯协议：包头、触摸、滚动、键盘、文本、返回键。
- 虚拟麦克风状态机。
- 坐标转换：WGS-84、GCJ-02、BD-09、百度墨卡托。
- Edge TTS token 纯函数。
- 设置模型和版本迁移。
- 所有服务接口。

#### TXZRemote.Infrastructure

外部世界适配层。

包含：

- ADB 路径解析、进程执行、超时和输出解析。
- 设备刷新、屏幕状态、配对、mDNS。
- 设置存储、日志存储、文件选择、ZIP、截图。
- Edge TTS WebSocket。
- MP3 解码和重采样。
- 地点搜索、反向地址解析。
- 二维码生成。
- RF 解密和 WAV。

#### TXZRemote.Media

设备媒体会话。

包含：

- scrcpy 推包、forward、server 启动、视频/控制 socket、握手、读包、清理。
- H.264 Media Foundation 解码。
- D3D11 NV12 渲染和 `SwapChainPanel` 绑定。
- GOP 缓存、第二解码器、最后一帧保留。
- PCM 分帧和 socket 写入。
- 虚拟麦克风 helper 会话。
- 音频预览。

#### TXZRemote.App

WinUI 3 应用。

包含：

- `App.xaml`、`MainWindow`、生命周期、单实例。
- Shell、侧栏、标题栏、Mica、页面导航。
- 十个页面和对应 ViewModel。
- 公共控件、主题资源、响应式布局。
- 对话框、文件选择、剪贴板、键盘快捷键。

#### TXZRemote.Platform

Windows 平台集成。

包含：

- `AppInstance` 单实例和激活转发。
- 随包资源解压和 SHA256 校验。
- 文件选择器 HWND 初始化。
- DWM/Mica 和标题栏辅助。
- ShutdownCoordinator。
- 进程、窗口、DPI 和清单辅助。

#### TXZRemote.DeviceHarness

控制台真机验证工具，不进入产品分发。

包含：

- `--suite adb`
- `--suite pair`
- `--suite broadcast`
- `--suite vmic`
- `--suite mirror`
- `--suite location`
- `--suite cleanup`

### 5.4 依赖规则

```text
App -> Core
App -> Infrastructure
App -> Media
App -> Platform
Infrastructure -> Core
Media -> Core
Platform -> Core
Core -> 无 UI / 无 Windows App SDK 依赖
```

禁止：

- Core 引用 WinUI。
- ViewModel 直接 `Process.Start`。
- 页面直接拼 adb/shell 字符串。
- Media 直接弹对话框或更新页面属性。
- Infrastructure 依赖页面状态。

### 5.5 关键接口

```csharp
public interface IAdbRunner
{
    Task<AdbResult> RunAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public interface IDeviceSession
{
    string? TargetSerial { get; }
    Task RefreshAsync(CancellationToken cancellationToken);
    Task SelectAsync(string serial, CancellationToken cancellationToken);
}

public interface IMirrorSession : IAsyncDisposable
{
    string Serial { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    ChannelReader<MirrorPacket> Packets { get; }
}

public interface IVirtualMicSession : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    ValueTask EnqueuePcmAsync(
        ReadOnlyMemory<short> samples,
        CancellationToken cancellationToken);
}

public interface ITtsService
{
    Task<byte[]> SynthesizeMp3Async(
        string text,
        string voiceId,
        CancellationToken cancellationToken);
}

public interface IMapService
{
    Task<IReadOnlyList<Place>> SearchAsync(
        string query,
        CancellationToken cancellationToken);
    Task<Place?> ReverseAsync(
        GeoCoordinate coordinate,
        CancellationToken cancellationToken);
}

public interface IShutdownParticipant
{
    int Order { get; }
    Task ShutdownAsync(CancellationToken cancellationToken);
}
```

---

## 6. 关键模块设计

### 6.1 ADB 与设备

#### AdbPathResolver

顺序：

1. 用户自定义路径。
2. `ADB_PATH`。
3. 随包 resources 中复制后的稳定路径。
4. 常见 Android SDK / Homebrew / PATH。

每次重新计算，不缓存过期路径。切换 ADB 来源时刷新设备列表。

#### AdbRunner

- `ProcessStartInfo.ArgumentList`，不拼 shell 字符串。
- `CreateNoWindow=true`，隐藏子进程窗口。
- stdout/stderr 全部异步读取，避免死锁。
- 默认 15 秒超时；长任务显式传更长超时。
- 超时先 `Kill(entireProcessTree: true)`，等待退出。
- 返回 `AdbResult`：exit code、stdout、stderr、combined、display command。
- 大二进制输出使用 `RunDataAsync`，例如 `exec-out screencap -p`。

#### DeviceRefreshService

- 4 秒轮询 `adb devices -l`。
- 不占全局 busy。
- 自动选择规则与当前一致：当前目标在线则保留；断开、离线、消失或从无设备变为有设备时自动选第一台可用设备。
- 设备选择按 `stableKey` 迁移。

#### ScreenStateProbe

- 每 4 秒随设备刷新执行一次只读 `dumpsys window`。
- 5 秒超时。
- 解析锁屏优先于熄屏。
- 查询失败保留同 serial 的上次结果；换设备重置。

#### 配对

- 生成 `WIFI:T:ADB;S:<service>;P:<code>;;`。
- 轮询 `adb mdns services`。
- 只接受与配对地址同 IP 的连接服务。
- 二维码由 QRCoder 生成 PNG，显示在 WinUI `Image`。

### 6.2 文字广播

- 输入文本、Action、URI 模板、附加参数。
- 命令数组直接交给 `ProcessStartInfo.ArgumentList`。
- 成功后写入语音历史，最多 50 条；收藏不受限制。
- 静音期间禁止发送。
- 投屏/虚拟麦克风运行期间目标固定。

### 6.3 投屏

#### ScrcpySession

流程：

1. 校验 serial、jar、ADB。
2. 推送 `scrcpy-server`。
3. `adb forward tcp:0 localabstract:scrcpy_<scid>`。
4. 启动 `app_process`，记录远端 PID。
5. 连接视频 socket，读取 1 字节握手。
6. 读取 64 字节设备名、4 字节 codec、12 字节 session header。
7. 验证 codec 为 `h264`。
8. 启动读包循环。
9. 控制模式开启时连接第二个 control socket。
10. 停止时关闭 socket、终止 server、删除 forward、jar、pid。

#### 协议

保留当前 `mirrorProtocol.ts` 语义：

- 触摸：32 字节。
- 滚动：21 字节。
- 键盘：14 字节。
- 文本：1 + 4 + UTF-8。
- 返回键：2 字节。
- 坐标映射按视频等比缩放和黑边计算。

#### H.264 解码

使用 Media Foundation H.264 MFT：

- `CLSID_CMSH264DecoderMFT`
- 输入 `MFVideoFormat_H264` 或 `MFVideoFormat_H264_ES`
- 输出 `MFVideoFormat_NV12`
- 设置低延迟模式
- 处理 SPS/PPS 配置包
- 按关键帧恢复解码
- 保持解码顺序，不能丢参考帧

如果 `IMFTransform` 在某些驱动上表现不稳定，备选：

- `MediaPlayerElement` + `MediaStreamSource`，用于快速验证延迟是否可接受。
- `LibVLCSharp.WinUI` 或 `FlyleafLib`，作为受控第三方媒体库。

不使用 WebView2 承载最终投屏。

#### D3D11 渲染

- 创建 D3D11 device、DXGI swap chain。
- 通过 `ISwapChainPanelNative` 绑定到 WinUI `SwapChainPanel`。
- NV12 → RGB pixel shader。
- 独立渲染线程。
- `Present(0, 0)` 或低延迟呈现。
- 处理 DPI 缩放和窗口尺寸变化。
- 断线时保留最后一帧纹理，用 shader 模糊。

#### 独立查看窗口

- 第二个 `Window`，第二个 `SwapChainPanel`。
- 第二个解码器实例。
- 共享 `MirrorPacket` 流。
- 打开时先回放最近 GOP，避免等待下一个关键帧。

#### 输入

- `PointerPressed/Moved/Released` → 触摸。
- `PointerWheelChanged` → 滚动。
- `KeyDown/KeyUp` → Android keycode。
- 文本输入使用独立 `TextBox` 或隐藏文本编辑上下文，避免 IME 与远程键盘冲突。
- `SwapChainPanel` 必须可聚焦，处理 DPI 和黑边坐标映射。

### 6.4 虚拟麦克风与 TTS

#### VirtualMicSession

- 复用 `txz-vmic.jar`、`app_process`、`adb forward`。
- 等待 `TXZ_VMIC_READY` 后再连接。
- 连接后立即启动 PCM 发送。
- 20 ms 一帧：48 kHz、mono、PCM16、960 samples。
- 120 ms 前静音 + 300 ms 后静音。
- 写失败只上报一次，停止会话并进入 `failed`。

#### VirtualMicController

状态：

```text
idle / checking / ready / starting / streaming / stopping / failed
```

启动：

1. 校验能力、serial、UID、jar、麦克风未静音。
2. 获取 busy。
3. 固定目标。
4. 启动 session。
5. 释放 busy。
6. 自动重启目标应用，最多 3 次，连续存活 14 秒算成功。
7. 进入 streaming。
8. 启动选路轮询。

其他：

- `reapplyMix` 停旧 session，重新完整启动。
- 选路监控按 active submix > active physical > inactive submix > 任意记录 > 无记录。
- 物理麦克风隔离使用 `sensor_privacy`，记录待恢复 serial。

#### Edge TTS

- `ClientWebSocket` 连接 Edge Read Aloud。
- SSML 输出 24 kHz mono MP3。
- NLayer 解码 MP3，NAudio 重采样到 48 kHz mono PCM16。
- token 算法移植为纯 C#，用现有测试向量校验。
- 合成失败直接报错，不静默回退系统语音。

### 6.5 地图与定位

- `Mapsui.WinUI` `MapControl`。
- 自定义高德 `TileSource`，复用：
  `https://webrd0{s}.is.autonavi.com/appmaptile?lang=zh_cn&size=1&scale=1&style=8&x={x}&y={y}&z={z}`
- 显示坐标 `wgs84ToGcj02`，点选和拖动回传 `gcj02ToWgs84`。
- 标记拖动通过 pointer capture + `Viewport.ScreenToWorld` 实现。
- 搜索优先级：高德 Key → 百度 → Photon。
- 反向地址：高德 → Photon。
- 定位 provider、精度、test provider、停止恢复逻辑保持不变。

---

## 7. 状态、并发与生命周期

### 7.1 状态归属

| 状态 | 所有者 |
|---|---|
| 设备列表、当前目标、busy、日志、语音历史、设置 | `AppSession` |
| 投屏状态、视频尺寸、控制模式 | `MirrorController` |
| 虚拟麦克风状态、能力、选路、隔离 | `VirtualMicController` |
| 定位状态、恢复记录 | `MockLocationController` |
| 页面展开、筛选、输入焦点 | 页面 ViewModel |

页面 ViewModel 不复制全局状态。

### 7.2 并发

- 所有 UI 状态类在 UI 线程创建和更新。
- Core/Infrastructure 使用 `ConfigureAwait(false)`。
- UI 更新通过 `DispatcherQueue.TryEnqueue`。
- `AdbOperationGate` 使用 `SemaphoreSlim(1,1)`。
- 视频包使用 `Channel<MirrorPacket>`。
- PCM 使用有界 `Channel<short[]>` 或环形缓冲。
- 日志批量刷新，建议 100 ms 合并一次。
- 禁止 `async void`，事件处理器除外。
- 禁止 UI 线程 `.Result`、`.Wait()`、`Thread.Sleep`。

### 7.3 ShutdownCoordinator

顺序：

1. 停止投屏。
2. 停止虚拟麦克风。
3. 恢复物理麦克风。
4. 恢复虚拟定位。
5. 删除 forward。
6. 结束 adb/scrcpy/java 子进程。
7. 刷新设置和历史。

每个参与者有独立超时，默认 3 到 5 秒。主窗口关闭时：

1. 拦截首次关闭。
2. 显示必要的“正在退出”状态。
3. 执行 ShutdownCoordinator。
4. 第二次调用 `Close()` 真正退出。

---

## 8. UI 方案

### 8.1 窗口

- 主窗口默认 1120 × 760，最小 860 × 660。
- 独立查看窗口默认 760 × 680，最小 480 × 360。
- `ExtendsContentIntoTitleBar=true`。
- `SetTitleBar` 指定拖拽区域。
- `Window.SystemBackdrop = new MicaBackdrop()`。
- 标题栏和侧栏使用 `SystemBackdropElement` 透出 Mica。
- 内容区白色。
- 保留 DWM 原生圆角、阴影、厚边框和 Snap Layouts。
- Windows 10 回退为浅色半透明或纯色背景。

### 8.2 导航

- 侧栏三组十页。
- 顶部品牌区。
- 设备列表每 4 秒刷新。
- 点击设备即选目标。
- 底部固定“当前设备”。
- 投屏状态、设备昵称、复制 serial。
- 窄窗自动收为图标侧栏。
- 页面内容独立滚动。

### 8.3 页面

| 页面 | 主要职责 |
|---|---|
| 文字指令 | 广播、历史、收藏、参数、命令预览 |
| 语音注入 | 能力检测、启停、TTS、选路、隔离、恢复 |
| 设备画面 | 投屏、独立查看、键鼠、远程按键、状态 |
| 连接管理 | 连接、配对、二维码、ADB 来源、服务、指引 |
| 位置模拟 | 地图、坐标、provider、精度、启停、恢复 |
| 场景测试 | 倒车、调试页、通话、录音限制 |
| 应用管理 | 进程、筛选、刷新、结束、清理、卸载、APK |
| 文件与录音 | 截图、采集、ZIP、RF、播放、清理 |
| ADB 命令 | 自由命令、预览、快捷命令 |
| 操作记录 | 时间线、级别、输出、logcat、导出、清空 |

### 8.4 控件与样式

公共控件：

- `Card`
- `SectionHeader`
- `FormField`
- `AdaptivePair`
- `StatusPill`
- `EmptyState`
- `BusyOverlay`
- `CopyButton`
- `LogList`

样式拆分：

- `ThemeResources.xaml`
- `Typography.xaml`
- `Controls.xaml`
- `Pages/*.xaml`

使用 `x:Bind`；列表使用 `ListView` 或 `ItemsRepeater` 虚拟化。不要把所有 2,300 行 CSS 翻译成一个巨型 ResourceDictionary。

### 8.5 响应式

- 宽度不足时侧栏图标化。
- 表单行从左右排列改为上下排列。
- 设备画面保持宽高比，黑边居中。
- 页面根滚动，卡片内部不自造滚动区。
- 使用 `VisualStateManager` + `AdaptiveTrigger`。

### 8.6 性能

- 视频和 PCM 不逐帧更新 UI。
- 日志环形缓冲，批量通知。
- 进程列表按需刷新。
- 图片使用流式 `BitmapImage`，不长期持有大字节数组。
- 页面离开时取消订阅和定时器。
- 避免在 UI 线程做 JSON 解析、文件 IO、ZIP、解密。

---

## 9. 测试与质量

### 9.1 单元测试

- Core 所有纯函数和解析器。
- 命令构造逐参数断言。
- scrcpy 协议逐字节断言。
- 虚拟麦克风状态机转换。
- 录音选路解析。
- 坐标转换。
- Edge TTS token。
- RF 解密。

### 9.2 契约测试

把当前 TS 测试转换为 JSON fixture：

```text
tests/fixtures/commands/*.json
tests/fixtures/scrcpy/*.json
tests/fixtures/virtual-mic/*.json
tests/fixtures/location/*.json
```

C# 测试读取 fixture，比较完整参数、完整字节数组和错误消息。

### 9.3 集成测试

- `FakeAdbRunner` 返回固定 stdout/stderr/exit code。
- 验证超时、子进程退出、编码、错误合并。
- 验证文件选择、ZIP、设置迁移。

### 9.4 真机 Harness

`TXZRemote.DeviceHarness` 提供：

- ADB 版本和设备发现。
- 配对流程。
- 广播发送。
- 虚拟麦克风启动、注入、停止、清理。
- 投屏首帧、控制、停止、清理。
- 定位写入和恢复。

每次操作后检查：

- 无残留 `txz_vmic` forward。
- 无 `/data/local/tmp/txz-vmic-*`。
- 无 scrcpy server 进程。
- mix 已清理。
- 助手回到物理麦克风。

### 9.5 UI 冒烟

只覆盖关键路径：

- 启动和导航。
- 设备选择。
- 广播发送。
- 投屏连接/断开。
- 虚拟麦克风启动/停止。
- 主窗口关闭守卫。

核心回归放在单元测试和 DeviceHarness，不依赖 UI 自动化。

---

## 10. 构建与发布

### 10.1 工程属性

`TXZRemote.App.csproj`：

```xml
<PropertyGroup>
  <OutputType>WinExe</OutputType>
  <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
  <UseWinUI>true</UseWinUI>
  <WindowsPackageType>None</WindowsPackageType>
  <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
  <SelfContained>true</SelfContained>
  <PublishSingleFile>true</PublishSingleFile>
  <RuntimeIdentifier>win-x64</RuntimeIdentifier>
  <Nullable>enable</Nullable>
  <ImplicitUsings>enable</ImplicitUsings>
  <PublishTrimmed>false</PublishTrimmed>
</PropertyGroup>
```

建议：

- `global.json` 固定 .NET 10 SDK。
- `Directory.Packages.props` 统一包版本。
- `Directory.Build.props` 开启 nullable、分析器和统一警告。
- 不开启 trimming / NativeAOT，除非完成 WinUI 和 COM 兼容性验证。

### 10.2 发布命令

```powershell
dotnet publish src/TXZRemote.App/TXZRemote.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:WindowsAppSDKSelfContained=true `
  -p:WindowsPackageType=None
```

### 10.3 资源

随包资源：

- `platform-tools/adb.exe`
- `AdbWinApi.dll`
- `AdbWinUsbApi.dll`
- `scrcpy-server`
- `txz-vmic.jar`
- 许可证和图标

策略：

- 嵌入单文件或作为发布内容。
- 首次启动解压到 `%LocalAppData%\TXZRemote\runtime\<version>`。
- SHA256 清单校验。
- ADB 复制到稳定路径，避免 portable 每次启动触发新防火墙路径。

### 10.4 设置

- 继续兼容 `%APPDATA%\同行者设备测试助手\settings.json`。
- 新增 schema version。
- 读取旧 Electron 设置，迁移后原子写入。
- 不修改 `AdbMode`、`MicMuteMode` 等原始持久化值。

### 10.5 清单

- `asInvoker`
- PerMonitorV2 DPI
- longPathAware
- 不需要管理员权限

---

## 11. 实施计划

以下为工作包，不是产品中间版本。

### WP0：基线保护

- 初始化 Git 或完整备份。
- 冻结 Electron 功能开发，仅保留关键修复。
- 盘点新增功能。
- 更新 `docs/logic-spec.md`、`AGENTS.md`、`README.md` 的基线描述。
- 建立 parity checklist。

### WP1：解决方案与工程基线

- 创建 solution、项目和 `Directory.Packages.props`。
- 配置 nullable、分析器、xUnit、CI。
- 打通 WinUI 空窗口、Mica、自定义标题栏。
- 打通非打包、自包含、单文件发布。

### WP2：Core

- 模型、命令、解析器、协议、状态机、接口。
- 移植现有 TS 测试为 xUnit/fixture。

### WP3：Infrastructure

- AdbRunner、设备刷新、屏幕状态、配对。
- 设置、日志、文件、QR、RF。
- Edge TTS、MP3 解码、地点搜索。

### WP4：Media 投屏

- ScrcpySession。
- Media Foundation 解码。
- D3D11 + SwapChainPanel 渲染。
- 控制协议和输入。
- 独立查看窗口、GOP 缓存、最后一帧。
- DeviceHarness mirror suite。

### WP5：虚拟麦克风与音频

- VirtualMicSession、PcmStreamer。
- VirtualMicController 状态机。
- 录音选路、reapplyMix、隔离恢复。
- TTS 合成、MP3 解码、PCM 注入。
- DeviceHarness vmic suite。

### WP6：App Shell 与页面

- MainWindow、侧栏、导航、主题、公共控件。
- 十页 UI 和 ViewModel。
- 响应式布局、快捷键、对话框。

### WP7：地图与定位

- Mapsui 高德瓦片。
- 标记、拖动、搜索、反向地址。
- test provider 和恢复逻辑。

### WP8：硬化与发布

- 真机回归矩阵。
- 退出清理和异常场景。
- 单文件发布、资源路径、设置迁移。
- 文档、验收记录和版本说明。

### 关键路径

```text
Core -> ScrcpySession -> H.264/D3D11 -> MirrorController -> Mirror UI
```

投屏 Media 管线是唯一可能影响整体方案的技术风险，应优先实现。其余模块可并行推进。

---

## 12. 风险与缓解

| 风险 | 影响 | 缓解 |
|---|---|---|
| Media Foundation 解码延迟或驱动兼容性 | 高 | 先做解码探针和设备矩阵测试；备选 LibVLCSharp/Flyleaf |
| D3D11/SwapChainPanel 互操作复杂 | 高 | 封装渲染器，提供 CPU NV12 回退路径；保留最后一帧纹理 |
| Mapsui 高德瓦片和拖动交互不完整 | 中 | 自定义 TileSource、pointer capture；必要时自绘瓦片层 |
| WinUI 3 自定义标题栏/IME/焦点问题 | 中 | 使用官方 titlebar 模式；文本输入用独立 TextBox |
| 退出清理不完整 | 高 | ShutdownCoordinator + 有界超时 + 真机 Harness |
| 单文件资源路径不稳定 | 中 | 首次解压到 LocalAppData，SHA256 校验 |
| Edge TTS 服务或 token 变化 | 中 | token 纯函数测试；失败直接报错，不静默回退 |
| WinUI 3 版本回归 | 中 | 固定 Windows App SDK 稳定版；升级需回归 |
| 当前无 Git | 高 | 开工前初始化 Git 或完整备份 |
| 当前无 .NET SDK | 中 | 安装 .NET 10 SDK + WinUI workload |

---

## 13. 验收标准

### 13.1 功能

- 十页功能与当前 WindowsPort 对齐。
- 新增功能完成并写入规格。
- 设备选择、配对、广播、投屏、虚拟麦克风、定位、应用、文件、命令、日志全部可用。
- 设置从旧版迁移后行为一致。

### 13.2 行为

- 命令参数与旧版逐项一致。
- scrcpy 协议字节与旧版一致。
- 虚拟麦克风选路、隔离、恢复和清理一致。
- 目标锁定、busy、stableKey 语义一致。
- 主窗口关闭守卫和退出清理一致。

### 13.3 性能

- 投屏首帧、连续播放延迟、鼠标回传延迟和 CPU/GPU 占用不低于当前 Electron 版基线。
- 1080p 连续播放 30 分钟无累积延迟。
- 页面切换不卡顿，日志和进程列表滚动流畅。

### 13.4 稳定性

- 虚拟麦克风连续启停 20 次无残留。
- 投屏连续启停 20 次无残留。
- 异常退出、断线、设备拔插后能恢复。
- 应用退出后无孤儿 adb/scrcpy/java 进程。

### 13.5 交付

- 单元测试、契约测试、Harness 全部通过。
- 单文件 EXE 在干净机器可启动。
- README、AGENTS.md、logic-spec、ui-spec、build 记录更新。
- 生成 WinUI 版验收记录。

---

## 14. 待确认事项

1. 新增功能的具体范围和验收标准。
2. 是否必须支持 Windows 10，还是只保证 Windows 11。
3. 是否需要 ARM64 构建。
4. 是否要求代码签名。
5. 单文件 EXE 是否必须，还是可接受同目录资源文件夹。
6. 高德/百度接口是否继续使用当前非官方方式，还是改用正式 Key。
7. `AGENTS.md` 是否直接改成 Windows-only 项目说明。

---

## 15. 现有文件到目标项目的映射

| 现有文件 | 目标 |
|---|---|
| `src/main/services/adb/adbRunner.ts` | `TXZRemote.Infrastructure/Adb/AdbRunner.cs` |
| `src/main/services/app/appController.ts` | `TXZRemote.App/Services/AppSession.cs` + Core 服务 |
| `src/main/services/mirror/mirrorSession.ts` | `TXZRemote.Media/Scrcpy/ScrcpySession.cs` |
| `src/main/services/mirror/mirrorController.ts` | `TXZRemote.Media/Mirror/MirrorController.cs` |
| `src/main/services/virtualMic/*` | `TXZRemote.Media/VirtualMic/*` |
| `src/main/services/tts/*` | `TXZRemote.Infrastructure/Tts/*` + `Core/EdgeTtsToken.cs` |
| `src/main/services/location/*` | `TXZRemote.Infrastructure/Location/*` |
| `src/main/services/micMute/*` | `TXZRemote.Infrastructure/Device/MicMuteService.cs` |
| `src/main/services/files/fileService.ts` | `TXZRemote.Infrastructure/Files/FileService.cs` |
| `src/main/services/settings/settingsStore.ts` | `TXZRemote.Infrastructure/Settings/SettingsStore.cs` |
| `src/shared/model/*` | `TXZRemote.Core/*` |
| `src/renderer/src/pages/*` | `TXZRemote.App/Pages/*` |
| `src/renderer/src/components/*` | `TXZRemote.App/Controls/*` |
| `src/renderer/src/styles.css` | `TXZRemote.App/Styles/*` |
| `src/main/windowManager.ts` | `TXZRemote.App/Windows/*` + `TXZRemote.Platform/*` |

---

## 16. 结论

该迁移可行，且适合一次性建设最终形态。工程的关键不是页面数量，而是以下三件事：

1. 投屏 Media Foundation + D3D11 管线。
2. 真实设备会话的启动、选路、恢复和清理。
3. 十页 UI 的 XAML 规格还原。

建议按“Core 先稳定、Media 先打通、UI 最后铺开”的顺序推进。只要投屏管线和 DeviceHarness 先成立，其余工作都是可控的工程实现。
