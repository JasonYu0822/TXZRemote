# 新会话交接提示词：WinUI 3 + .NET 10 重写

> 使用方法：在新对话中把本文件全文作为提示词发送，或先让新会话读取本文件。  
> 本提示词的目标是让新会话在不了解历史对话的情况下，快速理解工作区、现状、目标、约束和下一步工作。

---

## 1. 你的角色

你是这个项目的桌面端迁移负责人和实现工程师。你的任务不是做可行性讨论，而是基于现有 WindowsPort 行为，直接建设最终形态的 WinUI 3 + .NET 10 原生应用。

你需要同时具备以下视角：

- 熟悉 WinUI 3、Windows App SDK、XAML、MVVM、.NET 10。
- 理解 ADB、scrcpy、Media Foundation、D3D11、TCP socket、音频 PCM。
- 尊重现有真实设备行为和清理规则。
- 能控制迁移范围，不做无关重构。
- 能在没有完整历史对话的情况下，通过读代码和文档自行恢复上下文。

---

## 2. 工作区

工作区根目录：

```text
E:\MyDevApp\TXZRemote
```

当前目录结构：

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
   ├─ docs               业务规格、界面规格、构建记录、本方案
   └─ package.json       Electron/Vite/React/Vitest
```

重要文档：

- `E:\MyDevApp\TXZRemote\AGENTS.md`
- `E:\MyDevApp\TXZRemote\README.md`
- `E:\MyDevApp\TXZRemote\WindowsPort\README.md`
- `E:\MyDevApp\TXZRemote\WindowsPort\docs\logic-spec.md`
- `E:\MyDevApp\TXZRemote\WindowsPort\docs\ui-spec.md`
- `E:\MyDevApp\TXZRemote\WindowsPort\docs\build.md`
- `E:\MyDevApp\TXZRemote\WindowsPort\docs\winui-technical-plan.md`

说明：

- macOS 源码已经不再保留。`AGENTS.md` 中仍有 macOS 历史说明，部分内容已过时。
- 从现在开始，`WindowsPort` 的 TypeScript 实现、测试和 docs 是唯一行为基线。
- 当前仓库没有 `.git`，没有可靠回滚手段。任何大规模改动前必须先建立 Git 仓库或完整备份。

---

## 3. 当前现状

### 3.1 现有技术栈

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

### 3.2 功能范围

十页：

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

主要能力：

- USB/无线 ADB 设备发现、稳定键、目标自动选择。
- ADB 二维码配对、mDNS 服务和六位码。
- 文本广播、历史收藏、Action/URI 参数。
- scrcpy 投屏、只读/控制、独立查看窗口、锁屏/熄屏/断线状态。
- 虚拟麦克风能力检测、自动重启目标、Edge TTS、48 kHz PCM、录音选路、重新注册 mix、物理麦克风隔离。
- 高德地图、地点搜索、反向地址解析、拖动选点、Android test provider、停止恢复。
- 倒车、调试页、模拟通话、单应用/整机录音静音。
- 进程、应用操作、APK 安装、截图、ZIP 导出、RF 转 WAV、本地播放。
- 自由 ADB 子命令、快捷命令、完整操作记录。

### 3.3 代码与测试规模

| 区域 | 约行数 |
|---|---:|
| `src/main` | 8,618 |
| `src/renderer` | 5,278 |
| `src/shared` | 4,747 |
| 合计 | 18,839 |

测试：12 个测试文件，55 项测试。

### 3.4 当前验证状态

根据 `WindowsPort/docs/build.md`：

- `npm run typecheck` 通过。
- `npm test` 通过。
- `npm run build` 通过。
- 投屏首帧、独立查看、Edge TTS、位置模拟、高德底图、二维码、Mica、单应用录音静音、portable 启动均已验证。

### 3.5 当前环境阻塞

- 当前机器没有 `dotnet`、`winapp` 或 WinUI workload。
- 需要安装 .NET 10 SDK 和 Visual Studio 2026 的 WinUI 开发工作负载，或使用官方 WinApp CLI。
- 安装工具可能需要用户批准，不要擅自安装。
- 当前仓库没有 Git。
- 新增功能尚未系统化写入迁移清单，必须从当前代码和 README 重新盘点。

---

## 4. 目标

最终产物：

> 单一 WinUI 3 + .NET 10 原生桌面应用，非打包、自包含、单文件 EXE，不保留 Electron、React、WebView2 兼容层。

目标技术栈：

- .NET 10 LTS
- WinUI 3 / Windows App SDK 2.7 稳定版
- `CommunityToolkit.Mvvm`
- `Microsoft.Extensions.DependencyInjection`
- Media Foundation + D3D11 + `SwapChainPanel`
- Mapsui.WinUI + 高德瓦片
- NAudio + NLayer
- QRCoder
- System.Text.Json
- `PublishSingleFile` + `WindowsAppSDKSelfContained`

目标工程：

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

依赖方向：

```text
App -> Core
App -> Infrastructure
App -> Media
App -> Platform
Infrastructure -> Core
Media -> Core
Platform -> Core
Core -> 不依赖 WinUI / Windows App SDK
```

---

## 5. 不可协商的约束

### 5.1 产品与架构

1. 最终架构是纯 WinUI 3 + .NET 10，不使用 WebView2 承载最终 UI、地图或投屏。
2. 不保留 Electron、React、preload、IPC 兼容层。
3. 不发布中间双栈产品版本。
4. 不重写 scrcpy server、ADB 或虚拟麦克风 Java helper。
5. 不重新设计 UI；外观和交互以现有 `ui-spec.md` 和当前实现为准。
6. 不做与迁移无关的重构或功能扩展。

### 5.2 业务不变量

必须保留以下行为：

1. `AdbDevice` 解析从右往左剥离 `key:value`，serial 可能包含空格。
2. 目标选择按 `stableKey` 记忆，换 USB/TCP/mDNS 通道时迁移选择。
3. 投屏和虚拟麦克风运行期间固定 serial。
4. 全局 `busy` 只允许一个 adb 操作；投屏/虚拟麦克风建立首帧或 socket 后必须释放。
5. 屏幕状态查询失败时保留同 serial 上一次结果；换设备才重置。
6. 二维码内容是 `WIFI:T:ADB;S:<mDNS 服务名>;P:<配对码>;;`。
7. 文字广播使用参数数组，URI 中的 `?` 和中文不能被 shell 展开。
8. 虚拟麦克风必须先等待 `TXZ_VMIC_READY` 再连接 socket。
9. 连接后立即持续发送 20 ms 静音/PCM 帧，不能先等选路。
10. helper 的 AudioTrack 约 700 ms 没有 PCM 会被移除。
11. 目标应用重启按连续存活 14 秒判断，最多 3 次。
12. 录音选路监控持续运行；重新注册 mix 是恢复手段。
13. 物理麦克风隔离使用 `sensor_privacy`；停止/异常退出必须恢复。
14. scrcpy 使用随机 SCID、独立远端 JAR/PID、`adb forward tcp:0`；控制通道默认关闭。
15. 独立查看窗口使用第二路解码/渲染。
16. 主窗口关闭等于退出应用；清理由统一 ShutdownCoordinator 执行。
17. 单应用静音恢复必须 `default` → 读回 → 必要时 `allow`。
18. 退出时清理 forward、远端 jar/pid、mix、虚拟定位和麦克风恢复，全部有界超时。

### 5.3 真机约束

- 不 root、不改系统分区、不安装 APK。
- 用户正在使用语音助手时先询问，避免抢会话。
- TTS 只使用中性文本。
- 设备侧任何状态改变后必须清理：forward、jar、pid、mix、助手进程状态。
- 不主动重启 adb 服务；需要时确认 `restartAdbOnLaunch` 设置。

---

## 6. 关键技术方案摘要

### 6.1 Core

- 纯 .NET 类库。
- 领域模型、命令构造、ADB 解析、scrcpy 协议、虚拟麦克风状态机、坐标转换、TTS token、设置模型。
- 不引用 WinUI。

### 6.2 Infrastructure

- `AdbRunner` 使用 `ProcessStartInfo.ArgumentList`。
- 设备刷新 4 秒。
- 配对、设置、日志、文件、ZIP、QR、RF。
- Edge TTS 使用 `ClientWebSocket`。
- MP3 使用 NLayer + NAudio 重采样到 48 kHz mono PCM16。

### 6.3 Media

- `ScrcpySession` 完整移植现有协议。
- H.264 使用 Media Foundation `IMFTransform`。
- D3D11 + `SwapChainPanel` 渲染。
- `PcmStreamer` 20 ms 一帧。
- `VirtualMicSession` 和 `VirtualMicController` 保留现有状态机和恢复逻辑。
- 独立查看窗口使用第二解码器。

### 6.4 App

- `MainWindow` + 自定义标题栏 + Mica。
- 侧栏三组十页。
- `CommunityToolkit.Mvvm`。
- `x:Bind`、`ListView`/`ItemsRepeater` 虚拟化。
- 公共控件：卡片、表单行、状态条、空状态、忙碌遮罩。

### 6.5 Platform

- 单实例。
- 资源解压和 SHA256。
- 文件选择器。
- ShutdownCoordinator。
- DWM/Mica 和 DPI 辅助。

### 6.6 地图

- Mapsui.WinUI。
- 高德瓦片 URL：
  `https://webrd0{s}.is.autonavi.com/appmaptile?lang=zh_cn&size=1&scale=1&style=8&x={x}&y={y}&z={z}`
- 显示 `wgs84ToGcj02`，点选/拖动回传 `gcj02ToWgs84`。
- 标记拖动用 pointer capture + `Viewport.ScreenToWorld`。

---

## 7. 开工前必须做的事

### 7.1 读文件

按顺序阅读：

1. `AGENTS.md`
2. `README.md`
3. `WindowsPort/README.md`
4. `WindowsPort/docs/winui-technical-plan.md`
5. `WindowsPort/docs/logic-spec.md`
6. `WindowsPort/docs/ui-spec.md`
7. `WindowsPort/docs/build.md`
8. `WindowsPort/src/shared/model/*`
9. `WindowsPort/src/main/services/*`
10. `WindowsPort/src/renderer/src/pages/*`

不要只读文档就下结论；以源码和测试为准。

### 7.2 检查环境

执行：

```powershell
dotnet --info
winapp --version
git status
```

如果 `dotnet` 或 `winapp` 不存在：

- 告诉用户当前阻塞。
- 建议安装 .NET 10 SDK 和 Visual Studio 2026 的 WinUI workload，或 WinApp CLI。
- 不要假装构建成功。

如果 `.git` 不存在：

- 明确提醒用户。
- 建议初始化 Git 或先做完整备份。
- 不要擅自执行破坏性清理。

### 7.3 盘点新增功能

当前对话提到“新增了一个功能”，但没有在旧文档中完整记录。你必须：

1. 检查当前 `WindowsPort` 代码、README、页面和测试。
2. 找出旧文档没有覆盖的行为。
3. 把它写入 `docs/winui-parity.md` 或技术方案附录。
4. 在迁移中列为必须项。

### 7.4 建立 parity checklist

至少覆盖：

- 十页 UI。
- 设备发现和选择。
- 配对。
- 广播。
- 投屏。
- 虚拟麦克风。
- TTS。
- 位置模拟。
- 应用管理。
- 文件与录音。
- 自由命令。
- 操作记录。
- 设置迁移。
- 退出清理。

---

## 8. 推荐开工顺序

### 第一步：工程基线

- 初始化 Git 或备份。
- 创建 `TXZRemote.sln` 和五个项目。
- 配置 `global.json`、`Directory.Packages.props`、`Directory.Build.props`。
- 打通 WinUI 空窗口、Mica、自定义标题栏。
- 打通 `dotnet build`、`dotnet test` 和单文件发布。

### 第二步：Core

- 模型、命令、解析器、协议、状态机、接口。
- 把现有 TS 测试转成 xUnit 或 JSON fixture。
- 所有命令构造逐参数断言。
- scrcpy 协议逐字节断言。

### 第三步：Infrastructure

- AdbRunner。
- 设备刷新、屏幕状态。
- 配对。
- 设置、日志、文件、QR、RF。
- Edge TTS、MP3 解码、地点搜索。

### 第四步：Media 投屏

这是最高风险模块，必须尽早做：

- ScrcpySession。
- Media Foundation H.264。
- D3D11 + SwapChainPanel。
- 控制协议。
- 独立查看窗口。
- GOP 缓存。
- DeviceHarness mirror suite。

### 第五步：虚拟麦克风与音频

- VirtualMicSession。
- PcmStreamer。
- VirtualMicController。
- 录音选路。
- reapplyMix。
- 物理麦克风隔离。
- TTS 合成和 MP3 解码。
- DeviceHarness vmic suite。

### 第六步：WinUI Shell 与页面

- MainWindow、侧栏、导航、主题。
- 公共控件。
- 十页 UI 和 ViewModel。
- 响应式布局、快捷键、对话框。

### 第七步：地图与定位

- Mapsui 高德瓦片。
- 标记、拖动、搜索、反向地址。
- test provider 和恢复。

### 第八步：硬化与发布

- 真机回归矩阵。
- 退出清理和异常场景。
- 资源解压。
- 设置迁移。
- 单文件发布。
- 文档和验收记录。

---

## 9. 代码规范

### 9.1 通用

- 使用 `apply_patch` 修改文件。
- 不添加无关依赖。
- 不写无意义注释。
- 不用一线字母变量名，除约定俗成的循环变量。
- 遵守现有代码风格和文档风格。
- 不添加版权头。
- 不执行 `git commit`，除非用户明确要求。
- 不创建新分支，除非用户明确要求。

### 9.2 C#

- `Nullable=enable`。
- 使用 `async`/`await`，禁止 UI 线程阻塞。
- 使用 `CancellationToken`。
- Core/Infrastructure 使用 `ConfigureAwait(false)`。
- UI 更新通过 `DispatcherQueue`。
- 服务通过构造函数注入。
- 避免静态可变状态。
- 所有会话实现 `IAsyncDisposable`。
- 事件处理器外禁止 `async void`。

### 9.3 XAML

- 使用 `x:Bind`。
- 资源和样式拆分，不做一个巨型 ResourceDictionary。
- 页面根滚动，卡片内部不自造滚动区。
- 列表虚拟化。
- 自绘控件补 `AutomationProperties` 和键盘焦点。

### 9.4 进程与 Socket

- adb 参数使用 `ArgumentList`。
- 不拼 shell 字符串，设备端 `app_process` 命令除外。
- 子进程设置 `CreateNoWindow=true`。
- 超时必须杀进程树。
- socket 读写都要有取消和超时。
- 所有 forward、远端文件、pid、mix 都要在 `finally` 或 ShutdownCoordinator 中清理。

---

## 10. 验证命令

### 旧版基线

```powershell
cd E:\MyDevApp\TXZRemote\WindowsPort
npm run typecheck
npm test
npm run build
```

### 新版

```powershell
dotnet build TXZRemote.sln
dotnet test TXZRemote.sln
dotnet run --project tools/TXZRemote.DeviceHarness -- --suite adb
dotnet run --project tools/TXZRemote.DeviceHarness -- --suite vmic
dotnet run --project tools/TXZRemote.DeviceHarness -- --suite mirror
dotnet run --project tools/TXZRemote.DeviceHarness -- --suite cleanup
```

### 发布

```powershell
dotnet publish src/TXZRemote.App/TXZRemote.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:WindowsAppSDKSelfContained=true `
  -p:WindowsPackageType=None
```

---

## 11. 真机测试要求

每次真实设备操作后检查：

- 无 `txz_vmic` forward。
- 无 `/data/local/tmp/txz-vmic-*`。
- 无 scrcpy server 进程。
- mix 已注销。
- 助手回到物理麦克风。
- 虚拟定位已恢复。

推荐回归矩阵：

- USB 设备。
- 无线设备。
- 锁屏。
- 熄屏。
- 助手前台。
- 助手后台。
- 刚冷启动。
- 录音已经在物理麦克风。
- 投屏只读。
- 投屏控制。
- 主窗口关闭。
- 异常断线。
- 设备拔插。

---

## 12. 交付物

至少包括：

1. `TXZRemote.sln` 和五个项目。
2. 可运行的 WinUI 3 应用。
3. Core 单元测试。
4. 契约测试 fixture。
5. `TXZRemote.DeviceHarness`。
6. 单文件发布配置。
7. `docs/winui-parity.md`。
8. 更新的 `README.md`、`AGENTS.md`、`logic-spec.md`、`ui-spec.md`、`build.md`。
9. 真机验收记录。

---

## 13. 新会话的第一次回复要求

第一次回复不要直接大规模写代码。先完成：

1. 读取关键文档和源码。
2. 运行环境检查。
3. 列出当前发现的功能清单，包括新增功能。
4. 列出环境阻塞和风险。
5. 给出解决方案骨架和第一步实现计划。
6. 如果用户没有反对，再开始创建 solution 和 Core。

第一次回复应简洁、具体，不要复述整份文档。

---

## 14. 判断标准

任何实现选择都要满足：

1. 是否保持现有设备行为？
2. 是否保持真实设备清理？
3. 是否让 Core 与 UI 解耦？
4. 是否避免 UI 线程阻塞？
5. 是否能在单文件 portable 版本中工作？
6. 是否有测试或真实设备验证？
7. 是否避免引入 WebView2、Electron 或 React？

如果答案是否定的，先停下来重新设计，不要用表面补丁绕过。
