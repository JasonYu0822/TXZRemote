# AGENTS.md — 同行者设备测试助手

写给在此仓库工作（或接手）的会话。`README.md` 是面向使用者的功能与设计说明；
本文件是**接手地图**：代码在哪、状态归谁、流程怎么走、哪些坑踩过、现在做到哪一步、
下一步先做什么。实现细节仍以源码为准。

> 仓库不在 git 管理下（没有 `.git`）：`git diff` 看不到改动，也没有回滚手段。
> 改高风险文件（`AppState.swift`、`VirtualMicController.swift`、`VirtualMicSession.swift`）
> 前先自己留副本或把改动控制在可手改回来的范围。

## 当前 WinUI 3 实现（优先）

最终产品是 WinUI 3 + .NET 10，源码在根目录 `src`、`tools`、`tests`。
`WindowsPort` 仍保存 Electron + React + TypeScript 实现，它是协议、命令、文案和
清理语义的行为基线，但不再是发布技术栈。下方 macOS 内容仅作历史背景。

- 构建：`dotnet build TXZRemote.sln -c Debug -p:Platform=x64`
- 测试：`dotnet test TXZRemote.sln`（先移除 PATH 中的其他 `adb`）
- 真机诊断：`dotnet run --project tools/TXZRemote.DeviceHarness -- --suite adb`
- 验收清单：`docs/winui-parity.md`
- 迁移基线：`WindowsPort/README.md`、`WindowsPort/docs/logic-spec.md`、
  `WindowsPort/docs/ui-spec.md`、`WindowsPort/docs/build.md`
- 当前基线备份：`E:\MyDevApp\TXZRemote-backups\20261124-winui-baseline`；仓库仍无 `.git`
- Core 不得引用 WinUI/Windows App SDK；UI 更新必须回到 `DispatcherQueue`
- 投屏用 scrcpy 5.0.1 + Media Foundation H.264 + D3D11 `SwapChainPanel`；主窗口和独立窗口各自持有解码器与 swap chain
- 虚拟麦克风和 scrcpy 会话必须使用独立远端 JAR/PID、`forward tcp:0`，停止时清理 forward、远端 PID/JAR 和本地进程
- 真实设备操作后检查 `txz_vmic` forward、`/data/local/tmp/txz-vmic-*`、scrcpy server、mix、物理麦克风和虚拟定位恢复
- 主窗口关闭等于退出；独立窗口关闭只释放第二路解码/渲染，不停止共享投屏
- 需要启动 WinUI GUI 或弹窗调试时，先征得用户同意；优先使用无窗口 harness 和测试

---

## 0. 现状快照（2026-11-13）

### 0.0 界面重置

- 已按 `界面重置计划书.md` 实施十页任务导航。最新页面名称与入口以 §2 和 README 为准；下文历史排障记录中的旧页面名对应这些新入口。
- 新增 `WorkspaceLayout.swift`，包含 `WorkspacePage`、`DetailGroup`、`FormField`、`AdaptivePair`、`AdaptiveRow`、`DeviceContext`。`WorkspacePage` 内部为 ScrollView，满足页面根滚动约束。`AdaptiveRow` 在宽度足够时把主字段与其操作排在同一行，宽度不足时按原顺序换行；现有字号、padding 和 spacing 数值保持不变。
- `DeviceToolsView` 现在只承载场景测试和录音限制，并提供供投屏页使用的 `RemoteKeysCard`。进程操作在 `ApplicationManagementView.swift`，文件与录音在 `FileToolsView.swift`。
- 连接管理承接原日志页的 `AdbSourceCard`。`AdbMode` 与 `MicMuteMode` 使用 `displayTitle` 呈现新名称，原始值继续用于 UserDefaults，不能改原始值导致旧设置失效。
- 连接与首次配对待在 `PairingView.topCard` 中合并为同一卡片：宽窗左右分区、窄窗上下排列，二维码区域横跨两栏下方，展开不打破上方对齐。地址与端口输入框不预填示例值；`pairingFieldsResetV1` 会一次性清除旧版本保存的连接信息，之后用户重新输入的值仍会持久化。UIReview 的 `qr` / `qr-narrow` 模式必须保留真实二维码渲染。
- 自有界面文案不使用中点分隔符和中文冒号；不能过滤命令、用户输入、设备输出或旧存储值来满足文案规则。
- 候选应用输出 `.build/redesign/同行者设备测试助手.app`。显示名称、应用包名和 DMG 使用“同行者设备测试助手”，内部可执行文件名仍为 `TXZRemote`，bundle identifier 保持 `com.local.txzremote`。原版备份在 `../txz-remote-backups/20261113-ui-reset-114510/`，含源码、应用和校验清单。
- `Tools/render-ui.sh` 使用独立 UIReview 程序与 fake ADB 渲染真实视图，输出 `.build/ui-review/screenshots`，覆盖十个页面的明暗、窄窗、紧凑、展开、空状态、失败状态，以及独立窗口空闲、窄尺寸和断开状态。不执行主应用 bootstrap、不连接真机、不合成鼠标键盘事件。具体限制见 README。
- 构建、逻辑与界面检查结果见 `界面重置验收记录.md`。未完成的真机项不能用离线截图代替。

### 0.1 产品一句话

原生 macOS（SwiftUI + AppKit，非沙盒）的 Android 调试工具：通过 adb 管理设备、
下发语音指令、投屏、注入虚拟麦克风音频、做设备工具与虚拟定位。

### 0.2 当前构建与安装

- 源码：`/Users/jason/Developer/txz-remote`；应用：`~/Applications/同行者设备测试助手.app`
- 单 SwiftPM package，macOS 14+，`swift-tools-version: 6.0`，但 target 显式
  `.swiftLanguageMode(.v5)`：Swift 6 严格并发没有开，别按 v6 规则改写现有代码。
- 当前安装包已包含：虚拟麦克风 `TXZ_VMIC_READY` 等待修复、start() 自动重启目标应用、
  录音选路监控/重新选路、Edge 在线神经语音 TTS（免 API Key，需联网）。

### 0.3 测试设备

| 项 | 值 |
|---|---|
| serial | `3472f436e96c9d59b3fe6a6a832a5214`（USB） |
| 系统 | Android 13 / SDK 33 / userdebug / UNISOC uis7870sc |
| adb shell | uid 2000（`com.android.shell`，不是 root） |
| 目标应用 | `com.txzing.voiceassistant`，uid `10126` |
| 启动 Activity | `com.txzing.assistant.core.console.ui.ConsoleActivity` |
| 时钟 | 2026-11-10 20:22 核对时与 Mac 逐秒一致（Asia/Shanghai）；设备时间可被手动修改，测前重新核对 |

### 0.4 已验证（真机）

- 虚拟麦克风脚本路径（`Tools/virtual-mic/inject-tts.py`）：注册 mix → 持续静音 →
  重启助手 → 确认 `AUDIO_DEVICE_IN_REMOTE_SUBMIX` → 注入 TTS，唤醒与 ASR 均成功；
  这一路径在早上与晚上各成功一次。
- 虚拟麦克风应用内路径（`VirtualMicController.start()`）：修复 READY 竞态后，
  `start` 自动重启助手并进入 `.streaming`；录音从第一次轮询起就是
  「录音已走虚拟麦克风」；注入「你好小踢」被 KWS 以 `+11.25` 置信度识别，紧接着
  ASR 正确识别「深圳的天气怎么样」并返回天气答复；两句共 3.06 秒 PCM。
- 录音选路恢复：运行中重新注册 mix，可在约 2 秒内把已经打开的 `AudioRecord`
  从 `BUILTIN_MIC` 拉到 `REMOTE_SUBMIX`。
- 虚拟麦克风停止后设备无残留：无 `txz_vmic` forward、无 `/data/local/tmp/txz-vmic-*`，
  助手回到物理麦克风。
- `swift build` 通过；`./Tools/check-logic.sh` 205 PASS / 0 FAIL。
- PCMStreamer 写失败回调：用关闭对端 socket 的单测触发 `onFailure`，确认只上报一次；
  会话会停止并让 controller 进入 `failed`。

### 0.5 已实现、但真机联调暂停

- 语音助手实时日志的用户界面已按产品要求暂时移除；后端
  `AssistantLogMonitor` 和现有本地解析测试保留，当前应用没有运行时入口，见 §8。
- 虚拟麦克风「仅接收注入音频」（`sensor_privacy` 屏蔽物理麦克风）已实现并编译通过，
  但还没有真机验证 `sensor_privacy` 会不会同时静音 `REMOTE_SUBMIX` 注入通路。

### 0.6 真机操作约束

- 允许主动做真机测试，但**用户正在使用语音助手时先问**，避免抢会话导致测试失败。
- 不 root、不改系统分区、不装 APK；TTS 只用中性文本。
- 设备侧任何会改变状态的操作（force-stop / am start / 注册 mix / 广播）做完后清理干净：
  forward、远端 jar/pid、mix、助手进程状态。
- 不主动重启 adb 服务；需要时确认 `restartAdbOnLaunch` 设置。

---

## 1. 架构总览

### 1.1 文件职责

| 文件 | 职责 |
|---|---|
| `TXZRemoteApp.swift` | `@main`、窗口/菜单、`@StateObject` 注入、退出清理、主窗口关闭守卫 |
| `AppState.swift` | 设备/目标/配对/adb 设置/语音下发/麦克风静音/虚拟定位/自由指令/日志/`busy`/会话保护 |
| `AppState+DeviceTools.swift` | 快捷操作、远程按键、模拟通话、进程、截图/导出、RF 解码、语音历史落盘 |
| `UIState.swift` | 分页、指引折叠、进程过滤、调用输入、命令展开、复制反馈、日志历史展开 |
| `Adb.swift` | adb 路径探测、`run`/`runData`、超时与 SIGTERM→SIGKILL、命令渲染 |
| `AdbDevice.swift` | `adb devices -l` 解析、稳定键、`LogEntry`/`LogLevel` |
| `QRCode.swift` | `ADBQRPayload`、CoreImage 二维码渲染 |
| `DeviceToolkit.swift` | TXZ 快捷命令、按键、模拟通话、`AndroidProcess`、`VoiceHistoryEntry` |
| `MockLocation.swift` | 定位 provider/坐标/命令/输出解析等纯模型 |
| `RFRecord.swift` | RF 容器、protobuf、DES 解密、WAV |
| `ScreenMirror.swift` | scrcpy 5.0.1 协议常量、H.264 头、输入编码、坐标映射 |
| `ScrcpySession.swift` | 设备端 server 启动、socket、forward、握手与清理 |
| `MirrorVideoRenderer.swift` | VideoToolbox 解码与 `AVSampleBufferDisplayLayer` 输出 |
| `ScreenMirrorController.swift` | 投屏状态机、双 renderer、鼠标键盘转发、停止/退出 |
| `VirtualMicModel.swift` | 能力解析、`dumpsys media.audio_policy` 录音条目解析 |
| `VirtualMicTTS.swift` | Edge 在线神经语音 → 48 kHz PCM16、首尾静音 |
| `EdgeTTSClient.swift` | Edge Read Aloud WebSocket、中文音色目录、MP3 解码 |
| `EdgeTTSToken.swift` | Edge `Sec-MS-GEC` v2 令牌生成（对齐 edge-tts 7.3.1） |
| `VirtualMicSession.swift` | 设备端 helper 生命周期、forward、PCMStreamer、选路查询 |
| `VirtualMicController.swift` | 虚拟麦克风状态机、自动重启目标、选路监控、重新注册 mix |
| `AssistantLogMonitor.swift` | 语音助手 logcat 抓取、会话切分、历史落盘；当前仅供本地测试/后续恢复 |
| `Views/*` | 十个任务页、独立查看窗口、卡片/配色/视口与响应式布局 |

### 1.2 状态归属（重要）

- `AppState`：所有“设备/操作”状态。包括 `devices`、`selectedSerial`、`selectedStableKey`、
  `deviceScreenState`、`screenMirrorActive/serial`、`virtualMicActive/serial`、`busy`、
  `log`、`voiceText`/`broadcastAction`/`uriTemplate`/`voiceHistory`、
  `micMute*`、`mockLocation*`、`processes`、`freeCommand`。
- `UIState`：纯界面状态（分页、折叠、过滤、展开、复制反馈）。**所有界面状态都不用
  `@State`**：本机只有 Command Line Tools，缺 SwiftUIMacros，`@State` 展开不了。
  用 `@MainActor` ObservableObject + `@StateObject`/`@ObservedObject`/`@EnvironmentObject`。
- `ScreenMirrorController` / `VirtualMicController`：各自子系统的状态机，独立
  `ObservableObject`，在 `TXZRemoteApp` 里 `@StateObject` 创建并注入。
- `AssistantLogMonitor` 目前不在应用运行时创建；不要恢复日志 UI 时另造第二份解析器。

### 1.3 并发模型

- 所有 UI/状态类都是 `@MainActor`。
- `Adb.run`/`runData` 用 continuation 把阻塞的 `Process` 放到全局队列，超时先
  `terminate()`，1 秒后 `SIGKILL`；stdin 接 `nullDevice`，防止 `am`/`settings` 等挂死。
- 长任务（推包、安装、pull、导出）用 `AppState.perform` 或显式 `acquireBusy()`；
  `busy` 是全局 adb 操作锁，同一时刻只允许一个。
- 投屏/虚拟麦克风建立首帧或 socket 后必须释放 `busy`，否则普通命令被整段会话阻塞。
- 后台回调（socket/pipe）通过 `Task { @MainActor in … }` 回主线程；共享的可变状态
  必须加锁或用串行队列。

### 1.4 三条主数据流

1. **文字下发**：`BroadcastView` → `AppState.sendBroadcast()` →
   `am broadcast -a <action> -d <uri>` → 助手处理；成功进语音历史。
2. **虚拟麦克风音频**：`VirtualMicView` → `VirtualMicController.speak()` →
   `EdgeTTSClient`（Edge 在线神经语音，24 kHz MP3）→ 48k PCM16 →
   `VirtualMicSession.enqueue` → `PCMStreamer` 20 ms 帧 → `adb forward` → 设备端
   `AudioTrack` → 目标 UID 的 `AudioRecord` 从 `AUDIO_DEVICE_IN_REMOTE_SUBMIX` 读到。
3. **投屏视频**：`ScreenMirrorController.start()` → `ScrcpySession` 推 server、
   `localabstract:scrcpy_<scid>`、视频/控制 socket → H.264 拆包 → 主/监控两路 renderer。

---

## 2. 页面与功能地图

| 页面（`UIState.Section`） | 主要 View | 功能 |
|---|---|---|
| 文字指令 | `BroadcastView` | 文本广播、历史收藏、折叠参数、命令与 URI 预览 |
| 语音注入 | `VirtualMicView` | 目标、检测、启停、TTS、选路、隔离与恢复 |
| 设备画面 | `ScreenMirrorView` + `ScreenMirrorMonitorView` | 投屏、独立查看、键鼠控制、画面状态、全部远程按键 |
| 连接管理 | `PairingView` + `AdbSourceCard` | 连接优先、配对、QR、ADB 来源、服务、六步指引 |
| 位置模拟 | `WorkspacePage` + `VirtualLocationCard` | 地图、坐标、Provider、精度、启停更新与恢复 |
| 场景测试 | `DeviceToolsView` + `MicMuteCard` | 倒车与调试页、通话事件、录音限制 |
| 应用管理 | `ApplicationManagementView` | 进程筛选与刷新、应用操作、APK 安装 |
| 文件与录音 | `FileToolsView` | 截图、采集开关、ZIP 导出、RF 转 WAV、播放、录音清理 |
| ADB 命令 | `CommandView` | 自由子命令、预览、六个快捷命令 |
| 操作记录 | `CommandView` 内 `LogView` | 完整调用明细、倒序记录、导出与清空 |

侧栏：设备列表每 4 秒刷新；点击设备即选目标；底部固定「当前设备」；
另有投屏状态、设备昵称（铅笔）、复制 serial。菜单快捷键：⌘R 刷新、⌘K 无线连接、
⇧⌘↩ 发送；投屏监控窗口 ⇧⌘M。

---

## 3. 设备、目标与连接

### 3.1 设备发现

- 无线调试靠 mDNS：**adb 服务已在跑时不会重新发现设备**，必须
  `kill-server` + `start-server`（约 5 秒后出现）。应用默认在 `bootstrap()` 先重启一次
  服务再刷新（`restartAdbOnLaunch`，可在「日志」页关掉）。设备列表刷不出来时先查这条。
- `AdbDevice.parse` 必须从右往左剥离 `key:value` 长字段，最后一个 token 才是状态：
  serial 可能带空格（mDNS 去重成 `adb-xxx (2)._adb-tls-connect._tcp`），
  **不要按第一个空格切**，否则会被判成离线。
- 目标选择：当前目标仍在线就保留；断开/离线/消失、或从无设备变成有设备时，
  `autoSelectIfNeeded` 自动选第一台可用设备。自动/手动都写同一个 `selectedSerial`。
- 选择按 `AdbDevice.stableKey`（`device|model`，都缺才 `serial:`）记忆；换通道
  （TCP serial = `IP:端口`，mDNS 实例名会变）时把选择迁移到同一台设备。
- 投屏/虚拟麦克风运行期间目标被会话固定，设备列表顺序变化不会改发目标。

### 3.2 屏幕状态

`refreshDevices` 每 4 秒顺带跑一次只读 `adb -s <serial> shell dumpsys window`
（超时 5 秒），不占 `busy`，可与投屏并行。解析 `KeyguardServiceDelegate.showing`
/`mDreamingLockscreen`/`mIsScreenOn` 等；锁屏优先于熄屏。查询偶发失败时保留同一
serial 的上一次结果，换设备才重置为 `unknown`，否则画面会在「锁屏/未知」间抖动。

### 3.3 adb 来源

界面自定义路径（UserDefaults）→ `ADB_PATH` → 应用内置 `Contents/Resources/bin/adb` →
Homebrew/Android SDK 常见路径 → `PATH`。每次重新计算、不缓存。切换会刷新设备列表。
`Adb.run` 默认 15 秒超时；截图必须用 `Adb.runData`/`exec-out screencap -p` 保留 PNG 字节。

### 3.4 扫码配对

二维码内容是 `WIFI:T:ADB;S:<mDNS 服务名>;P:<配对码>;;`（不是 IP/端口，也不是 Wi-Fi
密码）。流程：生成 QR → 设备系统相机扫码 → 设备广播 `_adb-tls-pairing._tcp` →
电脑轮询 `adb mdns services` 得到 `IP:端口` → `adb pair` → 等
`_adb-tls-connect._tcp` 自动 `adb connect`。连接阶段只接受与配对地址同 IP 的服务。

---

## 4. 语音下发（文字通道）

- 输入 `AppState.voiceText`；URI 模板 `txznet://com.txznet.txz/comm.asr.startWithRawText`，
  Action `com.txznet.txz.invoke`，可附加参数。
- 预览和实际执行共用 `broadcastArgs`（含 `-s <target>`），参数以数组交给 `Process`，
  URI 里的 `?`、中文不会被 shell 展开。
- 成功后 `recordVoiceUse` 写 `voiceHistory`（UserDefaults，最多 50 条，收藏不受限）；
  同一文本累计次数。快捷键/菜单里的“发送当前语音指令”也走同一个
  `sendBroadcast()`，不要另写一套。
- 静音期间 `canSendBroadcast` 为 false；投屏/虚拟麦克风运行时的目标固定规则同样适用。

---

## 5. 虚拟麦克风（重点）

### 5.1 能力检测（`VirtualMicController.detect` + `VirtualMicCapabilityParser`）

逐项读取：`ro.build.version.sdk`、`ro.build.version.release`、`dumpsys package
com.android.shell`（`MODIFY_AUDIO_ROUTING: granted=true`）、`dumpsys media.audio_policy`
/ `audio.r_submix.default.so`（存在 submix）、`dumpsys package <pkg>`（已安装 + `userId=`）、
`id`（shell uid）。`canInject` 要求 SDK ≥ 33、shell 有路由权限、有 r_submix、
目标已安装且 UID > 0。缺哪项，`failureReason` 就说哪项。
`pm check-permission` 的 “granted” 作为 `dumpsys` 的兜底判断。

### 5.2 设备端 helper（`Tools/virtual-mic/src/.../Server.java`）

- 普通 `app_process` Java 程序，不是 APK，不需要 root；以 `com.android.shell`
  （uid 2000）运行，借用它的 `MODIFY_AUDIO_ROUTING`。
- 反射构造 `AudioMixingRule` + `AudioMix`：`MIX_ROLE_INJECTOR`，
  `RULE_MATCH_UID = targetUid`，`ROUTE_FLAG_LOOP_BACK`；Android 13 之前没有
  `setTargetMixRole` 时退化为 capture-preset 规则（但 <13 的 shell 通常没权限）。
- `AudioPolicy.createAudioTrackSource()` 建 `AudioTrack`（48 kHz / mono / PCM16），
  `play()` 后打印 `TXZ_VMIC_READY`，再建 `LocalServerSocket` 等主机连接。
- 协议极简：连接后主机持续写 little-endian PCM16；helper 每次读 1920 字节
  （20 ms）写进 track。没有长度头、没有控制帧；断开 EOF 即退出。
- 退出时 `track.stop/release` → `unregisterAudioPolicy` → 关 socket；binder 死亡
  也会触发注销，所以主机侧要负责把 forward/jar/pid 清干净。
- `Workarounds.prepareContext()` 伪造 `com.android.shell` 的 Application/
  AttributionSource，兼容 Android 16 对 attribution 包名的检查。
- 重新生成 jar：`ANDROID_JAR=... R8_JAR=... ./Tools/virtual-mic/build.sh`；
  预编译 jar 已入库，`build-app.sh` 会把它放进 `.app/Contents/Resources/`。
  修改 `Server.java` 后必须重新生成 jar，否则应用跑的还是旧 helper。

### 5.3 应用内状态机（`VirtualMicController`）

`Phase`：`idle` / `checking` / `ready` / `starting` / `streaming` / `stopping` /
`failed(message)`。`canStart` 要求 `ready`、能力属于当前 serial、目标/整机麦克风未静音；
`canSpeak` 要求 `streaming`、session 存在、不在合成中、未静音；`canReapplyMix` 要求
`streaming` 且没有正在重新注册。

启动时序（`start()`）：

```text
1. 校验 canStart / serial / UID / jar / 麦克风静音
2. acquireBusy()；phase=.starting；setVirtualMicActive(true, serial) 固定目标
3. detached Task 里 session.start():
   push jar → adb forward tcp:0 → app_process → 等 TXZ_VMIC_READY → connect →
   PCMStreamer.start()（立即开始 20 ms 静音帧）
4. 释放 busy；若 startToken 未变，进入“自动重启目标应用”
5. restartTargetUntilStable: force-stop → 1s → resolve-activity → am start →
   每 2s 查 ps，进程连续存活 14s 才算成功；最多 3 次
6. phase=.streaming；启动每 3s 的录音选路轮询（首次 1s）
```

`speak(text)`：`EdgeTTSClient` 在线合成（24 kHz MP3）→ `AVAudioConverter` 转 48k mono →
`VirtualMicPad.wrap`（120 ms 前静音 + 300 ms 后静音）→ `session.enqueue`。
合成在独立 Task 里，UI 用 `isSynthesizing` 显示“正在合成”。合成失败会清标志并报错。
合成依赖网络与 Edge 的 `Sec-MS-GEC` 令牌；令牌算法失效会 403，需要更新
`EdgeTTSToken.swift`（当前对齐 edge-tts 7.3.1 / Chrome 143）。

`stop()`：停止选路监控 → `session.stop()`（关 socket、终止 adb shell/helper、
`forward --remove`、kill 远端 PID、删 jar/pid）→ `setVirtualMicActive(false)` → idle。
应用退出时 `stopForTermination` 走同一条清理路径。

`PCMStreamer` 每 20 ms 写一次 socket；写失败会回调 `onFailure`（只上报一次），
`VirtualMicSession` 随即 `stop()` 并触发 `onTerminated`，`VirtualMicController` 进入
`failed(message)`，不再出现“界面还在 streaming、实际已经没声”的静默状态。

「仅接收注入音频」开关（`isolateDeviceMicrophone`）：`start()` 在 mix 就绪后、
重启目标应用前执行 `cmd sensor_privacy enable 0 microphone`；停止/退出时恢复。
屏蔽失败会让本次 start 失败，不会假装已经隔离；恢复失败会保留待恢复 serial，
界面提供「恢复物理麦克风」按钮，应用下次启动/打开虚拟麦克风页时也会补恢复。

### 5.4 录音选路监控与恢复（`recordRouting` / `reapplyMix`）

`VirtualMicSession.recordRouting()` 跑一次 `dumpsys media.audio_policy`，用
`VirtualMicRoutingParser` 解析 `Inputs (` 到 `Total Effects` 之间的段：
每个输入块以带 `; 0x` 的 `Port ID` 开头，`Devices:` 行归属该块，客户端行按
`Session ID: …; uid <target>; State: …` 提取。状态优先级：
active submix > active physical > inactive submix > 任意记录 > 无记录。
界面文案由 `VirtualMicRoutingState.text` 统一生成。

- 正常情况下，`start()` 重启助手后第一次轮询就是「录音已走虚拟麦克风」。
- 如果显示「录音在物理麦克风上」：按钮「重新选路（重新注册注入）」会停掉旧 session
  再跑一次完整 `session.start()`。实测 APM 会在约 2 秒内重新评估已打开的
  `AudioRecord`，把它拉回 submix，不需要重启助手。重新注册期间 PCM 会短暂中断。
- 设备端 `AudioRecord` 在 mix 变化时会出现
  `restoreRecord_l: dead IAudioRecord, creating a new one from obtainBuffer()`：
  client 会重建 record，落点可能短暂回到 `BUILTIN_MIC`，所以选路监控要持续跑，
  不要只看一次。

### 5.5 必须记住的硬规则

- **helper 的 AudioTrack 约 0.7 秒收不到 PCM 就会被 AudioFlinger 按 buffer timeout
  移除**，submix 输出停止，`AUDIO_DEVICE_IN_REMOTE_SUBMIX` 输入断开，目标应用立刻
  回退物理麦克风。`PCMStreamer` 从连上 socket 起必须持续送静音；绝不能“先等选路、
  再连接主机”。
- **`adb forward` 的本地监听会先接受 TCP 连接**，此时设备端 `LocalServerSocket`
  可能还没建好。`connect()` 成功不代表 helper 就绪；随后写 PCM 会静默失败，
  AudioTrack 0.7 秒后被移除，重启后的录音仍回退物理麦。`VirtualMicSession.start()`
  必须先等 `TXZ_VMIC_READY`（`waitForHelperReady`）再连接——这是 2026-11-10 修复的
  真实 bug，不要为了省等待删掉。测试脚本也是这个顺序。
- **目标应用冷启动会随机崩在 `libasrgvc.so InitVocabCompiler`**（SIGSEGV，约 10 秒），
  与注入无关；所以重启按“进程稳定存活 14 秒”判断并重试 3 次。不要用 `monkey`
  等 idle（冷启动慢时会卡住）。
- **重新注册 mix 是运行中回退物理麦的恢复手段**；它比“先断开 mix 再重启应用”可靠：
  mix 输入一旦断开，新录音仍会回退物理麦。注册时机很重要——要在目标应用打开录音
  之前（应用内路径的重启顺序就是为此）。
- TTS 走 Microsoft Edge 在线神经语音（免 API Key）；发送不经过 Mac 扬声器，但
  「试听」会用 `AVAudioPlayer` 本地播放。网络/令牌失败会让 `speak` 直接报错，不会
  静默回退系统语音。合成通常 1–2 秒，`isSynthesizing` 期间再次发送会被 `canSpeak` 拒绝。
- 设备端不要留残留：mix、`txz_vmic_*` forward、`/data/local/tmp/txz-vmic-*.jar/.pid`
  都要清掉。停止/退出路径里的等待必须有界（见 §11）。

### 5.6 当前局限与风险（下一步要处理的）

1. **每次 start 都强制重启目标应用**，中断用户正在进行的语音会话，冷启动还要等
   14 秒以上。是否提供“不重启/仅在录音已在物理麦时重启”的模式，是下一步的
   产品决策。当前默认始终重启，因为这是实测最可靠、脚本同款的路径。
2. **「仅接收注入音频」尚未真机验证**：`sensor_privacy` 是否只静音物理输入、不会
   连带静音 `REMOTE_SUBMIX` 注入通路，还没有在 UNISOC 这台车上确认。验证方法：
   开启开关后注入「你好小踢」，KWS/ASR 仍应识别；同时环境声不应再触发唤醒。
   如果 ROM 把 submix 一起静音，需要换方案（厂商接口 / HAL / 物理断开 mic）。
3. **选路不会自动恢复**：显示物理麦后要用户点「重新选路」。可考虑连续 N 次检测到
   physical 后自动 `reapplyMix`（带冷却，避免抖动）。
4. **READY 与 LocalServerSocket 之间仍有极小竞态**：helper 先打印 READY 再建
   socket。更稳的做法是 helper 在 `LocalServerSocket` 创建后再打印
   `TXZ_VMIC_LISTENING`，应用等这一行再连接；需要改 `Server.java` + 重新生成 jar。
5. **TTS 是单句单任务（Edge 在线合成）**：长文本、多句、取消/打断、语速/音调都
   还没有；合成慢时按钮只是置灰。依赖网络与 Edge 的非公开令牌，服务升级可能 403；
   可做句子切分队列、进度显示、取消。
6. **目标应用选择只有文本框**（无应用列表选择器）；`targetPackage` 改变会清空能力。
7. **无 helper 版本/校验**：jar 是随包的静态资源，helper 不打印版本；排障时只能看
   `TXZ_VMIC_READY`。可加版本行并在启动时核对。
8. **没有针对 Session/进程的自动化测试**：`check-logic.sh` 只覆盖纯函数；真机验证
   靠脚本和 harness（§9.3）。
9. **Android 12 及以下、root 方案 B 未实现**：当前只支持 Android 13+ 免 root。

### 5.7 建议的下一步顺序（未排期）

1. 真机验证「仅接收注入音频」：开关开启后注入仍能被 KWS/ASR 识别，环境声不再触发；
   同时确认停止/异常退出都能恢复物理麦克风。
2. 真机回归 `start()` + `reapplyMix`，覆盖：助手已在前台/后台、锁屏、刚冷启动、
   录音已经在物理麦、手机/车机重启后。
3. 选路自动恢复（可配置）与更清晰的诊断（显示 helper PID/forward/已发送帧数）。
4. 讨论并实现“是否重启目标应用”的策略（默认重启 + 可选跳过；跳过时先检测选路）。
5. 给 helper 加 `TXZ_VMIC_LISTENING` 握手（要重新生成 jar）。
6. TTS 队列/长文本/取消。
7. 语音助手实时日志的 UI 已暂时移除；恢复前先重新评估体验，再决定是否继续联调。

---

## 6. 屏幕投屏

- 官方 `scrcpy-server 5.0.1`，视频固定 H.264，音频关闭；`ScrcpyProtocol.serverVersion`
  必须与内置 server 和协议解析一起升级，scrcpy 线协议不保证跨版本兼容。
- 每次会话随机 31 位 SCID，远端 JAR/PID 路径和 `adb forward tcp:0` 按会话隔离；
  不要改成共享固定端口/固定 JAR，否则残留会话会互相覆盖。
- 推包、forward、server 启动和握手阶段占用 `AppState.busy`；首帧通道建立后必须释放，
  否则语音下发、截图等会被整段会话阻塞。
- 默认 `control=false`，只建视频 socket；用户打开控制开关才建第二个 control socket。
  UserDefaults `screenMirrorControlEnabled` 默认必须 false。切换控制模式会重启会话。
- 独立监控窗口使用第二路 `monitorRenderer`，同一批 H.264 packet 同时送两路；
  不要把两个 NSView 挂到同一个 `AVSampleBufferDisplayLayer`。
- 断线画面直接替换 `MirrorPreviewView`（AppKit 层会压住同层 SwiftUI）；先用
  `MirrorVideoRenderer.snapshotDisplayedFrame()` 抓最后一帧并模糊，从未收到画面时
  显示纯黑。视口宽高比只能挂在 `MirrorViewport` 上（`Color.black` + `.overlay`），
  挂在占位文案/预览视图上会失效。
- 设备画面状态由 `AppState.deviceScreenState` + `MirrorViewport` overlay 决定，
  两个投屏视图保持一致。
- 关闭主窗口 = 退出应用：`MainWindowCloseGuard` 只接管 `windowShouldClose`，
  投屏/监控窗口存在时先弹 sheet；不要在 `windowShouldClose`/`windowWillClose` 里
  直接 `NSApp.terminate`（会卡住主队列，`.terminateLater` 清理拿不到主线程，
  进程留在后台）。真正的清理只在 `applicationShouldTerminate`。
- 主窗口守卫从 `AppDelegate.current` 取（`@NSApplicationDelegateAdaptor` 会把实例
  包在 SwiftUI 内部 delegate 后面，`NSApp.delegate as? AppDelegate` 恒为 nil）；
  守卫由 AppDelegate 强引用，`NSWindow.delegate` 是 weak。
- 投屏期间 `screenMirrorActive` 会挡 kill-server、disconnect-all、切换 adb 来源、
  切换目标设备和自由指令里的破坏性命令；保护不能只做在按钮层。
- H.264 12 字节头：最高位 session、其次 config、再次 key frame；config packet 只更新
  SPS/PPS；`AVSampleBufferDisplayLayer` 用 4 字节 AVCC 长度前缀，非关键帧标
  `.notSync`，等关键帧再恢复解码。输入协议 big-endian：触摸 32、滚动 21、键盘 14、
  文本 1+4+UTF-8；改协议先跑 `check-logic.sh` 的投屏段。

---

## 7. 设备工具

- **虚拟定位**：macOS MapKit 搜索/点选/拖动；Android 12+ test provider；记录操作前
  定位总开关与 `android:mock_location` AppOps，停止/退出时恢复；记录按 `stableKey`
  保存。退出清理有独立 deadline，失败保留记录并提供「重试清理」。
- **麦克风静音**：单应用 `cmd appops set --user 0 --uid <pkg> RECORD_AUDIO ignore`
  （保留权限但收到静音数据）；整机 `cmd sensor_privacy enable 0 microphone`。
  解除单应用静音必须 `default` → 读回 → 仍是 `ignore/deny` 才 `allow`（HyperOS
  的 `default` 会落回 `ignore`）；只有读回确认恢复才清本机记录。整机静音没有查询
  子命令，只能恢复本机记录并提供「强制解除」。
- **TXZ 快捷操作**：倒车、调试页、语音日志、保存录音、云知声日志、清空录音（会确认）。
- **远程按键**：BACK/HOME/POWER/音量/MENU/SEARCH/方向/媒体键。
- **模拟通话**：`am broadcast` 发来电/去电/接听/空闲 JSON（UTF-8 百分号编码）。
- **进程与应用**：`ps` 列表、过滤、Kill/force-stop/clear/uninstall/APK 安装；
  `ps` 里的 `:service` 子进程必须用 `AndroidProcess.applicationPackage` 操作。
- **截图/导出**：`exec-out screencap -p` 存 PNG；日志/录音 pull 到临时目录后
  `/usr/bin/ditto` 打包 zip（参数数组，不经 shell）。
- **RF 解码**：密钥 = `uid + crc + 用户密钥` 的 MD5 小写十六进制；Java
  `DESKeySpec` 只取前 8 个 ASCII 字节（不是 digest 前 8 字节）；输出 WAV。

---

## 8. 语音助手实时日志（UI 暂时移除）

- 产品要求暂时移除用户可见的日志功能：两个发送页不再有「查看实时日志」开关、
  实时日志卡片或历史卡片，也不在 `sendBroadcast()` / `speak()` 时自动启动 logcat。
- `AssistantLogMonitor.swift` 保留为后端实现，`Tools/LogicChecks` 里的
  `AssistantLogParser` 测试继续保留；当前没有新增测试脚本。
- 原先的 `Views/AssistantLogViews.swift` 已删除。恢复功能时先重新评估体验方案，
  再决定是否重新接入 UI；不要在未确认体验前直接恢复旧卡片。
- 日志会话切分、历史落盘和离线回放逻辑仍以后端源码和测试为准；当前应用运行时不启动。

---

## 9. 构建、测试与调试

### 9.1 常用命令

```bash
swift build                   # debug 编译
./Tools/check-logic.sh        # 无 GUI 逻辑回归（205 项：地址/URI/目标/命令/工具/投屏/RF/虚拟麦克风/日志解析）
swift run                     # 直接跑 GUI（无 Info.plist，AppDelegate 会提升激活策略，预期行为）
./build-app.sh                # release + 图标 + .app + ad-hoc 签名 → ~/Applications
./build-app.sh /Applications  # 装到指定目录
ANDROID_JAR=/path/android.jar R8_JAR=/path/r8.jar ./Tools/virtual-mic/build.sh  # 重建 txz-vmic.jar
./build-dmg.sh                # 内部先 build-app.sh，生成 .build/TXZRemote.dmg 并复制到桌面
```

- `build-app.sh` 会**覆盖** `~/Applications/同行者设备测试助手.app`；`build-dmg.sh` 还会写桌面。
  只验证编译用 `swift build`，别顺手跑构建脚本。
- `build-app.sh` 从 Homebrew Caskroom / Android SDK 找 platform-tools 打进 `.app`；
  找不到只警告并回退系统 adb。`scrcpy-server`、`scrcpy-LICENSE.txt`、`txz-vmic.jar`
  任一缺失都会直接失败——不要改成静默跳过。
- 只依赖 macOS 自带工具：`codesign`、`iconutil`、`hdiutil`、`xattr`。
- 应用 ad-hoc 签名、未公证；别的机器首次打开需右键「打开」。

### 9.2 界面自检

```bash
swift Tools/uiact.swift dump                 # 只读：打印 AX 树
swift Tools/uiact.swift press <页面名>       # 合成鼠标事件，默认拒绝
swift Tools/uiact.swift set <子串> <值>      # 合成键盘事件，默认拒绝
./Tools/shot.sh <页面名> /tmp/a.png          # 切页后只截应用窗口
swift Tools/uiact_wid.swift                  # 打印主窗口 id
```

- `press` / `set` / `set-index` / `shot.sh` 会抢走用户鼠标和焦点；必须显式
  `TXZ_UI_ALLOW_INPUT=1`。用户在用电脑时绝不自动跑。
- 脚本靠 bundle id `com.local.txzremote` 找进程，必须先有构建好的 `.app` 在运行；
  `swift run` 的裸二进制没有 bundle id。
- 页面名按 `UIState.Section` 中文名子串匹配。
- `shot.sh` 切换失败必须退出，**绝不继续截图**（会拍到上一页，导致假阳性）；
  内部重试 6 次、间隔 1.5 秒，遍历时强持有 `AXUIElement`。

### 9.3 无界面 harness（虚拟麦克风常用）

本会话没有辅助功能/录屏权限时，直接编译真实源码 + `@main` harness，用 `NSApp.run()`
保持主运行循环（URLSession/AVAudioPlayer 回调需要）。源文件列表：

```text
Adb.swift AdbDevice.swift DeviceToolkit.swift MockLocation.swift RFRecord.swift QRCode.swift
VirtualMicModel.swift VirtualMicTTS.swift EdgeTTSClient.swift EdgeTTSToken.swift
VirtualMicSession.swift VirtualMicController.swift
ScreenMirror.swift AppState.swift AppState+DeviceTools.swift
```

入口骨架：

```swift
@main
struct Harness {
    @MainActor static func main() {
        NSApplication.shared.setActivationPolicy(.prohibited)
        Task { @MainActor in await run(); exit(0) }
        NSApp.run()
    }
}
```

流程：`AppState()` → `refreshDevices()` → 设 `selectedSerial` →
`VirtualMicController().detect/start` → 轮询 `phase == .streaming` → 打印 `routingText`
→ `speak` 两句 → 查 logcat → `stop`。运行前设
`TXZ_VMIC_JAR=$PWD/Sources/TXZRemote/Resources/txz-vmic.jar`。

### 9.4 离线日志回放（不碰设备）

`AssistantLogMonitor` 的后端边界逻辑仍可用 fake adb 回放历史 logcat 验证：写一个
`/tmp/fake-adb`（`pidof` 返回固定 pid；`logcat` 按时间戳节奏输出文件），
把 `Adb.overridePath` 指过去，再调 `monitor.begin(...)`。适合在用户占用语音助手时
验证切分规则，不会向设备发任何命令。注意回放窗口要按 pid 过滤成真实 `--pid` 的效果。

### 9.5 真机排障查询

```bash
S=3472f436e96c9d59b3fe6a6a832a5214
adb -s $S shell 'dumpsys media.audio_policy | sed -n "/Inputs (/,/Total Effects/p"'
adb -s $S shell 'logcat -d -b main | grep -E "query\":\"|kws result|restoreRecord"'
adb -s $S shell 'logcat -d -b crash | grep -E "Cmdline|pid:|Timestamp"'
adb -s $S forward --list
adb -s $S shell 'ls /data/local/tmp/ | grep -E "txz-vmic|txz-scrcpy"'
```

---

## 10. 布局与界面约定（不要破坏）

- 每个页面根容器必须是 `ScrollView`。`VStack` 作根会把 `NavigationSplitView` 撑高，
  侧栏错位、底部「当前下发目标」被推出窗口。不要用 `.frame(width:)`、`.fixedSize()`、
  `.windowResizability(.contentMinSize)` 补救。窗口高度下限由 `RootView`
  的 `.frame(minHeight: 660)` 定死。
- **不要给 `NavigationSplitView` 挂 `.frame(minWidth:)`**：macOS 26 下展开侧栏的过渡
  会把 split view 撑到「窗口宽 + 侧栏宽」，侧栏一半落在窗口外。去掉宽度下限后动画
  正常；代价是窗口可拖得更窄（内容下限约 397pt），这是接受的取舍。`.leading`、
  ZStack、`.layoutPriority`、详情 `.frame(minWidth: 0)`、`.balanced` 都试过无效。
- 不要给 `WindowGroup` 加 `.windowResizability(.contentMinSize)`。
- 左侧材质交给系统：侧栏不要叠 `.ultraThinMaterial`；右侧实心卡片。详情标题栏用
  `Palette.chrome` 实色底，窗口背景不透明、`titlebarAppearsTransparent = true`；
  页面背景 `.background(Palette.page, ignoresSafeAreaEdges: [])`，不要铺进顶部安全区，
  否则切页会露 976 灰/闪动。标题栏与正文之间保留 1pt `Palette.border` 发丝线，
  窗口 `titlebarSeparatorStyle = .line`；不要赌透明标题栏的系统分隔线。
- 页面标题走 `navigationTitle`，不要自绘页头；自定义 `.toolbar` 在 macOS 26 会被
  渲染成带描边胶囊，像按钮，不要这么干。
- 右侧颜色一律用 `Palette` 构造的动态颜色，不用系统色板动态色。
- 正常设备状态一律用文字，不显示彩色圆点（`StatusDot` 只给日志级别）。
- 界面状态一律不要用 `@State`（缺 SwiftUIMacros）；放 `UIState`/`AppState`。
- `refreshDevices` 只在解析结果真的变化时写 `@Published`，否则每 4 秒重绘。
- 主按钮 `.controlSize(.large)`，其余默认；命令预览超过 88 字符可展开
  （`UIState.expandedBlocks`）。

---

## 11. 其他硬约定

- 退出路径（关窗/⌘Q/⌥Q）里的**每一处等待都必须有界**：`AppDelegate` 的
  `applicationShouldTerminate` 走 `.terminateLater` + 独立后台看门狗，10 秒后直接结束进程；
  主窗口关闭后还有显式退出兜底。应用没有后台功能，退出后不得残留无窗口进程。`Adb.runData`
  超时先 SIGTERM、1 秒后 SIGKILL，管道用 `group.wait(timeout:)`。新增清理步骤
  （尤其 adb/socket）不要写无时限 `await`。
- 投屏/虚拟麦克风/虚拟定位的清理都要考虑“应用退出”路径；视图消失时不要直接
  `app.shutdown()`，真正的清理在 `applicationShouldTerminate`。
- `ps` 子进程名可能带 `:service`；force-stop/clear/uninstall 用
  `AndroidProcess.applicationPackage`。
- 语音历史存 UserDefaults；收藏越过 50 条上限；目标设备切换时清空进程列表。
- 所有 adb 调用参数数组化，不经 shell；只有设备端 `CLASSPATH=... app_process`
  需要拼一条 shell 字符串（scrcpy 同款）。
- `Sources/TXZRemote/Resources/` 被 SwiftPM `exclude`；`build-app.sh` 负责打包。

---

## 12. 文件与研究资料索引

- 页面：`Views/RootView.swift`、`PairingView.swift`、`ScreenMirrorView.swift` +
  `ScreenMirrorMonitorView.swift`、`BroadcastView.swift`、`VirtualMicView.swift`、
  `DeviceToolsView.swift`、`CommandView.swift`；卡片/配色/视口在 `Components.swift`，
  静音/定位卡片在 `MicMuteCard.swift` / `VirtualLocationCard.swift`，响应式布局在
  `WorkspaceLayout.swift`，进程与文件页在 `ApplicationManagementView.swift` /
  `FileToolsView.swift`。
- 虚拟麦克风：`VirtualMicModel.swift`、`VirtualMicTTS.swift`、`EdgeTTSClient.swift`、
  `EdgeTTSToken.swift`、`VirtualMicSession.swift`、`VirtualMicController.swift`。
- 设备端：`Tools/virtual-mic/`（`src/.../Server.java`、`build.sh`、`inject-tts.py`、
  `README.md`）。
- 调研：`research/虚拟麦克风可行性调研.md`（方案对比、Android 录音链路、集成设计）、
  `research/tts-pipeline.md`、`research/ecosystem.md`、`research/framework.md`。
- 逻辑回归：`Tools/LogicChecks/main.swift`（208 项）；`Tools/check-logic.sh` 负责编译。
- 离线界面检查：`Tools/render-ui.sh`、`Tools/UIReview/Review.swift`、`Tools/UIReview/fake-adb.sh`。
- 构建：`build-app.sh`（release/图标/资源/adb/签名/安装）、`build-dmg.sh`。
