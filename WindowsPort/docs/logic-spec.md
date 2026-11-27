# 同行者设备测试助手 Windows 移植业务逻辑规格

> 迁移状态：本文保留 Electron 时期的业务、协议与清理语义，作为 WinUI 3
> 实现的行为基线。最终代码位于仓库根目录 `src/TXZRemote.Core`、
> `src/TXZRemote.Media` 和 `src/TXZRemote.Infrastructure`；验收差异见
> `../docs/winui-parity.md`。文中“Node.js / TypeScript”指历史实现，不是当前交付技术栈。

本文是 **业务逻辑、协议、命令、数据算法与移植不变量** 的单一说明，面向使用
Node.js / TypeScript 重写现有 macOS Swift 应用的工程师。本文不描述 SwiftUI 外观，
也不包含 Windows 实现代码。

基线源码：

- `Sources/TXZRemote/Adb.swift`
- `Sources/TXZRemote/AdbDevice.swift`
- `Sources/TXZRemote/AppState.swift`
- `Sources/TXZRemote/AppState+DeviceTools.swift`
- `Sources/TXZRemote/DeviceToolkit.swift`
- `Sources/TXZRemote/MockLocation.swift`
- `Sources/TXZRemote/RFRecord.swift`
- `Sources/TXZRemote/QRCode.swift`
- `Sources/TXZRemote/ScreenMirror.swift`
- `Sources/TXZRemote/ScrcpySession.swift`
- `Sources/TXZRemote/ScreenMirrorController.swift`
- `Sources/TXZRemote/MirrorVideoRenderer.swift`
- `Sources/TXZRemote/VirtualMicModel.swift`
- `Sources/TXZRemote/VirtualMicTTS.swift`
- `Sources/TXZRemote/EdgeTTSClient.swift`
- `Sources/TXZRemote/EdgeTTSToken.swift`
- `Sources/TXZRemote/VirtualMicSession.swift`
- `Sources/TXZRemote/VirtualMicController.swift`
- `Sources/TXZRemote/AssistantLogMonitor.swift`
- `Tools/LogicChecks/main.swift`
- `Tools/virtual-mic/Server.java`
- `Tools/virtual-mic/inject-tts.py`
- `Tools/check-logic.sh`
- `README.md`、`AGENTS.md`

阅读约定：

- 文中“命令数组”均指 **直接传给子进程的参数数组**。除明确标注为设备端 shell
  字符串的 `CLASSPATH=... app_process ...` 外，不得再经过 shell 解释。
- 时间单位除特别标注外为秒；`ms` 表示毫秒。
- “稳定键”是跨 ADB 通道认设备身份的唯一键，不能用 serial 代替。
- 本文保留源码中的业务常量。`AHzVgmaqV` 和
  `6A5AA1D4EAFF4E9FB37E23D68491D6F4` 是源码中的真实占位值，移植时应保持该值/替换机制不变。

---

## 1. 数据模型、默认值、持久化与状态机

### 1.1 核心模型

#### `AdbDevice`

```text
AdbDevice {
  serial: string
  state: string
  product: string | null
  model: string | null
  device: string | null
  transportId: string | null
}
```

计算属性：

- `id = serial`
- `isOnline = state == "device"`
- `isWireless = serial.includes(":") ||
  serial.endsWith("_adb-tls-connect._tcp")`
- `displayName = (model ?? device ?? product ?? serial).replaceAll("_", " ")`
- `secondary`：依次加入 `product`、与 `product` 不同的 `device`、
  `transportId` 非空时的 `t<transportId>`，用中文逗号 `，` 连接；为空则返回
  `serial`。
- `isUsableTarget = isOnline`
- `stableKey`：

```text
const modelName = model ?? product ?? "";
const codename = device ?? "";
if (modelName === "" && codename === "") return `serial:${serial}`;
return `${codename}|${modelName}`;
```

源码测试中的稳定键示例为 `device|model`。不能使用 `product` 代替 `model`
做主身份。

`adb devices -l` 解析规则：

1. 按行切分；跳过空行和以 `List of devices` 开头的行。
2. 每行按空格或制表符切 token。
3. 从右往左把形如 `key:value` 的长字段剥离到 `info`。key 必须首字符为字母，
   其余只允许字母、数字、下划线；以数字开头的 `192.168.1.5:5555` 不算长字段。
4. 剩余 token 的最后一个 token 是 `state`，它之前的所有 token 拼回 `serial`
   （serial 可以包含空格，例如 mDNS 去重名
   `adb-xxx (2)._adb-tls-connect._tcp`）。
5. 至少要剩余 2 个 token，否则跳过该行。
6. 字段映射：`product`、`model`、`device`、`transport_id`。

#### `LogEntry` / `LogLevel`

```text
LogLevel = info | success | warning | error
LogEntry {
  id: UUID (每次创建)
  date: Date (创建时 now)
  level: LogLevel
  text: string
  detail: string | null
}
```

显示符号分别为 `›`、`✓`、`!`、`✕`。日志只在内存中，最多 800 条，超过时删除最旧条目。

Windows 版操作记录可附加 logcat。开关默认关闭；关闭时任何记录流程都不得调用
`logcat`。开启后成功或失败的操作记录追加当前目标设备最近 200 行 logcat；
`perform()` 的全局命令和非目标命令显式禁用附加。读取超时 4 秒、最多保留
24,000 个字符，并按队列串行执行；读取失败只写入详情，不改变原操作的成败。

#### `AndroidProcess`

```text
AndroidProcess {
  user: string
  pid: string
  ppid: string
  virtualSize: string
  residentSize: string
  name: string
}
```

- `pidValue = Number(pid) ?? Number.MAX_SAFE_INTEGER`。
- `isApplication = name.includes(".") && !name.startsWith("[")`。
- `applicationPackage = name.split(":", 1)[0]`；例如
  `com.txznet.txz:remote` → `com.txznet.txz`。
- `parsePS`：
  - 跳过空行、少于 2 个字段的行。
  - 若首字段为 `USER` 或 `PID`（大小写不敏感）跳过表头。
  - 恰有 2 个字段且首字段是整数：`user=""`、`pid=fields[0]`、
    `ppid=""`、`virtualSize=""`、`residentSize=""`、`name=fields[1]`。
  - 至少 6 个字段且第 2 个字段是整数：取 `fields[0]`、`fields[1]`、
    `fields[2]`、`fields[3]`、`fields[4]`、`fields[last]`。
  - 其他行跳过。
  - 最后按 `name` 做本地化自然排序；同名按 PID 数值升序。

#### `VoiceHistoryEntry`

```text
VoiceHistoryEntry {
  text: string
  useCount: number
  lastUsed: Date
  isFavorite: boolean
}
```

- `id = text`。
- `updated(entries, text, now=Date(), limit=50)`：
  1. `trim` 首尾空白，空文本直接返回原数组。
  2. 已存在则 `useCount += 1`、`lastUsed = now`；否则追加
     `{useCount:1,lastUsed:now,isFavorite:false}`。
  3. 按“收藏优先、同组内 lastUsed 降序”排序。
  4. 收藏项全部保留；普通项只取 `max(0, limit - favorites.length)` 个。
  5. 因此收藏项可以超过 limit，且总数可能超过 limit。
- `recordVoiceUse` 使用默认 limit 50；`toggleVoiceFavorite` 的“新增收藏”
  使用 `useCount=0`，不应用 50 条截断。

#### 麦克风静音记录

持久化结构以稳定键为 key：

```text
StoredMicMuteState {
  mode: "单应用" | "整机"
  package: string | null
  serial: string | null
  updatedAt: Date
}
```

会话展示状态：

```text
micMuteActive: boolean
appliedMicMuteMode: MicMuteMode | null
appliedMicMutePackage: string | null
appliedMicMuteSerial: string | null
appliedMicMuteStableKey: string | null
micMuteStateChecking: boolean
micMuteStateNote: string | null
micMuteError: string | null
```

#### 虚拟定位模型

```text
MockLocationProvider = "gps" | "fused"
MockLocationCoordinate {
  latitude: number
  longitude: number
}
MockLocationPlace {
  name: string
  address: string
  coordinate: MockLocationCoordinate
}
```

- `MockLocationCoordinate.isValid` 要求经纬度有限，纬度 `[-90, 90]`、
  经度 `[-180, 180]`。
- `formatted` 固定使用 `en_US_POSIX`、7 位小数：
  `lat.toFixed(7),lon.toFixed(7)`，例如 `31.2304000,121.4737000`。
- `MockLocationPlace.id = "${name}|${coordinate.formatted}"`。
- 坐标转换函数是 **恒等变换**：MapKit 与 Android test provider 都按 WGS-84
  使用，绝不能手动加 GCJ-02 偏移。
- 持久化结构：

```text
StoredMockLocationState {
  provider: "gps" | "fused"
  place: MockLocationPlace
  accuracy: number
  serial: string | null
  locationEnabledOriginally: boolean | null
  mockLocationAppOpsOriginally: string | null
  providerRemoved: boolean | null
  updatedAt: Date
}
```

`providerRemoved=true` 表示 test provider 已确认移除，但 AppOps/定位总开关
尚未完全恢复，必须保留清理记录。

#### RF 模型

```text
RFRecordMetadata {
  version: int32
  crc: int64
  recordDataSize: int
  totalSize: int
  recordTime: uint64
  hasRecordTime: boolean
  recordType: int
  sampleRate: int
  signalType: int
  result: byte[]
  uid: int
  filterNoiseType: int | null
}
RFRecord {
  sourceURL: string
  metadata: RFRecordMetadata
  payload: byte[]
}
```

录音类型：`1=WAKEUP_KW`、`2=WAKEUP_CMD`、`3=CLICK`、
`4=TRIGGER_KW`、`5=ASR`、`6=TIME`，其他为未知。
信号类型：`0=ZERO`、`1=REFER`、`2=AEC`、`3=INNER`、`5=RAW`，其他为未知。
`recordTimeText` 把 `recordTime / 1000` 作为 Unix 秒，格式
`yyyy-MM-dd HH:mm:ss.SSS`；`recordTime <= 0` 显示“未记录”。

#### 虚拟麦克风模型

```text
VirtualMicCapabilities {
  sdkInt: number
  release: string
  shellHasRouting: boolean
  hasRemoteSubmix: boolean
  targetInstalled: boolean
  targetUid: number | null
  shellUid: number | null
}

VirtualMicRecord {
  session: number
  device: string
  state: string // 原样保留 Active/Inactive
}

VirtualMicRoutingState =
  | unknown
  | noRecord
  | physical(device)
  | submix(device, active)

VirtualMicCaps.isRootShell = shellUid == 0
VirtualMicCaps.canInject =
  sdkInt >= 33 &&
  shellHasRouting &&
  hasRemoteSubmix &&
  targetInstalled &&
  (targetUid ?? 0) > 0
```

#### 投屏模型

```text
ScrcpyPacketHeader {
  isSession: boolean
  isConfig: boolean
  isKeyFrame: boolean
  presentationTime: uint64
  payloadLength: int
  width: int
  height: int
}
```

`MirrorVideoRenderer` 维护 SPS、PPS、format description、等待关键帧状态、
首帧已投递状态和最近显示时间。`ScreenMirrorController.Phase`：

```text
idle | starting | waitingForVideo | streaming | stopping | failed(message)
```

`isRunning` 为 `starting`、`waitingForVideo`、`streaming`、`stopping`；
`idle` 和 `failed` 为 false。

`ScreenMirrorController.statusText`：

```text
idle             尚未连接画面
starting         正在准备投屏
waitingForVideo  通道已就绪，等待画面
streaming        controlEnabled ? 画面已连接，可操作设备 : 画面已连接，仅查看
stopping         正在结束投屏
failed(message)  message
```

#### 虚拟麦克风状态机

```text
VirtualMicController.Phase =
  idle | checking | ready | starting | streaming | stopping | failed(message)
```

`isBusy`：`checking`、`starting`、`stopping`；其余 false。

`VirtualMicController.statusText`：

```text
idle             尚未启动
checking         正在检查兼容性
ready            设备支持语音注入
starting         正在准备注入
streaming        语音注入已启动
stopping         正在结束注入
failed(message)  message
```

#### 二维码配对状态机

```text
QRPairState =
  idle
  | waiting
  | discovered(address)
  | pairing
  | paired(address)
  | connecting
  | connected(address)
  | failed(message)

isRunning = 除 idle / failed 外的所有状态
```

#### 后台日志模型

```text
AssistantLogSource = "broadcast" | "virtualMic"
AssistantLogEvent =
  kws(text)
  | assistantStart | assistantEnd
  | connectID(id)
  | cancel
  | tts(type, text)
  | semantic(domain, intent, answer)
  | recognition(text, isFinal)
  | commandEcho(text)
  | protocolCommand(command)

AssistantLogHistoryEntry {
  id: UUID
  command: string
  source: AssistantLogSource
  startedAt: Date
  endedAt: Date
  recognizedText: string
  semanticText: string
  ttsText: string
  endReason: string
  lineCount: number
  fileName: string
}
```

### 1.2 默认值

#### `AppState` 启动默认值

| 字段 | 默认值/规则 |
|---|---|
| `adbMode` | `bundled`（raw `应用内置`，显示名“默认来源”） |
| `adbCustomPath` | `""` |
| `restartAdbOnLaunch` | `true` |
| `nicknames` | `{}` |
| `adbVersion` / `adbSource` / `adbMissing` | `null` / `""` / `false` |
| `devices` | `[]` |
| `selectedSerial` / `selectedStableKey` | `null` / `null` |
| `deviceScreenState` | `unknown` |
| `pairHost` / `pairPort` / `pairCode` | `""` / `""` / `""` |
| `connectHost` / `connectPort` | `""` / `""` |
| `voiceText` | `打开空调` |
| `broadcastAction` | `com.txznet.txz.invoke` |
| `uriTemplate` | `txznet://com.txznet.txz/comm.asr.startWithRawText` |
| `broadcastExtraArgs` | `""` |
| `voiceHistory` | `[]` |
| `processes` / `processesSerial` | `[]` / `null` |
| `processLoading` / `decodedAudioURL` | `false` / `null` |
| `micMuteMode` / `micMutePackage` | `app`（raw `单应用`） / `com.txzing.voiceassistant` |
| `micMutePackages` | `[com.txzing.voiceassistant]` |
| `micMuteActive` | `false` |
| `mockLocationActive` / `mockLocationCleanupPending` | `false` / `false` |
| `freeCommand` | `shell dumpsys window displays` |
| `log` / `busy` | `[]` / `false` |
| `screenMirrorActive` / `virtualMicActive` | `false` / `false` |
| `qrPayload` / `qrState` | `null` / `idle` |

`pairingFieldsResetV1` 第一次初始化时执行一次迁移：

- 删除 `pairHost`、`pairPort`、`connectHost`、`connectPort`；
- 设置 `pairingFieldsResetV1=true`；
- 之后表单默认空字符串，但用户之后输入的值仍按原逻辑持久化。

`connectHost` 加载时如果没有自己的值，会回退到 `pairHost`；`connectPort`
不会回退。`pairCode` 永远不持久化。

#### `UIState` 默认值

| 字段 | 默认值 |
|---|---|
| `section` | `pairing`（连接管理） |
| `columnVisibility` | `automatic` |
| `pendingDeviceSwitch` | `null` |
| `deviceSwitchInProgress` | `false` |
| `guideExpanded` | `true` |
| `processFilter` | `txz` |
| `selectedProcessPID` | `null` |
| `autoRefreshProcesses` | `false` |
| `callName` | `中国移动` |
| `callNumber` | `10086` |
| `rfUserKey` | `AHzVgmaqV` |
| `expandedBlocks` | `{"broadcast"}` |
| `flashToken` | `null`，`flash()` 后 1.2 秒清空 |

`UIState.Section` 的持久化无关标识与显示名：

| raw value | 显示名 |
|---|---|
| `broadcast` | 文字指令 |
| `virtualMic` | 语音注入 |
| `mirror` | 设备画面 |
| `pairing` | 连接管理 |
| `location` | 位置模拟 |
| `tools` | 场景测试 |
| `applications` | 应用管理 |
| `files` | 文件与录音 |
| `command` | ADB 命令 |
| `logs` | 操作记录 |

所有界面状态只在内存；切换页面不重启 ADB，不停止投屏或注入。

#### 控制器默认值

- `ScreenMirrorController.controlEnabled`：从 `screenMirrorControlEnabled`
  读取，缺省 false。首帧、视频尺寸、错误详情均为空。
- `VirtualMicController.targetPackage`：从 `virtualMicTargetPackage` 读取；
  空值回退 `com.txzing.voiceassistant`。
- `VirtualMicController.selectedVoiceIdentifier`：从
  `virtualMicVoiceIdentifier` 读取；只有已经存在于 8 个 Edge 中文音色中的值
  才保留，否则回退 `zh-CN-XiaoxiaoNeural` 并写回。
- `isolateDeviceMicrophone`：从 `virtualMicIsolateDeviceMicrophone` 读取，
  缺省 false。
- `micIsolationPendingSerial`：从 `virtualMicMicIsolationPendingSerial`
  读取；存在时 `micIsolationActive=true`，用于异常退出补恢复。
- 虚拟定位页面模型默认 `provider=gps`、`accuracyText="5"`、地图中心
  `(35.8617,104.1954)`；若 `mockLocationLastPlace` 存在且有效，则恢复该点。

### 1.3 UserDefaults 键与序列化

macOS 使用 `UserDefaults.standard`。Windows 重写应保留同名的“用户级键值存储”
语义，键名不能改，以便做一次性迁移。

| 键 | 类型 | 默认 | 写入时机/备注 |
|---|---|---|---|
| `adbMode` | string | `应用内置` | `adbMode` 改变时 |
| `adbCustomPath` | string | `""` | `adbCustomPath` 改变时 |
| `deviceNicknames` | dictionary `[stableKey:string]` | 空 | 修改/清除昵称 |
| `pairHost` | string | `""` | 配对表单改变 |
| `pairPort` | string | `""` | 配对表单改变 |
| `connectHost` | string | `""` | 连接表单改变 |
| `connectPort` | string | `""` | 连接表单改变 |
| `voiceHistory` | data：JSON 数组 | 空 | 语音发送成功、收藏变化 |
| `micMuteStates` | data：JSON 对象 | 空 | 静音状态确认/清理 |
| `mockLocationStates` | data：JSON 对象 | 空 | 定位写入/更新/清理进度 |
| `restartAdbOnLaunch` | boolean | `true` | 设置改变 |
| `captureLogcatOnLog` | boolean | `false` | 操作记录是否附带 logcat |
| `pairingFieldsResetV1` | boolean | 缺省 false | 一次性清理旧连接字段 |
| `screenMirrorControlEnabled` | boolean | false | 切换投屏控制模式 |
| `virtualMicTargetPackage` | string | 语音助手包 | 目标包名改变 |
| `virtualMicVoiceIdentifier` | string | `zh-CN-XiaoxiaoNeural` | 音色改变；旧音色会迁移 |
| `virtualMicIsolateDeviceMicrophone` | boolean | false | 隔离开关改变 |
| `virtualMicMicIsolationPendingSerial` | string | 无 | 屏蔽物理麦克风成功后写入；恢复成功后删除 |
| `mockLocationLastPlace` | data：JSON `MockLocationPlace` | 无 | 选点、搜索结果、反查地址更新 |
| `assistantLogHistory.v1` | data：JSON 数组 | 空 | 后台日志历史；当前 UI 不启动 |

JSON 语义：

- Swift `JSONEncoder`/`JSONDecoder` 使用默认策略。`Date` 默认编码为
  Foundation 参考日期（2001-01-01 UTC）以来的秒数，不是 ISO 字符串。
- `voiceHistory` 是 `VoiceHistoryEntry[]`；`micMuteStates` 是
  `Record<stableKey, StoredMicMuteState>`；`mockLocationStates` 是
  `Record<stableKey, StoredMockLocationState>`；`assistantLogHistory.v1` 是
  `AssistantLogHistoryEntry[]`。
- `deviceNicknames` 是普通字典，不是 JSON Data。
- `mockLocationLastPlace` 是单个 `MockLocationPlace` 的 JSON Data。
- 可选字段为 `null` 时 Swift 默认编码通常省略该字段；读取方不能把缺字段
  与显式空字符串混为一谈。

后台日志历史文件目录（macOS）：

```text
~/Library/Application Support/TXZRemote/VoiceLogs/
```

Windows 重写应使用对应的用户 Application Data 目录，但逻辑上保留目录名
`TXZRemote/VoiceLogs`。文件名格式：

```text
yyyyMMdd-HHmmss-<UUID 前 8 位>.log
```

### 1.4 设备身份、目标选择与昵称

#### 自动选择优先级

1. `refreshDevices()` 每 4 秒运行一次；启动时按设置可能先重启 ADB。
2. 解析设备后先 `reconcileSelection()`：
   - 旧 serial 仍在列表中：保持旧 serial；
   - 旧 serial 不在列表中且 `selectedStableKey` 恰好唯一命中一台设备：
     切换到该设备的 serial；
   - 稳定键命中 0 台或多台：保留旧 serial，不静默改发。
3. `autoSelectIfNeeded()`：
   - 投屏或虚拟麦克风活动时直接跳过；
   - 若当前 serial 仍在线，保持；
   - 否则选择第一台在线设备；
   - 若没有任何在线设备，不改写选择（界面继续显示上次目标）；
   - 选中后更新 `selectedSerial` 和 `selectedStableKey`，写日志。
4. 虚拟定位清理记录存在时，`preservingStableKey` 会优先锁定该稳定键；
   找不到同稳定键的在线设备时保留原 serial，绝不切换到另一台设备。

#### `targetSerial`

```text
if screenMirrorActive && screenMirrorSerial != null:
    return screenMirrorSerial
if virtualMicActive && virtualMicSerial != null:
    return virtualMicSerial
return resolveTargetSerial(devices, selectedSerial)
```

`resolveTargetSerial`：

- `selectedSerial != null`：只有该 serial 对应设备在线才返回；离线/消失返回 null，
  不会自动改发到其他设备。
- `selectedSerial == null`：返回第一台在线设备。

因此“自动选择”由刷新和 `autoSelectIfNeeded` 维护，单次命令解析目标时不是
无脑取第一台。

#### 昵称

- 昵称按 `stableKey` 存储，不按 serial。
- `displayName(for:)` 优先昵称，否则 `device.displayName`。
- 设置昵称时 trim；空字符串删除；只写本机，不写设备。
- 清除昵称后恢复 `device.displayName`。

### 1.5 `busy` 锁与会话保护

`busy` 是全局 ADB 操作锁：

- `acquireBusy()`：busy 时记录“等待当前操作完成”并返回 false；否则设 true。
- `releaseBusy()`：无条件设 false。
- `perform()`、进程、安装、截图/导出、定位、麦克风静音、部分检测路径会占用；
  长任务必须使用同一个锁。
- 投屏和虚拟麦克风建立阶段占用；`session.start()` 返回（socket/握手完成）后
  必须释放，不能等到整个会话或首帧才释放，否则普通命令会被整段会话阻塞。
- 任何阻塞命令都要有界；退出路径不能无限等待。

当前阻止规则（业务层，而非只禁按钮）：

| 操作 | 投屏运行 | 虚拟麦克风运行 | 虚拟定位运行/待清理 |
|---|---|---|---|
| 切换 ADB 来源 | 阻止 | 阻止 | 不直接阻止 |
| `kill-server` / 重启 ADB | 阻止 | 阻止 | 不直接阻止 |
| `disconnect`（无 `-s`） | 阻止 | 阻止 | 不直接阻止 |
| `forward --remove-all` | 阻止 | 阻止 | 不直接阻止 |
| 切换目标设备 | 阻止 | 阻止 | 按稳定键阻止 |
| 开启麦克风静音 | 不阻止 | 阻止 | 不直接阻止 |
| 发送文字/语音、普通设备工具 | 允许（busy 为空时） | 允许（busy 为空时） | 不直接阻止 |

投屏运行中切换设备：

1. 先做 `deviceSwitchBlockingReason(for:)` 无副作用预检。
2. 用户确认后调用 `mirror.stopAndWait(app:)`，最多等待 15 秒。
3. 停止成功、关闭独立查看窗口后再次预检，并调用 `app.select(device)`。
4. 超时或预检失败时设备不切换。

虚拟定位的阻止规则：

```text
protectedStableKey =
  appliedStableKey 若该键存在记录
  否则 selectedStableKey 若该键存在记录
  否则 active/cleanupPending 时的 appliedStableKey ?? selectedStableKey
  否则仅当存有恰好一条记录时用该记录的键

blocks = (active || cleanupPending || protectedStableKey != null)
         && requestedStableKey != protectedStableKey
         && requestedSerial != currentSerial
```

同一稳定键换通道允许；不同设备禁止，直到原设备定位清理完成。

### 1.6 屏幕状态

`refreshDevices()` 每次对当前目标执行只读：

```text
adb -s <serial> shell dumpsys window
```

- 超时 5 秒，不占 `busy`，可与投屏/虚拟麦克风并行。
- 同一时间只允许一个窗口状态查询。
- 查询失败时：如果 serial 没变，保留上一次状态；换 serial 才置 `unknown`。
- 解析优先级：先锁屏信号，再熄屏，最后解锁。
- 锁屏信号为 `true` 的任一：
  - `mDreamingLockscreen=true`
  - `isKeyguardShowing=true`
  - `KeyguardServiceDelegate` 后 40 行内 `showing=true`
  - `KeyguardStateMonitor` 后 40 行内 `mIsShowing=true`
- 否则，任一熄屏信号：
  - `mIsScreenOn=false`
  - `screenState=screen_state_off`（大小写不敏感）
  - 文本包含 `mWakefulness=Asleep` 或 `mWakefulness=Dozing`
- 否则 `unlocked`。

### 1.7 生命周期与退出

应用初始化：

1. 创建 `AppState`、`UIState`、`ScreenMirrorController`、
   `VirtualMicController`。
2. 视图出现时调用 `app.bootstrap()`。
3. 6 秒后调用 `virtualMic.restorePendingMicIsolation(app:)`。
4. `AppDelegate` 安装主窗口关闭守卫和退出清理处理器。

正常启动 `bootstrap()`：

1. `applyAdbSettings(refresh:false)`。
2. 若无 adb，仍启动 4 秒轮询，方便用户之后安装/切换来源后自动恢复。
3. 若 `restartAdbOnLaunch && !adbMissing`：
   - `busy=true`
   - `adb kill-server`（20 秒）
   - `adb start-server`（30 秒）
   - busy=false
   - 等 3 秒让 mDNS 设备出现
4. 立即 `refreshDevices()`，之后每 4 秒刷新。

退出清理（真正的清理在 `applicationShouldTerminate`）：

1. `virtualMic.stopForTermination(app:)`。
2. `mirror.shutdownAndWait(app:)`。
3. `app.stopMockLocationForTermination()`。
4. `app.shutdown()`。
5. 全局 watchdog 10 秒后强制 `exit(0)`；正常回复后再留 2 秒兜底。

关闭主窗口：

- 没有投屏且没有独立窗口：允许关闭，主窗口关闭后 0.4 秒若没有普通窗口则退出。
- 投屏中：弹确认；确认后关闭独立窗口，再把主窗口作为最后一个窗口关闭。
- 有独立监控窗口：同样确认，关闭辅助窗口后再关主窗口。
- 不要在 `windowWillClose`/`windowShouldClose` 直接调用终止；让系统走
  `applicationShouldTerminate`。

---

## 2. ADB 层、设备发现、连接与配对

### 2.1 ADB 可执行文件解析

每次执行都重新计算，不缓存。顺序：

1. 用户自定义路径（`adbMode=custom` 时的 `adbCustomPath`），必须可执行。
2. 环境变量 `ADB_PATH`，必须可执行。
3. 应用内置资源 `Contents/Resources/bin/adb`。
4. macOS 已知路径（Windows 重写需保留相同“系统安装位置”层级）：
   - `/opt/homebrew/bin/adb`
   - `/usr/local/bin/adb`
   - `~/Library/Android/sdk/platform-tools/adb`
   - `~/android-sdk/platform-tools/adb`
5. `PATH` 中每个目录下的 `adb`。

Windows 平台替换路径时仍应保留顺序语义：自定义 → `ADB_PATH` → 随应用资源
→ 常见 Android SDK/Platform Tools 位置 → `PATH`；文件名相应改为 `adb.exe`。

自定义路径问题：

- 路径不存在：`该路径不存在`
- 存在但不可执行：`该文件没有执行权限`
- 出错时回退到默认来源，记录日志；不把无效自定义路径当成已找到。

`Adb.Source` 显示名保持为：

```text
指定文件、环境变量 ADB_PATH、随应用提供、系统中的 ADB、系统 PATH
```

`loadVersion()` 执行 `["version"]`，取 stdout 中第一条包含 `Version` 的
trim 行；读不到时使用完整 stdout。`adbMissing` 在每次解析/刷新后同步。

设备命令默认由 `com.android.shell`（uid 2000）执行；虚拟麦克风不能依赖 root，
也不能把普通命令提升为 root，否则会改变权限模型和清理路径。

### 2.2 `Adb.run` / `runData` 执行语义

```text
Adb.run(args, timeout=15) -> {
  command: display(args),
  exitCode: number,
  stdout: string,
  stderr: string
}
Adb.runData(args, timeout=15) -> {
  command: string,
  exitCode: number,
  stdout: bytes,
  stderr: bytes
}
```

- 参数数组直接交给进程，不解析引号、不拼接 shell。
- stdin 接空设备，避免 `am`/`settings` 等子命令等待 stdin。
- stdout/stderr 分离，彼此并发读取；完成时两者都保留原始字节。
- `combined`：
  - stdout 和 stderr 分别 trim 空白；
  - 去掉空段；
  - 用 `\n` 连接。
- 默认超时 15 秒。
- 超时流程：
  1. `terminate()`（SIGTERM）；每 50 ms 检查；
  2. 1 秒后仍运行则 `SIGKILL`；
  3. 超时路径直接抛 `timedOut`，不等待管道 EOF，因为 adb daemon 可能继承管道。
- 进程退出后，管道收集最多等待 2 秒，取已读到的数据。
- 退出码 0 不等于业务一定成功；调用方可用 `adbOutputIndicatesFailure`
  检查合并输出。
- 显示命令：取 adb 路径的文件名，对每个 token 做 shell 引号渲染。安全字符集合：
  字母、数字、`-_./:=,@+%`；其他用单引号包裹，单引号内 `'` 通过
  `'\''` 转义。此渲染只用于显示/复制，不参与执行。

错误类型：

- 未找到 adb：`未找到 ADB...`
- 进程启动失败
- 超时（包含显示命令和秒数）

### 2.3 `adb devices -l` 设备发现与轮询

命令数组：

```text
["devices", "-l"]
```

默认超时 15 秒（由 `Adb.run` 默认值）。解析见 §1.1。

刷新策略：

- 没有 adb：清空设备、屏幕状态并返回。
- adb 命令抛错且仍找不到 adb：清空设备；否则保留旧列表。
- 列表真正改变时才写 `devices`。
- 刷新后依次执行选择迁移、自动选择、虚拟定位状态恢复、屏幕状态查询。
- 设备列表 UI 每 4 秒刷新；手动扫描不重启服务。

### 2.4 屏幕状态查询

命令：

```text
["-s", serial, "shell", "dumpsys", "window"]
```

超时 5 秒，不占 `busy`。解析规则见 §1.6。

### 2.5 手动配对与无线连接

#### 地址规范化

`makeAddress(host, port)`：

- 二者 trim；host 空、port 不是整数或不在 1..65535 → null。
- host 以 `[` 开头：
  - 已含 `]:` 直接返回 host；
  - 否则返回 `${host}:${port}`。
- host 只有一个 `:`：
  - 冒号后必须是 1..65535 的端口；返回原 host（允许用户粘贴完整 `IP:port`）。
- host 有多个 `:`：
  - 视为未加括号的 IPv6，返回 `[${host}]:${port}`。
- 其他：`${host}:${port}`。

#### 配对

校验：

- adb 可用；
- 不 busy；
- `pairHost` 非空；
- 配对地址有效；
- `pairCode` trim 后恰好 6 个数字字符。

命令：

```text
["pair", <pairAddress>, <pairCodeTrimmed>]
```

超时默认 15 秒。成功条件：exit code 0 **且**合并输出不匹配失败关键词。
成功后只把地址的 host 回填到 `connectHost`；配对端口不是连接端口，不能回填。

#### 连接

校验：adb 可用、不 busy、连接地址有效。

命令：

```text
["connect", <connectAddress>]
```

成功条件同上；若输出包含 `already connected`，视为成功并提示已连接。
成功后解析 endpoint，把 host 和 port 回填到连接表单。

#### 断开全部

命令：

```text
["disconnect"]
```

投屏或虚拟麦克风运行、或 adb 不可用时阻止。刷新设备列表。

### 2.6 `adbOutputIndicatesFailure`

对合并输出转小写，非空时若包含任一词即视为失败：

```text
error:
exception
failed
failure
cannot connect
unable to connect
protocol fault
no devices/emulators found
```

注意：这是“业务失败启发式”，不是严格错误码判断。`dumpsys package` 等数据
命令内部应只以退出码为准，避免正文中的 `failed` 被误判。

### 2.7 ADB 服务重启

默认按钮/启动流程：

```text
["kill-server"] timeout 20
["start-server"] timeout 30
```

两者 exit code 都 0 才算成功。投屏、虚拟麦克风运行或 adb 不可用时阻止。
重启后刷新设备。

### 2.8 二维码配对与 mDNS

#### QR 载荷

```text
WIFI:T:ADB;S:<serviceName>;P:<password>;;
```

- `serviceName`：10 位随机字符，字母表：
  `abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789`。
- `password`：10 位随机数字。
- 二维码使用 QR 纠错等级 M，建议渲染 scale 10；内容为 UTF-8。
- `S` 是 mDNS 服务实例名，不是 Wi-Fi SSID；`P` 是配对共享密钥，不是 Wi-Fi 密码。

#### 配对流程

1. `startQRPairing`：adb 不可用或 busy 时拒绝；取消旧任务；生成 payload；
   `qrState=waiting`；日志记录完整 payload。
2. 轮询 `["mdns", "services"]`，每 1.5 秒一次，配对阶段总超时 120 秒。
3. 解析 stdout 行：按制表符或空格切分，至少 3 段：
   - `parts[0]` 实例名；
   - `parts[1]` 服务类型；
   - `parts[2]` 地址 `IP:port`。
   - 若指定 instance，要求完全相等；若指定 matchingIP，要求地址第一个冒号前
     的部分等于该 IP。
4. 找到 `_adb-tls-pairing._tcp` 后显示 `discovered`，执行：

```text
["pair", address, payload.password]
```

   默认超时 15 秒；exit code 非 0 或输出匹配失败关键词 → failed。
5. 取配对地址的 host（IPv6 方括号规则见 §2.5），等待同一 IP 上的
   `_adb-tls-connect._tcp`，连接阶段超时 30 秒。
6. 执行 `["connect", connectAddress]`；成功后回填连接 endpoint，
   状态 `connected`，刷新设备。
7. 失败状态只记录，不清除二维码显示；用户可取消或重生成。

QR 状态文案按 §1.1 的 `QRPairState` 映射。

---

## 3. 文字广播、设备工具、进程、文件与 RF

### 3.1 文字广播 URI 与参数

#### 最终 URI

`makeDataUri(template, voice, encodeAsPercent)`：

1. template trim；voice 按需百分号编码（UI 默认 **不编码**）。
2. 分离第一个 `#fragment`。
3. 在 fragment 前处理 query：
   - base 已含 `?`：若 base 以 `?` 或 `&` 结尾分隔符为空；否则为 `&`。
   - base 不含 `?`：分隔符为 `?`。
4. 返回 `base + separator + voice + fragment`。

默认最终 URI 示例：

```text
txznet://com.txznet.txz/comm.asr.startWithRawText?打开空调
```

百分号编码：

- 先 UTF-8 拆字节；
- ASCII 字母/数字和 `-._~` 保持原样；
- 其他字节输出大写 `%XX`；
- 中文示例：`打开空调` → `%E6%89%93%E5%BC%80%E7%A9%BA%E8%B0%83`。

#### 广播命令

```text
broadcastArgs(action, uri, extra, targetSerial):
  base = ["shell", "am", "broadcast",
          "-a", action.trim(),
          "-d", uri]
  args = base + splitExtraTokens(extra)
  if targetSerial != null: args = ["-s", targetSerial] + args
```

`splitExtraTokens` 只按空格、制表符、换行切分，不处理引号，不做 shell 转义。

预览与实际执行必须使用同一个函数；有目标时预览也带 `-s`。

#### 发送流程

`sendBroadcast()`：

1. `canSendBroadcast`：adb 可用、非 busy、targetSerial 存在、
   `voiceText.trim() != ""`、Action trim 非空、URI 模板 trim 非空。
2. 先保存提交时的原始 `voiceText`。
3. `perform(label="发送广播", args=broadcastArgs, timeout=15,
   failureIf=adbOutputIndicatesFailure)`。
4. 成功回调 `recordVoiceUse(提交文本)`，历史会自行 trim。
5. 成功后语音历史写入 UserDefaults。

### 3.2 执行内核 `perform`

```text
if busy: log warning "等待当前操作完成"; return
commandLine = Adb.display(args)
busy = true
start async:
  defer busy = false
  output = Adb.run(args, timeout)
  body = output.combined
  if exitCode == 0:
    if failureIf(body) == true:
      log error; onFailure(body || "adb 返回失败状态")
    else:
      extra = onSuccess(body)
      detail = [extra, body nonempty, commandLine] join "\n"
      log success with detail
  else:
    failure = body || "adb exit <code>"
    log error; onFailure(failure)
  on exception: log + onFailure(error)
  if refresh: await refreshDevices()
```

`onSuccess` 的返回值用于附加成功说明；不返回值时只记录原始输出和命令。

### 3.3 TXZ 快捷操作

所有操作都要求 `targetSerial` 存在。`deviceToolBlockingReason` 还要求 adb 可用且
不 busy。命令数组：

| 操作 | title | 命令（`<S>` 为 serial） | 确认/备注 |
|---|---|---|---|
| 开始倒车 | 开始倒车 | `-s <S> shell am broadcast -a com.txznet.txz.invoke -d txznet://com.txznet.txz/comm.power.ENTER_REVERSE` | 会打断倒车会话，UI 可确认 |
| 结束倒车 | 结束倒车 | `-s <S> shell am broadcast -a com.txznet.txz.invoke -d txznet://com.txznet.txz/comm.power.QUIT_REVERSE` | 可选确认 |
| 进入调试页 | 进入调试页 | `-s <S> shell am start -n com.txznet.txz/.module.ui.TestActivity` | 无 |
| 启用语音日志 | 启用语音日志 | `-s <S> shell touch /sdcard/txz/log_enable_file` | 单次创建文件 |
| 启用录音保存 | 启用录音保存 | `-s <S> shell touch /sdcard/txz/save_voice.debug` | 单次创建文件 |
| 启用云知声日志 | 启用云知声日志 | `-s <S> shell touch /sdcard/txz/yzs_log.debug` | 单次创建文件 |
| 删除设备录音 | 删除录音 | `-s <S> shell rm -rf /sdcard/txz/voice` | destructive |

快捷操作超时 30 秒。`clearVoice` 的确认文案为
`将删除设备上的 /sdcard/txz/voice 目录，且无法恢复。`

### 3.4 远程按键

命令：

```text
["-s", serial, "shell", "input", "keyevent", String(keyCode)]
```

| 分组 | 名称 | Android code |
|---|---|---|
| 系统 | 返回 | 4 |
| 系统 | 主屏幕 | 3 |
| 系统 | 电源 | 26 |
| 系统 | 增大音量 | 24 |
| 系统 | 减小音量 | 25 |
| 系统 | 菜单 | 82 |
| 系统 | 搜索 | 84 |
| 方向 | 上 | 19 |
| 方向 | 下 | 20 |
| 方向 | 左 | 21 |
| 方向 | 右 | 22 |
| 方向 | 确认 | 23 |
| 媒体 | 上一首 | 88 |
| 媒体 | 播放/暂停 | 85 |
| 媒体 | 下一首 | 87 |
| 媒体 | 停止 | 86 |

没有目标 serial 时不生成命令。

### 3.5 模拟通话

事件：

| 事件 | URI 片段 | 需要号码 | JSON 参数 |
|---|---|---|---|
| 来电 | `txz.call.notifyIncoming` | 是 | `{"asr":true,"name":<escaped>,"num":<escaped>,"tts":true}` |
| 呼出 | `txz.call.notifyMakeCall` | 是 | `{"num":<escaped>}` |
| 接听 | `txz.call.notifyOffhook` | 否 | 无 |
| 空闲 | `txz.call.notifyIdle` | 否 | 无 |

完整 URI：

```text
txznet://com.txznet.txz/<event raw value>
```

有参数时追加 `?` + RFC3986 百分号编码的 JSON；JSON 字段按源码固定顺序。
name 和 number 都 trim；来电/呼出要求 number 非空。

JSON 字符串转义：

- `"` → `\"`
- `\` → `\\`
- `\b`、`\f`、`\n`、`\r`、`\t`
- 0x00..0x1F 其他控制字符 → `\u00xx`（小写十六进制）
- 其他 Unicode 原样输出

百分号编码安全集合同广播：ASCII 字母/数字和 `-._~`，其他 UTF-8 字节大写 `%XX`。

命令：

```text
["-s", serial, "shell", "am", "broadcast",
 "-a", "com.txznet.txz.invoke", "-d", uri]
```

### 3.6 进程列表与应用操作

#### 读取

优先：

```text
["-s", serial, "shell", "ps", "-A"] timeout 30
```

若退出码非 0、输出为空或 `adbOutputIndicatesFailure` 命中，回退：

```text
["-s", serial, "shell", "ps"] timeout 30
```

成功条件：退出码 0、输出不含失败关键词。解析后仅在目标 serial 仍相同的情况下
写入 `processes` 和 `processesSerial`。

UI 过滤默认 `txz`，按进程名或 PID 子串匹配，最多展示 300 行；自动刷新默认关闭，
开启后每 5 秒、非 busy 且目标存在时强制刷新。

#### 操作命令

| 操作 | 条件 | 命令 |
|---|---|---|
| Kill | PID 可转正整数 | `-s <S> shell kill -9 <pid>` |
| 强制停止 | 任意进程 | `-s <S> shell am force-stop <applicationPackage>` |
| 清除数据 | `isApplication=true` | `-s <S> shell pm clear <applicationPackage>` |
| 卸载 | `isApplication=true` | `-s <S> uninstall <applicationPackage>`（timeout 120） |
| 安装 APK | `.apk`（大小写不敏感）、文件存在 | `-s <S> install -r -t -d <path>`（timeout 300） |

清除数据/卸载的确认框属于 UI 层，但业务上仍应提供确认。所有应用操作成功后
0.3 秒刷新进程列表；卸载额外刷新设备列表。

### 3.7 截图、导出与 ZIP

#### 截图

```text
["-s", serial, "exec-out", "screencap", "-p"] timeout 30
```

- 必须用 `runData` 保留原始字节。
- 验证 stdout 至少以 PNG 魔数 `89 50 4E 47` 开头。
- 原子写入用户选择的路径（UI 默认名
  `txz_screenshot_yyyyMMdd_HHmmss.png`）。
- PNG 写入成功后才记录成功。

#### 导出 TXZ 日志/录音

远端路径：

```text
/sdcard/txz/log    -> archivePrefix txz_log
/sdcard/txz/voice  -> archivePrefix txz_voice
```

流程：

1. 选择有效目录；占用 busy。
2. 创建临时目录
   `<tmp>/TXZRemote-<UUID>/<archivePrefix>/`。
3. 执行：

```text
["-s", serial, "pull", remotePath, stagingContentsPath] timeout 180
```

4. 成功条件：exit code 0 且输出不含失败关键词；staging 路径必须存在。
5. 使用 macOS：

```text
/usr/bin/ditto -c -k --sequesterRsrc --keepParent
  <stagingContentsPath> <zipURL>
```

6. ZIP 命名：

```text
<archivePrefix>_yyyyMMdd_HHmmss.zip
```

   若已存在，依次尝试 `_2`、`_3`……。
7. 完成后删除临时目录；失败也删除临时目录并释放 busy。

Windows 重写可用等价 ZIP 库，但必须保持 `--keepParent` 语义：归档根包含
`txz_log/` 或 `txz_voice/` 目录。

### 3.8 RF → WAV 精确算法

#### 文件头（大端）

偏移：

| 偏移 | 长度 | 字段 |
|---:|---:|---|
| 0 | 2 | ASCII `RF` |
| 2 | 4 | version（uint32 BE，按 int32 解释） |
| 6 | 8 | crc（uint64 BE，按 int64 解释） |
| 14 | 8 | 保留，不解析 |
| 22 | 4 | recordDataSize（uint32 BE） |
| 26 | 4 | totalSize（uint32 BE） |
| 30 | `recordDataSize` | protobuf 元数据 |
| `30+recordDataSize` | 剩余 | 加密 PCM |

校验：

1. 文件长度至少 30。
2. 前两字节 `0x52 0x46`。
3. `recordDataSize >= 0`。
4. `payloadStart = 30 + recordDataSize <= data.length`。
5. `totalSize >= payloadStart`。
6. `declaredLength = totalSize - payloadStart`；
   `payloadLength = min(declaredLength, data.length - payloadStart)`。
7. 截取 payload；不足 declared 长度时使用实际可用长度，不报错。

#### protobuf 元数据

逐 field 读取 varint tag：

```text
field = tag >> 3
wireType = tag & 0x07
```

| wire type | 处理 |
|---|---|
| 0 varint | 按下表保存；无匹配字段则跳过 |
| 2 length-delimited | 读后跳过；仅 field 6 保存为 `result` UTF-8 字节 |
| 1 fixed64 | 跳过 8 字节 |
| 5 fixed32 | 跳过 4 字节 |
| 其他 | 抛 `invalidProtobuf` |

字段：

| field | 含义 | 默认 |
|---:|---|---|
| 1 | recordTime uint64 | 0，标记 hasRecordTime |
| 2 | 无用途 | — |
| 3 | recordType | 0 |
| 4 | sampleRate | 16000 |
| 5 | signalType | 0 |
| 6 | result bytes | 空 |
| 7 | uid | 0 |
| 8 | filterNoiseType | null |

varint 读取最多 64 位移位；截断/非法时报错。长度字段超出剩余字节时报错。

#### 解密

```text
keyMaterial = `${uid}${crc}${userKey}`
md5Hex = lowercase hex(MD5(UTF8(keyMaterial)))
key = first 8 ASCII bytes of md5Hex
iv = ASCII "12345678"
cipher = DES-CBC/PKCS7
```

- 用户密钥 trim；空值用默认 `AHzVgmaqV`。
- DES 只取 MD5 十六进制字符串的前 8 个 **ASCII 字节**，不是 digest 的前 8 个
  二进制字节。
- payload 必须非空且长度为 DES 块大小 8 的整数倍。
- 解密失败保留底层 crypto 状态码，用于错误详情。

#### WAV

输出标准 RIFF/WAVE：

```text
"RIFF"
uint32 LE (36 + pcm.length)
"WAVE"
"fmt "
uint32 LE 16
uint16 LE 1             // PCM
uint16 LE 1             // mono
uint32 LE sampleRate
uint32 LE sampleRate*1*2
uint16 LE 2             // block align
uint16 LE 16            // bits
"data"
uint32 LE pcm.length
pcm bytes
```

sampleRate 至少为 1。输出文件由 UI 默认取输入文件 basename + `.wav`。

### 3.9 自由 ADB 指令

全局命令白名单（不需要 `-s`）：

```text
devices connect disconnect pair kill-server start-server
version mdns host-features server-status
```

`reboot` 不在白名单，因此是设备级命令，必须带当前 serial。

规则：

1. 按空格、制表符、换行切 token，不处理引号。
2. 空 token 列表 → 参数为空。
3. 首 token 在全局白名单：原样返回。
4. 否则 targetSerial 存在时前缀 `["-s", targetSerial]`；不存在时返回原 token。

运行条件：

- adb 可用、非 busy、命令非空；
- 投屏/虚拟麦克风中禁止 `kill-server`、无 `-s` 的 `disconnect`、
  `forward` 参数中包含 `--remove-all`；
- 非全局命令还必须 targetSerial 非空。

快捷命令：

| 名称 | 文本 |
|---|---|
| 应用包名 | `shell pm list packages` |
| 前台 Activity | `shell dumpsys activity activities` |
| 屏幕尺寸 | `shell wm size` |
| 系统属性 | `shell getprop` |
| 最近日志 | `shell logcat -d -t 200` |
| 重启设备 | `reboot`（执行前必须确认） |

### 3.10 操作记录

- 内存最多 800 条。
- UI 倒序显示，时间格式 `HH:mm:ss`。
- 导出文本：倒序；每条为
  `[HH:mm:ss] <symbol> <text>`；detail 的每一行前缀四个空格。
- 命令、URI、路径、用户输入和设备原始输出原样保留，不做标点替换。
- `captureLogcatOnLog` 关闭时不得执行 `logcat`，避免部分设备访问 logcat 后断开连接。
- 开启时，成功或失败的记录异步执行
  `-s <serial> shell logcat -d -t 200 -v threadtime`，结果追加到该条记录详情。
- `perform()` 只有目标是当前 serial 的命令启用附加；全局命令、其他 serial
  和命令本身是 `logcat` 时不附加。
- 只允许一个 logcat 读取队列，最多排队 3 条。

---

## 4. 虚拟麦克风

### 4.1 能力检测

`VirtualMicController.detect(app)` 需要当前 `targetSerial`，并且不在 busy 或
`streaming` 状态。目标包先 trim；空包名直接失败。

执行命令（内部 `runAdb` 会前置 `-s <serial>`）：

```text
shell getprop ro.build.version.sdk
shell getprop ro.build.version.release
shell dumpsys package com.android.shell                 // 读取失败可为空
shell dumpsys media.audio_policy                        // 可为空
shell dumpsys package <targetPackage>                   // 可为空
shell id                                                // 可为空
shell ls /vendor/lib/hw/audio.r_submix.default.so       // 可为空
shell ls /vendor/lib64/hw/audio.r_submix.default.so     // 可为空
shell pm check-permission android.permission.MODIFY_AUDIO_ROUTING com.android.shell
```

`runAdb` 在虚拟麦克风检测中只要求 **exit code 0**，不要套用
`adbOutputIndicatesFailure`。原因是 `dumpsys package` 正常正文可能出现
`mFailedPackageNamesPrimary`，按关键词会把正常数据误判为失败。
除 SDK/release 外，上述命令失败时按空字符串处理，继续拼出能力快照。

解析：

- SDK：输出中第一个连续数字。
- release：trim；空字符串用 `"未知"`。
- shell 路由权限：
  1. `dumpsys package com.android.shell` 逐行小写扫描；
  2. 命中 `modify_audio_routing` 时：
     - 本行含 `granted=true` → true；
     - 本行含 `granted=false` → 继续；
  3. 若本行没有结论，扫描该次出现位置后最多 240 个字符，遇到下一个
     `android.permission.` 前若含 `granted=true` → true；
  4. 若 `pm check-permission` 小写输出含 `granted`，也算 true。
- remote submix：策略 dump 小写后包含以下任一即可：
  `r_submix`、`remote_submix`、`remote submix`、
  `audio_device_in_remote_submix`；两个 `ls` 结果小写包含 `r_submix` 也通过。
- shell UID：查找 `uid=`，跳过空格/制表符，取连续数字。
- 目标 UID：小写输出查找 `userid=`，跳过空格/制表符，取连续数字。
- 目标安装：
  - 含 `unable to find package`、`unknown package`、
    `package not found` 任一 → false；
  - 否则含 `package [` 或 `versionname=` → true；
  - 否则 false。
- 所有能力条件见 §1.1。检测期间目标 serial 改变：
  - 回到 `idle`；
  - statusDetail=`目标设备已更换，请再次检测`；
  - 不应用旧快照。

失败原因优先级：

1. `sdkInt < 33`：`目标设备是 Android <release>（SDK <sdk>）；AudioPolicy 注入需要 Android 13+`
2. 无路由权限；
3. 无 r_submix；
4. 目标未安装/读不到；
5. `targetUid <= 0`；
6. 否则可注入。

### 4.2 设备端 helper

资源解析顺序：

1. 环境变量 `TXZ_VMIC_JAR`；
2. `Contents/Resources/txz-vmic.jar`；
3. `Contents/Resources/Resources/txz-vmic.jar`；
4. 当前目录 `Sources/TXZRemote/Resources/txz-vmic.jar`。

每个会话生成 12 位小写十六进制 ID：

```text
id = first 12 chars of UUID without dashes, lowercased
remoteJarPath = /data/local/tmp/txz-vmic-<id>.jar
remotePIDPath = /data/local/tmp/txz-vmic-<id>.pid
socketName = txz_vmic_<id>
```

启动顺序（每一步都必须有界）：

```text
1. adb -s <serial> push <localJar> <remoteJarPath>        timeout 30
2. adb -s <serial> forward tcp:0 localabstract:<socketName> timeout 10
3. stdout trim 后必须是 1..65535 的端口，否则 invalidForwardPort
4. adb -s <serial> shell <shellCommand>，stdout/stderr 合并逐行读取
5. 等待 TXZ_VMIC_READY（15 秒，100 ms 轮询）
6. 连接 127.0.0.1:<port>（10 秒，120 ms 重试）
7. 安装 socket，构造 PCMStreamer 并立即 start()
```

shellCommand 字符串（这是设备端 shell，必须原样拼接）：

```text
echo $$ > <remotePIDPath>; echo TXZ_VMIC_PID=$$;
CLASSPATH=<remoteJarPath> exec app_process /
com.txzremote.vmic.Server --socket <socketName> --uid <targetUid>
```

helper 输出：

- `TXZ_VMIC_PID=<pid>`：记录远端 PID。
- `TXZ_VMIC_READY`：标记 ready；该行也会被去掉，不作为普通日志。
- `TXZ_VMIC_ERROR: ...` / 异常栈打印到 stderr；进程退出。
- `TXZ_VMIC_STOPPED`：正常退出。

READY 等待的原因和残余竞态：

- `adb forward` 的本地监听可能在设备端 `LocalServerSocket` 建立前就接受 TCP；
  先 connect 后写 PCM 会“连接成功但设备端没有接收端”，AudioTrack 约 0.7 秒后
  因 buffer timeout 被移除。
- 应用必须等 `TXZ_VMIC_READY` 再 connect。当前 helper 代码在
  `track.play()` 后、`LocalServerSocket` 创建前打印 READY，因此 READY 与
  LocalServerSocket 之间仍有极小竞态；连接重试不能删。
- `connectWithRetry` 发现 helper 进程已退出要立即报
  `helper 在建立连接前已退出...`，不要继续等满 10 秒。

### 4.3 `Server.java` 精确行为

主参数：

```text
--socket <name>
--uid <targetUid>
```

缺少或 UID<=0 时打印 `TXZ_VMIC_ERROR` 并退出。

反射 AudioPolicy 常量：

```text
MIX_ROLE_INJECTOR = 1
RULE_MATCH_ATTRIBUTE_CAPTURE_PRESET = 1 << 1  // 2
RULE_MATCH_UID = 1 << 2                       // 4
ROUTE_FLAG_LOOP_BACK = 1 << 1                 // 2
SAMPLE_RATE = 48000
CHANNELS = 1 (CHANNEL_IN_MONO)
ENCODING = PCM16
```

构造 mix：

1. 反射 `AudioMixingRule.Builder`。
2. 优先调用 `setTargetMixRole(1)`（MIX_ROLE_INJECTOR）。
3. 若没有该方法，加入 capture preset 规则：

```text
0 DEFAULT
1 MIC
5 CAMCORDER
6 VOICE_RECOGNITION
7 VOICE_COMMUNICATION
9 UNPROCESSED
10 VOICE_PERFORMANCE
```

4. 始终加入 `RULE_MATCH_UID=<targetUid>`。
5. build 出 `AudioMix`，设置：

```text
AudioFormat: 48000 Hz, mono, PCM16
routeFlags: ROUTE_FLAG_LOOP_BACK
```

注册：

```text
AudioPolicy.Builder(context).addMix(mix).build()
AudioManager.registerAudioPolicy(policy)
```

注册结果必须是整数 0，否则失败。通过
`AudioPolicy.createAudioTrackSource(mix)` 创建 AudioTrack，最多 5 次尝试，
每次重试前等待 `10ms << attempt`（10、20、40、80、160 ms）；只接受
`STATE_INITIALIZED`。

`track.play()` 后打印 `TXZ_VMIC_READY`，再创建 `LocalServerSocket(socketName)`，
accept 后循环读取：

- 缓冲区 1920 字节 = 20 ms @ 48 kHz mono PCM16；
- `read` 返回负数退出；0 继续；
- 每个 read 分片写完 `AudioTrack.write`；write<0 抛错；write=0 sleep 2 ms。

finally：

```text
close client
close server
track.stop/release
AudioManager.unregisterAudioPolicy
打印 TXZ_VMIC_STOPPED
退出码 0；失败为 1
```

Android 16 兼容：

- `Workarounds.prepareContext()` 反射 `ActivityThread.systemMain()` /
  `getSystemContext()`；
- 设置 `FakeContext` 包名/opPackageName=`com.android.shell`；
- `ShellApplication` attach 到该 context；
- 尝试替换 `mInitialApplication` 和 `mBoundApplication.appInfo`；
- `FakeContext.getAttributionSource()` 返回 uid 2000、包名
  `com.android.shell` 的 `AttributionSource`。

这是普通 `app_process` Java 程序，不是 APK，不 root；运行身份必须是
`com.android.shell`（uid 2000）。Android 13+ 才具备
`MODIFY_AUDIO_ROUTING`。

### 4.4 PCMStreamer 与持续静音

```text
frameSamples = 960
frameBytes = 1920
interval = 20 ms
leeway = 2 ms
sampleRate = 48000
channels = 1
format = little-endian PCM16
```

- 定时器第一次 deadline 是立即，之后每 20 ms。
- 每个 tick 生成 960 个 Int16，默认全 0。
- 队列中有数据则最多取 960 个；不足部分自动是静音。
- 队列最多保留约 20 秒：
  `48000 * 20 = 960000` samples；超过时从读指针方向丢弃最旧数据。
- 历史已消费且 `readIndex > 96000` 且 `readIndex > pending.length / 2` 时
  压缩数组。
- 每帧 `sendAll`：循环 `send`，EINTR 重试；其他错误失败。
- 写失败只回调一次 `onFailure`，立即停止 timer；调用方必须停止 session、
  清理设备并通知 UI，不能保持假 streaming。
- 每 50 帧调用一次 `onFrames(totalFrames)`（当前 controller 没把该值接到 UI）。
- socket 连接后必须立即送静音，绝不能等选路结果或 TTS。

### 4.5 `VirtualMicController` 生命周期

#### 检测与启动条件

```text
canDetect = !phase.isBusy && !isStreaming
canStart =
  !phase.isBusy &&
  capabilities?.canInject == true &&
  !app.micMuteCovers(targetPackage)
canSpeak =
  phase == streaming &&
  session != nil &&
  !isSynthesizing &&
  !app.micMuteCovers(targetPackage)
canReapplyMix =
  phase == streaming && !isReapplyingMix && session != nil
```

`start()` 另外检查：

- adb 可用；
- `targetSerial` 存在；
- `capabilities.targetUid` 存在；
- `capabilitiesSerial == targetSerial`；
- 目标/整机麦克风未静音；
- jar 可读；
- `acquireBusy()` 成功。

任何检查失败都要进入合适的 failed 状态（缺能力/设备变化/静音/jar 缺失），
不能创建 session。

#### 启动状态转换

```text
phase = starting
app.setVirtualMicActive(true, serial)
session = new VirtualMicSession(serial, uid, jar)
startToken = UUID

async:
  session.start()
  app.releaseBusy()
  if startToken changed: session.stop(); return
  startToken = nil
  success:
    app.setVirtualMicActive(true, serial)
    status = 正在重启目标应用
    async setup:
      if session still current && app.acquireBusy():
        if isolateDeviceMicrophone:
          sensor_privacy enable
          if fail -> setupFailure, do not restart target
        else setupFailure = nil
        if setupFailure == nil:
          restartTargetUntilStable(serial, package, app)
          failure here is only a WARNING/note, not a hard start failure
        app.releaseBusy()
      if setupFailure:
        session.stop(); session=nil; stop route monitor;
        app.setVirtualMicActive(false); phase=failed(setupFailure)
      else:
        phase=streaming
        startRouteMonitor(...)
  failure:
    session.stop(); session=nil; route monitor stop;
    app.setVirtualMicActive(false); phase=failed(error)
```

重要边界：

- 若 setup 阶段 `app.acquireBusy()` 失败，源码会跳过“隔离 + 重启目标应用”，
  但仍进入 streaming。移植时应保留当前行为或明确改为失败/排队；不能悄悄
  声称已经重启。
- 只有 sensor_privacy 屏蔽失败会中止本次启动；目标应用重启失败只记录警告，
  会话仍进入 streaming。
- `stop()` 在启动中调用会使 `startToken` 失效，晚到的启动结果必须 stop 掉。

#### `speak(text)`

```text
trim 文本；空文本设置错误，返回
isSynthesizing=true
status=正在合成语音
async:
  samples = EdgeTTSClient.synthesize(text, selectedVoice)
  if session changed: isSynthesizing=false; return
  if micMuteCovers: 不发送，设置错误
  session.enqueue(VirtualMicPad.wrap(samples))
  sentAudioSeconds += samples.length / 48000
  isSynthesizing=false
```

`canSpeak` 期间再次发送会被拒绝；没有多句队列/取消/打断。

#### `preview(text)`

- 单独合成 MP3；
- generation 计数，新试听/取消会使旧任务结果失效；
- 本机用音频播放器播放，不走设备；
- 失败只记录错误，不影响设备注入。

#### `stop()`

- 停止 route monitor，routingState=`unknown`。
- 若有 session：
  - `startToken=nil`、`isSynthesizing=false`、phase=stopping；
  - 异步 session.stop；
  - 恢复物理麦克风；
  - `app.setVirtualMicActive(false)`，phase=idle。
- 没有 session：清 active、idle；若仍存在隔离记录，异步恢复。

#### 退出

`stopForTermination`：

1. invalidate start token、取消试听/合成、停止 route monitor；
2. `session.stop()`；
3. 用 session serial 或 pending serial 恢复 sensor_privacy，超时 4 秒；
4. 清 `virtualMicActive`。

### 4.6 目标应用重启稳定性

`restartTargetUntilStable(serial, package, attempts=3, stableSeconds=14)`：

每轮：

```text
adb -s <serial> shell am force-stop <package>
sleep 1s
adb -s <serial> shell cmd package resolve-activity --brief <package>
取输出最后一行非空且包含 "/" 的组件；没有则失败
adb -s <serial> shell am start -n <component>
```

启动后的存活检查：

- deadline = 当前时间 + `stableSeconds + 20` 秒；
- 每 2 秒执行：

```text
adb -s <serial> shell ps -A -o PID,NAME
```

- 最后一段 token 精确等于目标 package 才算 alive；排除 `:service` 子进程。
- 进程连续 alive 达到 14 秒才算成功；中间掉线会把 aliveSince 重置。
- 最多 3 轮；全失败抛超时错误，提示
  `目标应用启动后反复崩溃（InitVocabCompiler / MDS 初始化）...`。

不能改成 `monkey` 等 idle；冷启动慢时会卡住。设计目标是让目标应用在已经注册
注入 mix 之后重新打开 `AudioRecord`。

### 4.7 录音选路

`recordRouting()` 每次：

```text
adb -s <serial> shell dumpsys media.audio_policy  timeout 10
```

只以 exit code 0 判断；失败返回空数组，让轮询继续。

解析：

1. 从 `Inputs (` 后开始；截到 `Total Effects` 前；找不到结束则取到末尾。
2. `device` 初始 `UNKNOWN`。
3. 行 trim 后：
   - 若同时包含 `Port ID:` 和 `; 0x`，视为新输入块，device 重置 `UNKNOWN`；
   - 含 `Devices: `：device = 其后 trim 的整段，继续；
   - 客户端行必须含 `Session ID: `、`; uid `、`; State: `；
   - `uid` 段 trim 后转数字，必须等于 targetUid；
   - session 段为 `Session ID:` 与 `; uid` 之间，trim ` ` 和 `;` 后转数字；
   - state 为 `; State: ` 后 trim；
   - 每个匹配生成 `VirtualMicRecord(session, device, state)`。
4. 状态优先级（严格）：

```text
active remote submix
active physical (任意其他 active)
inactive remote submix
任意记录 -> physical
无记录 -> noRecord
```

轮询：

- 启动后第一次等 1 秒，之后每 3 秒。
- 只有状态变化时才更新 routingState/statusDetail 并写日志。
- 不能只看一次；AudioRecord 可能因 mix 变化短暂回退物理麦后重建。

### 4.8 重新选路 `reapplyMix`

前提：streaming、session 存在、未在重新注册、serial 与能力快照一致。

```text
acquireBusy
isReapplyingMix=true
oldSession.stop()
若 session 仍是 oldSession：
  session=nil
  stopRouteMonitor
  创建 newSession（不重启目标应用）
  session=newSession
  newSession.start()
  成功后 setVirtualMicActive(true, serial)、phase=streaming、
  重新启动 route monitor
  失败则 stop newSession、清 session、setVirtualMicActive(false)、
  phase=failed
释放 busy / isReapplyingMix
```

实测注册后在约 2 秒内 APM 会把已打开录音拉到 `AUDIO_DEVICE_IN_REMOTE_SUBMIX`；
重新注册期间 PCM 会短暂中断，但不应停止持续静音。

### 4.9 物理麦克风隔离

命令（同一序列用于开/关）：

```text
["-s", serial, "shell", "cmd", "sensor_privacy",
 enabled ? "enable" : "disable", "0", "microphone"] timeout 10
```

失败条件：

- exit code 非 0；
- 合并输出匹配 `adbOutputIndicatesFailure`；
- 小写输出含 `unknown command`、`not supported`、`unsupported`。

启动：

- 在 mix ready 后、目标应用重启前执行 enable；
- 成功后 `micIsolationActive=true`，把 serial 写入
  `virtualMicMicIsolationPendingSerial`；
- 失败则本次启动失败并清理 session，不得假装已隔离。

停止/退出：

- 调 disable；成功后清 active、pending、error；
- 失败则保留 pending serial，界面显示“设备收音恢复失败”，提供手动恢复；
- 下次应用启动 6 秒后或用户打开语音注入页时调用
  `restorePendingMicIsolation`，只在目标 serial 在线、非 busy、无 session 时补恢复；
- 手动恢复也调用同一 disable 命令。

运行中切换开关：

- 记录用户偏好并持久化；
- streaming 或有 active/pending 时立即执行命令；
- 没有可用设备则回滚偏好并报错；
- 失败时开关回滚到与真实设备状态一致的方向。

### 4.10 session 停止与异常清理

`VirtualMicSession.stop()` 的顺序：

1. stderr/stdout 读取继续工作的前提下标记 stopped；
2. `streamer.stop()`、streamer=nil；
3. shutdown/close socket；
4. server Process `terminate()`；
5. 有 forward port：

```text
["-s", serial, "forward", "--remove", "tcp:<port>"] timeout 3
```

6. 有远端 PID：

```text
["-s", serial, "shell", "kill", "-9", "<pid>"] timeout 2
```

7. 删除远端文件：

```text
["-s", serial, "shell", "rm", "-f", remoteJarPath, remotePIDPath] timeout 3
```

清理失败不应导致无限等待；应用退出路径必须保留有界超时。设备端 helper 自身
finally 也会释放 track、注销 policy；主机仍要负责 forward/远端文件/进程清理。

---

## 5. Edge TTS：音色、WebSocket、令牌、PCM

### 5.1 音色目录

默认：`zh-CN-XiaoxiaoNeural`。

| voice ID | 名称 | 性别 | 风格 |
|---|---|---|---|
| `zh-CN-XiaoxiaoNeural` | 晓晓 | 女 | 温暖自然 |
| `zh-CN-XiaoyiNeural` | 晓伊 | 女 | 活泼 |
| `zh-CN-YunxiNeural` | 云希 | 男 | 阳光 |
| `zh-CN-YunjianNeural` | 云健 | 男 | 沉稳 |
| `zh-CN-YunyangNeural` | 云扬 | 男 | 新闻 |
| `zh-CN-YunxiaNeural` | 云夏 | 男 | 少年 |
| `zh-CN-liaoning-XiaobeiNeural` | 晓北 | 女 | 东北话 |
| `zh-CN-shaanxi-XiaoniNeural` | 晓妮 | 女 | 陕西话 |

`voice(id)`：找不到/空值回退默认音色。

### 5.2 WebSocket 端点与请求头

```text
endpoint = wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1
outputFormat = audio-24khz-48kbitrate-mono-mp3
```

Query 参数：

```text
TrustedClientToken = EdgeTTSToken.trustedClientToken
ConnectionId       = UUID without '-' lowercased
Sec-MS-GEC         = EdgeTTSToken.value()
Sec-MS-GEC-Version = EdgeTTSToken.clientVersion
```

HTTP 头：

```text
Pragma: no-cache
Cache-Control: no-cache
Origin: chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold
User-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64)
            AppleWebKit/537.36 (KHTML, like Gecko)
            Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0
Accept-Language: en-US,en;q=0.9
Cookie: muid=<UUID without '-' UPPERCASED>;
```

超时：

```text
URLRequest.timeoutInterval = 20
URLSession request timeout   = 20
resource timeout             = 30
```

### 5.3 发送帧

先发送 `speech.config` 文本帧：

```text
X-Timestamp:<edge timestamp>
Content-Type:application/json; charset=utf-8
Path:speech.config

{"context":{"synthesis":{"audio":{"metadataoptions":{
  "sentenceBoundaryEnabled":"false",
  "wordBoundaryEnabled":"false"
},"outputFormat":"audio-24khz-48kbitrate-mono-mp3"}}}}
```

`edgeTimestamp()` 使用：

```text
Locale en_US_POSIX, TimeZone GMT
format: EEE MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'
```

再发送 SSML 文本帧：

```text
X-RequestId:<UUID without '-' lowercased>
Content-Type:application/ssml+xml
X-Timestamp:<edgeTimestamp>Z
Path:ssml

<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'><voice name='<voice.id>'><prosody pitch='+0Hz' rate='+0%' volume='+0%'><escaped text></prosody></voice></speak>
```

文本 trim；XML 转义：

```text
& -> &amp;
< -> &lt;
> -> &gt;
' -> &apos;
" -> &quot;
丢弃控制字符 0x00..0x08, 0x0B, 0x0C, 0x0E..0x1F
```

### 5.4 接收

- 文本帧包含 `Path:turn.end`：如果 audio 为空报 emptyAudio，否则返回 MP3。
- 文本帧包含 `Path:error` 或 `"error"`：服务错误，详情取前 200 字符。
- 二进制帧：

```text
big-endian uint16 headerLength (offset 0..1)
header = UTF8(bytes[2..2+headerLength))
payload = bytes[2+headerLength..]
if header contains "Path:audio": append payload to audio
```

- 结束时 `socket.cancel(.normalClosure)`，session invalidate。

### 5.5 `Sec-MS-GEC` 令牌

这是自定义、非标准算法，**不能替换成普通 SHA-256 库**。下面是移植所需
关键常量与流程；必须逐项保留 32 位无符号回绕。

#### 顶层输出

```text
value(timestampSeconds):
  salt = saltString(timestampSeconds)
  bytes = UTF8(salt)
  digest = customSha256Digest(bytes)
  (a, b) = cs64Digest(bytes, digest)
  return hexLE32(a, b) + "-" + uppercaseHex(digest)
```

`hexLE32(a,b)`：a、b 各输出 4 字节 little-endian，共 16 个十六进制字符；
每个字节两位大写。

#### Salt

```text
seconds = floor(timestampSeconds) + 11_644_473_600
rounded = seconds - (seconds mod 300)
salt = String(rounded * 10_000_000) + trustedClientToken
trustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4"
clientVersion = "2-143.0.3650.75"
```

#### `customSha256Digest`

预置常量：

```text
sha256Initial = [
  0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A,
  0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19
]

sha256State = [
  0xFD9FBEA2, 0x91243CE7, 0xBE499094, 0xCD2E1E0A,
  0x6C006F49, 0x04BD35AB, 0xFEB0A7E4, 0x03EFFBD2
]

sha256Schedule = [
  0xEB24BF9E, 0x1558691F, 0xA0C09EE2, 0x0CFA32BA,
  0xA622EE8C, 0xD1DD9491, 0xC0DD25A0, 0xF9E70AB6,
  0xF0C31573, 0x7058CE4E, 0x7188E606, 0x00E5AB33,
  0xD258B060, 0x72766564
]

sha256RoundConstants = [
  0x428A2F98, 0x71374491, 0xB5C0FBCF, 0xE9B5DBA5,
  0x3956C25B, 0x59F111F1, 0x923F82A4, 0xAB1C5ED5,
  0xD807AA98, 0x12835B01, 0x243185BE, 0x550C7DC3,
  0x72BE5D74, 0x80DEB1FE, 0x9BDC06A7, 0xC19BF174,
  0xE49B69C1, 0xEFBE4786, 0x0FC19DC6, 0x240CA1CC,
  0x2DE92C6F, 0x4A7484AA, 0x5CB0A9DC, 0x76F988DA,
  0x983E5152, 0xA831C66D, 0xB00327C8, 0xBF597FC7,
  0xC6E00BF3, 0xD5A79147, 0x06CA6351, 0x14292967,
  0x27B70A85, 0x2E1B2138, 0x4D2C6DFC, 0x53380D13,
  0x650A7354, 0x766A0ABB, 0x81C2C92E, 0x92722C85,
  0xA2BFE8A1, 0xA81A664B, 0xC24B8B70, 0xC76C51A3,
  0xD192E819, 0xD6990624, 0xF40E3585, 0x106AA070,
  0x19A4C116, 0x1E376C08, 0x2748774C, 0x34B0BCB5,
  0x391C0CB3, 0x4ED8AA4A, 0x5B9CCA4F, 0x682E6FF3,
  0x748F82EE, 0x78A5636F, 0x84C87814, 0x8CC70208,
  0x90BEFFFA, 0xA4506CEB, 0xBEF9A3F7, 0xC67178F2
]

sha256Adjustment = 0xC9DC06A7
sha256BlockConstants = roundConstants[0..14]
                     + [sha256Adjustment]
                     + roundConstants[15..64]
sha256Sigma0Adjustment = 0x059C0B80
sha256Sigma1Adjustment = 0x000B92C0
```

辅助函数：

```text
rotr(v,n) = (v >> n) | (v << (32-n))          // uint32, wrapped
sigma0(v) = (v>>7)^(v<<25)^(v>>18)^(v<<14)^(v>>3)
sigma1(v) = (v>>17)^(v<<15)^(v>>19)^(v<<13)^(v>>10)
```

`sha256Rounds(state, words, firstRound)`：

```text
constants = firstRound==14 ? sha256BlockConstants : sha256RoundConstants
a..h = state
for index in firstRound..<64:
  S1 = rotr(e,6) ^ rotr(e,11) ^ rotr(e,25)
  ch = (e & f) ^ (~e & g)
  temp1 = h + S1 + ch + constants[index] + words[index]  // uint32
  S0 = rotr(a,2) ^ rotr(a,13) ^ rotr(a,22)
  maj = (a & b) ^ (a & c) ^ (b & c)
  temp2 = S0 + maj
  h=g; g=f; f=e; e=d+temp1; d=c; c=b; b=a; a=temp1+temp2
return [a,b,c,d,e,f,g,h]
```

`expandSchedule(words, firstWord=16)`：

```text
for index in firstWord..<64:
  x=words[index-2]; y=words[index-15]
  s1=(x>>17)^(x<<15)^(x>>19)^(x<<13)^(x>>10)
  s0=(y>>7)^(y<<25)^(y>>18)^(y<<14)^(y>>3)
  append(s1 + words[index-7] + s0 + words[index-16])
```

`sha256Init(salt[0..7])`：

```text
words = 14 zero uint32
append bigEndian24(salt, 0)
append bigEndian32(salt, 3)
for index 16..<30:
  value = sha256Schedule[index-16]
  if index-2 >= 14:
    s1 = sigma1(words[index-2])
    value += index==16 ? (s1 ^ 0x000B92C0) : s1
  if index-7 >= 14: value += words[index-7]
  if index-15 >= 14:
    s0 = sigma0(words[index-15])
    value += index==29 ? (s0 ^ 0x059C0B80) : s0
  append(value)
append(
  sigma1(words[28]) + words[23] + sigma0(words[15]) + words[14]
  + 0xC9DC06A7 - 0xE9B5DBA5
)
expandSchedule(words, firstWord=31)
working = sha256Rounds(sha256State, words, firstRound=14)
return zip(sha256Initial, working).map((a,b) => a + b)
```

`customSha256Digest(salt)`：

```text
length = 57 + salt.length
padded = salt.slice(7)
padded.push(0x80)
padded += zeros(positiveModulo(55 - length, 64))
append big-endian uint64(length * 8) as 8 bytes
state = sha256Init(salt.slice(0,7))
for each 64-byte block:
  words = 16 big-endian uint32
  expandSchedule(words)
  working = sha256Rounds(state, words, 0)
  state = state + working (uint32 wrapped)
return concatenated big-endian bytes of state[0..8]
```

#### CS64 digest

```text
cs64Coefficients = [
  [0xE82E91B1,0xB32700D0], [0x44DE24C6,0x88DFF51D],
  [0x3BEB65BC,0x29514038], [0xC89C5933,0xB328CBDF],
  [0x8D1EC211,0xD405B4D5], [0x314EF5D5,0x26E55F3C],
  [0xE92491B1,0x607801C6], [0xF0A5B9D5,0x82B2C1FB],
  [0x06064CF3,0xFA51A3DA], [0xDA79FA60,0x207CC464],
  [0xBED20560,0x3C3C74F3], [0x89F9C9F8,0xD2D14B61],
  [0x35FA38C6,0xBB04A2C1], [0xCB49E3C6,0xC5626167]
]
cs64Factor = 0x82893933
cs64Adjustment0 = 0xF2F90B1A
cs64Adjustment1 = 0x0B1A0000

rol16(v) = (v << 16) | (v >> 16)        // uint32
keyA = littleEndian32(digest,0) | 1
keyB = littleEndian32(digest,4) | 1
factors = [keyA*cs64Factor, keyB*cs64Factor]

terms = coefficients.map((c,i) => c[0] * factors[i % 2])
offsets = coefficients.map(c => c[1])

words = littleEndianWordsEven(salt)
  // bytes = [0] + salt; zero-pad to 4-byte multiple;
  // group little-endian; if odd word count append 0.

for (word,index) in words:
  term = word * (index even ? keyA : keyB)
  offset = rol16(word) * (index even ? 0xEF0569FB : 0xC31713DB)
  if index == 0:
    term += cs64Adjustment0 * factors[0]
    offset += cs64Adjustment1
  append term to terms; append offset to offsets

swapAcc=0; swapLast=0; state=0; acc=0
for index in 0,2,4,...:
  x=terms[index]; y=terms[index+1]
  t=rol16(offsets[index]+x); q=t*0x76F50F34
  swapAcc += rol16(q)*0xC3EFEA97 + q
  t=rol16(offsets[index+1]+y); q=t*0x1881CE3C
  swapLast = rol16(q)*0x35BD1EC9 + q
  swapAcc += swapLast

  state = state*keyA + x
  state = rol16(state)*0xCF98B111
  state = rol16(state)*0x87085B9F
  state = rol16(state)*0x12CEB96D
  state = rol16(state)*0x257E1D83
  acc += state

  t = state*keyB + y
  t = rol16(t)*0xA27416F5
  t = rol16(t)*0xD38396FF
  state = rol16(rol16(t)*0x7C932B89)*0xBFA49F69
  acc += state

return [swapLast ^ state, swapAcc ^ acc]
```

所有 `*`、`+`、`-` 在 uint32 上回绕。`littleEndian32` 从 digest 偏移 0/4
读取。

#### 固定测试向量

```text
value(0)          = 52BC7A17B50DFEC9-28C4394775C8751CD2F6859C030C06DB1489ACAB3B3A7651831FC26895177ED6
value(1700000000) = 2CD23A2CA0B2595A-F3C846C370E05F9CC83ACC5F995C5F5D87A4D0F14CE8936A0F902E64099E38A2
value(1762800000) = C4CCAE68AFC68D7B-D52D8B66E2ED15BD2476AC6D620EC16F20E3156DE3BE31CD3D4E4811DA7A2F64
```

### 5.6 MP3 → 48 kHz mono PCM16

1. 服务返回 `audio-24khz-48kbitrate-mono-mp3`。
2. 将 MP3 写临时文件，使用系统音频文件解码器逐块读取；正常 EOF 错误码
   macOS 为 `-39`，不能当失败。
3. 对每个源 buffer：
   - 目标格式：48000 Hz、单声道、interleaved Int16；
   - 目标帧容量 =
     `floor(source.frameLength * 48000 / source.sampleRate) + 4096`；
   - 用 AVAudioConverter 转换；状态 `.error` 报错；
   - 追加转换后的 Int16 samples。
4. 所有 buffer 结束后以 end-of-stream 再 drain 一个 4096 帧缓冲。
5. 结果为空 → `emptyAudio`。
6. 前后静音：

```text
lead = 48000 * 120 / 1000 = 5760 samples
tail = 48000 * 300 / 1000 = 14400 samples
wrapped = lead zeros + samples + tail zeros
```

Windows 等价解码应使用 MP3 解码库/ffmpeg，但必须输出 48 kHz、mono、PCM16，
并保留 120/300 ms 静音包络。TTS 合成失败不能静默回退到系统离线语音。

### 5.7 TTS 错误映射

| 类型 | 触发 | 用户可见文案 |
|---|---|---|
| `emptyText` | trim 后文本为空 | `请输入语音文本` |
| `network(detail)` | URLSession/WebSocket 普通网络失败 | `无法连接语音服务\n<detail>` |
| `service(detail)` | `Path:error`、响应含 `"error"` | `语音服务出错\n<detail>` |
| `emptyAudio` | turn.end 时无音频或解码后为空 | `语音服务未返回音频` |
| `decode(detail)` | 临时 MP3/解码/转换失败 | `合成音频解码失败\n<detail>` |
| HTTP 握手拒绝 | `URLError.badServerResponse` | `语音服务出错\n握手被拒绝；Edge TTS 令牌可能已更新` |

服务错误详情取响应文本前 200 字符。合成失败后必须清除 `isSynthesizing`，
记录 `lastError`，并允许用户重试；不能把半截音频送入虚拟麦克风。

---

## 6. 投屏：scrcpy 5.0.1 协议

### 6.1 资源与常量

```text
serverVersion = "5.0.1"
h264CodecID = 0x68323634  // ASCII "h264"
```

scrcpy server 资源解析顺序：

1. 环境变量 `SCRCPY_SERVER_PATH`；
2. `Contents/Resources/scrcpy-server`；
3. `Contents/Resources/Resources/scrcpy-server`；
4. 当前目录 `Sources/TXZRemote/Resources/scrcpy-server`。

每次会话：

```text
scid = random integer in 1...0x7FFFFFFF
socketName = "scrcpy_%08x" % scid
remoteJarPath = /data/local/tmp/txz-scrcpy-%08x.jar
remotePIDPath = /data/local/tmp/txz-scrcpy-%08x.pid
```

### 6.2 server 参数

`serverArguments(scid, control, maxSize=1920, maxFPS=60, bitRate=8000000)`：

```text
scid=<8 lowercase hex>
log_level=warn
tunnel_forward=true
video=true
audio=false
control=<true|false>
video_codec=h264
max_size=<max(240,maxSize)>
max_fps=<max(1,maxFPS)>
video_bit_rate=<max(1,bitRate)>
cleanup=true
power_on=false
clipboard_autosync=false
```

`control` 默认必须 false；用户打开控制后变成 true，并重启会话。

### 6.3 启动与握手

```text
1. adb -s <serial> push <server> <remoteJarPath> timeout 30
2. adb -s <serial> forward tcp:0 localabstract:<socketName> timeout 10
3. 端口必须 1..65535
4. 启动设备端进程
5. 连接视频 socket
6. control=true 时连接 control socket
7. 读握手
8. 安装 socket，开始读循环
```

设备端 shellCommand（单个字符串）：

```text
echo $$ > <remotePIDPath>; echo TXZ_SCRCPY_PID=$$;
CLASSPATH=<remoteJarPath> exec app_process /
com.genymobile.scrcpy.Server 5.0.1
<arguments joined by spaces>
```

`ScrcpySession.runADB` 对每条 ADB 命令要求 exit code 0，并额外拒绝
`AppState.adbOutputIndicatesFailure(combined)` 命中的输出；这与虚拟麦克风检测
内部“只看退出码”的策略不同。

stdout/stderr 合并逐行读取：

- `TXZ_SCRCPY_PID=<pid>` 记录 PID；
- 其他行交给日志。

#### 视频连接

- 12 秒整体 deadline；
- 每 120 ms 重试一次；
- 连接后先读 1 字节 dummy，必须为 `0`；
- 读不到/值错误关闭 fd 重试；
- 超时报 `等待设备端视频连接`。

#### 控制连接

- `control=true` 才建立；
- 5 秒整体 deadline；
- 每 80 ms 重试；
- 不读握手字节。

#### 握手

```text
1. 64 字节设备名（UTF-8，trim NUL）
2. 4 字节 codec，big-endian uint32
3. codec 必须等于 0x68323634，否则 unsupportedCodec
4. 12 字节 session packet
5. 必须解析为 session，取 width/height
```

### 6.4 视频包 12 字节头

#### Session 包

最高位 `1<<63` 为 1：

```text
isSession=true
width  = uint32 BE at offset 4
height = uint32 BE at offset 8
```

宽高必须 >0。收到 session 包时：

- 更新视频尺寸；
- reset 主/监控两个 renderer；
- 触发 `onSessionSize`。

#### Media 包

最高位为 0：

```text
flagsPTS = uint64 BE at offset 0
isConfig  = flagsPTS & (1<<62) != 0
isKeyFrame= flagsPTS & (1<<61) != 0
pts       = flagsPTS & ((1<<61)-1)
payloadLength = uint32 BE at offset 8
```

payloadLength 必须 >0；读循环拒绝大于 16 MiB 的包。

### 6.5 H.264 处理

payload 是 Annex-B：

- 起始码支持 `00 00 00 01` 或 `00 00 01`；
- 每个 NAL 末尾去掉连续 `0x00` padding；
- 空 NAL 不输出。

参数集：

- NAL type = `firstByte & 0x1F`；
- 7 = SPS，8 = PPS；
- 任一参数集变化，更新 SPS/PPS 并重建解码器；
- decoder 用 4 字节 AVCC 长度前缀；
- config 包只更新参数集，不送帧。

等待关键帧：

- `waitingForKeyFrame` 初始 true；
- 没有 format description 时继续等待；
- 非 keyframe 且不含 IDR 时丢弃；
- keyframe 或任一 NAL type 5（IDR）可解除等待；
- 解码器 not ready for more media data：
  - flush；
  - 丢弃整个压缩帧；
  - 重新等待关键帧；
  - 不排队制造延迟。

送帧：

- 过滤 SPS/PPS；
- 把其余 NAL 用 4 字节 BE 长度前缀拼接；
- 非关键帧标记 notSync；关键帧/含 IDR 标记 sync；
- `DisplayImmediately=true`；
- 首帧成功 enqueue 才回调 `onFirstFrame` 一次；
- 时间戳可使用本机单调时钟；若当前时间不大于上一帧，则加 1/60 秒。

### 6.6 Control socket 编码

所有整数均为 **big-endian**。写 control 必须串行、处理 partial write 和 EINTR。

#### 触摸（32 字节）

```text
offset  value
0       uint8  type = 2
1       uint8  action: down=0, up=1, move=2
2       uint64 pointerId
10      int32  x
14      int32  y
18      uint16 videoWidth
20      uint16 videoHeight
22      uint16 pressure: up=0, down/move=0xFFFF
24      int32  buttons = 1
28      int32  actionButton: down/move=1, up=0
```

控制器始终使用 pointerId=1；坐标由几何映射后四舍五入。

#### 滚轮（21 字节）

```text
0   uint8  type = 3
1   int32  x
5   int32  y
9   uint16 videoWidth
11  uint16 videoHeight
13  int16  horizontal
15  int16  vertical
17  int32  buttons = 0
```

浮点滚动量先 clamp 到 `[-16, 16]`，再乘 2048 并四舍五入，转 int16。
测试：`-16` → `0x8000`。

#### 键盘（14 字节）

```text
0   uint8  type = 0
1   uint8  action: down=0, up=1
2   int32  keycode
6   int32  repeatCount
10  int32  metaState
```

#### 文本（1 + 4 + UTF-8）

```text
0   uint8  type = 1
1   uint32 big-endian UTF-8 byte length
5   bytes
```

最大 300 字节。超长时裁到 300，再不断去掉末尾字节直到是合法 UTF-8。

#### 返回键旧式包

Back/Esc 使用：

```text
[4, action]  // type 4, action down=0/up=1
```

控制器对 Back 发送 down 和 up 两个包。

### 6.7 macOS 键码到 Android keycode

`MirrorKeyboard` 映射（Windows 重写需按自身键码重建，但 Android 终点不变）：

| macOS keyCode | RemoteKey | Android |
|---:|---|---:|
| 36, 76 | enter | 66 |
| 48 | tab | 61 |
| 51 | backspace | 67 |
| 53 | escape/back | 4 |
| 117 | forwardDelete | 112 |
| 123 | left | 21 |
| 124 | right | 22 |
| 125 | down | 20 |
| 126 | up | 19 |
| 115 | home | 122 |
| 119 | end | 123 |
| 116 | pageUp | 92 |
| 121 | pageDown | 93 |
| 114 | insert | 124 |
| 122 | function | 131 |
| 120 | function | 132 |
| 99 | function | 133 |
| 118 | function | 134 |
| 96 | function | 135 |
| 97 | function | 136 |
| 98 | function | 137 |
| 100 | function | 138 |
| 101 | function | 139 |
| 109 | function | 140 |
| 103 | function | 141 |
| 111 | function | 142 |

按键处理：

- Command 修饰的键盘事件交给本机快捷键，不送设备；
- Control/Option 修饰的字符不送设备；
- 特殊键发送 keycode down + up；
- 普通字符若没有控制字符，整段 `event.characters` 作为 text 消息发送；
- 未映射字符不自行猜测 Android keycode。

### 6.8 坐标映射

视口为 top-left origin：

```text
scale = min(viewW/videoW, viewH/videoH)
rectW = videoW*scale
rectH = videoH*scale
rectX = (viewW-rectW)/2
rectY = (viewH-rectH)/2

点不在 videoRect 内：
  默认返回 null，不发送触摸；
  clampingToVideo=true 时先夹到 rect。

x = clamp((p.x-rectX)/rectW*videoW, 0, videoW-1)
y = clamp((p.y-rectY)/rectH*videoH, 0, videoH-1)
```

拖拽/抬起允许夹紧；按下和滚轮默认必须落在视频区域内。

### 6.9 `ScreenMirrorController` 状态机

#### `start(app)`

- `canStart`：非切换设备，phase 为 idle/failed。
- targetSerial 必须存在；否则 failed。
- `acquireBusy()` 成功后：
  - `holdsSetupBusy=true`；
  - `setScreenMirrorActive(true, serial)` 固定目标；
  - 清首帧、尺寸、快照、pointer；
  - phase=starting；
  - 创建 session（主 renderer + 监控 renderer）。
- session.start 在 detached task 中执行。
- 完成后释放 setup busy；如果用户已 stop，则清理并回 idle。
- start 成功：phase=waitingForVideo；失败：idle/failed、清 active、reset renderer。
- 首帧回调：phase=streaming，firstFrameReceived=true。

#### `stop(app)`

先抓当前显示帧（主 renderer 失败则监控 renderer），再：

- starting：`stopRequested=true`、phase=stopping、取消 startJob。
- waiting/streaming：phase=stopping，启动 stopTask，await session.stop；完成后清
  active、reset renderer、idle。
- idle/failed：只清 active。

`stopAndWait` 最多 15 秒；用户切换设备时不允许 stop 触发重启。

#### 控制开关

- `setControlEnabled` 改内存并持久化。
- 若当前在 streaming/waiting，设置 `restartAfterStop=true` 后 stop；stop 完成
  自动 start 新会话。
- starting/stopping 时不能切换控制模式。

#### 断线

- session 非主动停止时回调 `onTerminated(message)`；
- 先抓最后一帧并做高斯模糊（半径 24，取显示中的 pixel buffer）；
- 清 session、firstFrame、videoSize、renderers；
- phase=failed(message)，显示断线覆盖层；
- 清理任务串行执行 session.stop，避免和上一轮清理交叉。
- 从未收到画面时覆盖层为纯黑。

#### `shutdownAndWait`

应用退出时：

1. 取消并等待 startJob；
2. 等待已有 stopJob；
3. 对 active session 执行 stop；
4. 等待终止清理任务；
5. 清空所有状态、reset renderer、release busy、清 `screenMirrorActive`。

#### `ScrcpySession.cleanup`

停止/失败清理顺序：

1. `markStopped`：设置 stopped；shutdown video/control socket；terminate server。
2. 同步等待 video/control 队列离开，再关闭 fd，避免 fd 被复用。
3. 取 server process：运行则 terminate，最多等 1.5 秒，仍运行则 interrupt；
   清 readabilityHandler。
4. 并行执行：
   - 有 PID：`adb -s <serial> shell kill <pid>` timeout 5；
   - 有 port：`adb -s <serial> forward --remove tcp:<port>` timeout 5；
   - `adb -s <serial> shell rm -f <jar> <pid>` timeout 5。

`ScreenMirrorController` 仍保留主/监控两个 renderer；同一批 H.264 packet 同时
送入两路，绝不能让两个视图共用同一个解码层。

---

## 7. 位置模拟（Android test provider）

### 7.1 默认与 UI 业务状态

- 默认 provider：`gps`。
- 默认精度文本：`5` 米。
- 可接受精度：有限数且 `[1, 1000]`。
- 默认地图中心：纬度 35.8617、经度 104.1954。
- 上次选点持久化键：`mockLocationLastPlace`；有效坐标会在下次打开位置页时恢复。
- 选中点变化时持久化 `MockLocationPlace`，不是只持久化坐标。
- 搜索框结果最多展示 6 个（业务层搜索仍可返回更多，UI 截断）。
- 地图点选先创建临时 place：

```text
name = "地图选点"
address = coordinate.formatted
```

  然后做反向地理编码；若成功，name 取 placemark.name（空则地图选点），
  address 取 name/locality/subLocality/thoroughfare/subThoroughfare 去空、去相邻重复后
  用空格连接；失败保留临时值。
- 反向地址查询使用 generation token；取消或新选点后旧结果不能覆盖新结果。

### 7.2 精确定位命令

所有命令都前置：

```text
["-s", serial, "shell"]
```

| 操作 | 完整参数 |
|---|---|
| 查询定位总开关 | `cmd location is-location-enabled` |
| 设置定位总开关 | `cmd location set-location-enabled true` / `false` |
| 查询 shell AppOps | `appops get 2000 android:mock_location` |
| 设置 shell AppOps | `appops set 2000 android:mock_location <mode>` |
| 添加 test provider | `cmd location providers add-test-provider <gps/fused>` |
| 设置 provider 启用 | `cmd location providers set-test-provider-enabled <gps/fused> true/false` |
| 写位置 | `cmd location providers set-test-provider-location <gps/fused> --location <lat,lon> --accuracy <x.x>` |
| 删除 provider | `cmd location providers remove-test-provider <gps/fused>` |

坐标和精度使用 POSIX 固定格式：

```text
coordinate.formatted = %.7f,%.7f
accuracy = %.1f
```

例：

```text
-s S shell cmd location providers set-test-provider-location gps \
  --location 31.2304000,121.4737000 --accuracy 5.0
```

校验和解析：

- SDK 支持：`getprop ro.build.version.sdk` 输出第一个整数；`>=31` 支持；
  读不到整数时不预判失败（源码返回 true）。
- `is-location-enabled` 输出首个 token 小写为 `true`/`false`；其他为 nil。
- `appops get` 输出逐行查找 `MOCK_LOCATION:`，取其后的第一个 token
  （空格/制表/分号分隔）并转小写。
- provider missing 关键词（小写）：
  `unknown provider`、`provider not found`、`no such provider`、
  `cannot find provider`、`provider does not exist`。

### 7.3 开启流程

`applyMockLocation(place, provider, accuracy)`：

前置：

- 没有 `mockLocationCleanupPending`；
- 设备工具阻塞原因为空（adb、busy、target）；
- 坐标有效；
- 精度满足 `[1,1000]`；
- 获取 busy 成功。

按顺序执行：

1. 读 SDK（5 秒，命令失败不阻断；sdk 数字 <31 才抛 unsupported）。
2. 查询定位总开关。
   - 只有查询成功且输出可解析时才保存 original；
   - 若 original 不是 true（包括 nil），设置 `true`，并由
     `changedLocationEnabled=true` 记录本次修改。
3. 查询 shell `mock_location` AppOps，解析原模式。
4. 设置 shell `mock_location=allow`，记录本次修改。
5. `providerMutationStarted=true`。
6. 先尝试删旧 provider（失败忽略）。
7. 添加 provider。
   - 若添加失败/输出失败：先尝试删除，再重试添加一次；
   - 仍失败则抛出。
8. 启用 provider。
9. 写入坐标/精度。
10. 确认 targetSerial 未变；变了抛出“写入过程中目标设备发生变化”。
11. 保存 `StoredMockLocationState`（providerRemoved=false），
    更新 applied 状态和状态提示。

命令成功判断：exit code 0 且 `Adb.combined` 不匹配失败关键词
（位置业务使用这层更严格的判断）。

### 7.4 更新位置

`updateMockLocation(place, accuracy)` 只有当前设备已有 applied 状态、
存储记录不是 providerRemoved、stableKey 匹配、坐标/精度有效且非 pending 时
允许。

只执行写位置命令：

```text
cmd location providers set-test-provider-location <provider>
  --location <formatted> --accuracy <oneDecimal>
```

成功后更新记录、applied 状态和提示；保留原 provider、原始 locationEnabled /
AppOps 记录。

### 7.5 停止与失败清理

`stopMockLocation()`：

1. 需要当前设备、存储记录和 provider。
2. 获取 busy。
3. `cleanupMockLocation`：
   - 若 providerRemoved 不为 true，先停用 provider（失败忽略；停用不是成功标准）；
   - 删除 provider；
   - 删除成功条件：exit 0 且不匹配失败关键词，**或者**输出匹配
     `outputIndicatesMissingProvider`；后者也视为 provider 已清理；
   - provider 未清理：立即返回失败，保留原记录；
   - provider 已清理后，若原 AppOps 不是 `"allow"`，恢复为原值或 `"default"`；
   - 若原定位总开关明确为 `false`，恢复 false；
   - AppOps 与定位恢复并行执行；任一失败都保留失败项；
4. `providerCleaned && failures.empty`：删除存储记录，清 applied，日志成功。
5. providerCleaned 但有失败：保存 `providerRemoved=true` 的记录，
   保留恢复信息，提示重试。
6. provider 未清理：保留原记录，失败。

`stopMockLocationForTermination()`（退出专用）：

- 用 `appliedMockLocationStableKey` 或当前设备对应的记录；
- 若 busy，最多等 8 × 100 ms；
- `cleanupMockLocation`：
  - 单命令 timeout 1.2 秒；
  - 总 deadline 3.2 秒；
  - `disableProvider=false`；
- 成功后按 `providerRemoved` 保存/删除记录；
- 清理失败不得阻塞退出，10 秒全局 watchdog 仍是最终兜底。

### 7.6 状态恢复与设备锁定

启动/刷新/切换设备时，`restoreMockLocationStateForTarget()`：

- 目标设备为空：清 applied 状态；
- 按稳定键找 `storedMockLocationStates[stableKey]`；
- 没有记录且当前 target 已恢复过：清状态并记 `mockLocationStateRestoredStableKey`；
- 有记录：`providerRemoved=true` → `active=false, cleanupPending=true`；
  false/缺省 → active=true；
- applied place/provider/accuracy/serial/stableKey 恢复；
- 若旧记录 serial 与当前 serial 不同，仅更新记录的 serial，不丢原清理值。

设备切换保护见 §1.5。2 个关键细节：

- `mockLocationActive` 为 true 时也不允许切到另一台设备；
- 仅有未清理记录（active=false、cleanupPending=false）时仍按稳定键阻止不同设备。

### 7.7 macOS MapKit 与 Windows 边界

原实现使用 `MKLocalSearch`、`CLGeocoder`、`MKMapView`：

- 搜索自然语言关键词，结果类型 pointOfInterest/address，中心为当前地图中心；
- 地图点击/拖动结束后选取 WGS-84 点；
- 反查地址只用于展示，不影响写入的坐标；
- 不使用 GCJ-02 偏移，不能在中国底图上手动修正。

Windows 可替换地图和地理编码供应商，但必须保持：

- 选中点最终仍是 WGS-84；
- 位置写入的 7 位小数格式不变；
- 反向地址失败不阻断选点/应用；
- 选点持久化和 generation 失效规则不变。

当前 Windows 实现：

- 底图使用高德 XYZ 瓦片，瓦片坐标为 GCJ-02；
- 显示和标记前从 WGS-84 转 GCJ-02；地图点击、拖动和坐标展示时转回 WGS-84；
- 地点搜索优先百度国内接口，其 BD-09 墨卡托坐标依次转 GCJ-02、WGS-84；
- 百度不可用时回退 Photon；高德 Web 服务 Key 存在时优先使用高德 POI 搜索；
- 反向地址解析优先高德网页接口，传入 GCJ-02、返回文本，最终仍保存输入或选点的
  WGS-84 坐标。

### 7.8 风险

- Android test provider 要求 Android 12/SDK 31+；低于 31 应明确失败。
- 目标应用若检查 `Location.isMock()`，即使坐标正确也可能拒绝。
- `sensor_privacy` 与虚拟麦克风的隔离是实验性路径，部分 ROM 可能不支持。

---

## 8. 后台语音助手日志解析与离线测试

### 8.1 保留但不暴露 UI 的边界

当前产品已移除语音助手实时日志 UI：

- 不显示“查看实时日志”开关、实时卡片和历史卡片；
- `sendBroadcast()` 和 `VirtualMicController.speak()` 不自动启动 logcat；
- `AssistantLogMonitor.swift` 和解析器、历史落盘、离线回放代码仍必须保留；
- 恢复 UI 前不要另造第二份解析器。

`AssistantLogMonitor` 的运行方式：

1. `begin(command, source, serial, package)` 先结束上一条并保存。
2. 文本 trim 为空则忽略；无 serial/无 adb 则记录错误。
3. 异步执行：

```text
adb -s <serial> shell pidof <package> timeout 8
```

取 stdout 中第一个整数 PID；找不到则结束但 **不保存**。
4. 启动：

```text
adb -s <serial> logcat -v threadtime --pid=<pid>
```

5. stdout/stderr 合并按行读取；缓存 pending 文本以处理半行。
6. 每 300 ms flush 一次 active 状态；最多保存 4000 行，界面最多 1200 行。
7. 结束/退出时 stop logcat 进程：terminate，1.5 秒后仍跑则 SIGKILL。
8. 历史最多 20 条；每条保存日志文件，文件名格式见 §1.3；删除历史时同时删除文件。

### 8.2 解析正则与事件优先级

全部正则针对原始 `threadtime` 行（未过滤）：

```text
displayRegex:
^\d{2}-\d{2} (\d{2}:\d{2}:\d{2}\.\d{3})\s+\d+\s+\d+\s+([VDIWEF])\s+(.*)$

kwsRegex:
on kws result: (.*?)(?:, isLast = (?:true|false))?$

recognitionRegex:
onRecognitionResultChange isLastResult=(true|false), text=(.*)$

onlineFinalRegex:
OnlineResultDTO\(code=200,.*?content=(.*?), contentType=

semanticRegex:
final semantic\[[^\]]*\]: .*?semantic=TxzSemantic\(domain=([^,]*), intent=([^,]*), style=[^,]*, answer=(.*?), confidence=

ttsRegex:
speak Synthesis\(type=(\d+), state=[^,]+, text=(.*?), extras=

echoRegex:
ConsoleInvokeReceiver: receive uri invoke cmd=[^,]+, query=(.*)$

emitRegex:
SourceIntentTransform: emit: [^,]+, text = (.*)$

connectRegex:
(?:generateConnectId->create connect_id = |sendStartCommandToServer->start-up connect_id = )([0-9A-Fa-f]+)

protocolRegex:
"command":"([A-Z_]+)"
```

`displayLine` 把
`MM-DD HH:MM:SS.mmm PID TID L TAG: msg` 显示成
`HH:MM:SS.mmm L/TAG: msg`；不匹配时原样返回。

`event(raw)` 优先级：

1. 包含 `TXZ#ASSISTANT#START` → assistantStart
2. 包含 `TXZ#ASSISTANT#END` → assistantEnd
3. connectRegex → connectID
4. 包含 `recognizeCancel->` 和 `send cancel cmd` → cancel
5. kwsRegex 且文本非空 → kws
6. ttsRegex → tts
7. semanticRegex → semantic
8. recognitionRegex → recognition
9. onlineFinalRegex → recognition(isFinal=true)
10. echoRegex → commandEcho
11. emitRegex → commandEcho
12. protocolRegex → protocolCommand
13. 其他 nil

`isRelevant` 标记（用于 12 秒空闲判断）：

```text
asr_online AsrOnline kws Mds VoiceAssistantWin
DefaultSemanticAnalysisStrategy speak Synthesis tts_online
TxzGuiManager TxzIntentManager TxzSessionManager PositionSession
ConsoleInvokeReceiver SourceIntentTransform OnlineResultDTO
KeywordsResultMerger TxzKeywordsManager TxzCommand TxzTask
MdsLLMRequester
```

`isAnswerActivity` 标记（延长截断宽限）：

```text
speak Synthesis final semantic MdsLLMRequester
TxzGuiManager tts_online TtsControllerSingleImpl
```

### 8.3 会话切分

源码实测规则：

- `TXZ#ASSISTANT#START` / KWS 唤醒 → 会话活动开始；
- `TXZ#ASSISTANT#END`、新的唤醒/KWS、已产生应答后的 `recognizeCancel` 或下一
  connect_id → 截断；
- 广播下发没有自己的 KWS/ASR：应答开始后出现的第一个 connect_id 是助手新开的
  监听会话，给 2.5 秒宽限；若是新 connect_id 且 `lastAnswerAt` 超过 2.5 秒也截断；
- `shouldEndBefore`：一旦 `responseSeen`，遇到新的 assistantStart/KWS 直接结束；
- 结束后若 pending 尾部有内容，先按行 ingest。

超时：

```text
没有 activitySeen 且启动后 >45s        -> 保存 "等待指令日志超时"
已有 responseSeen 且距最后相关日志 >12s -> 保存 "会话空闲"
followUpAt 后 >2.5s 且 lastAnswerAt 后 >2.5s -> 保存 "下一条语音交互已开始，已截断"
启动后 >90s                            -> 保存 "达到单次抓取上限（90 秒）"
```

事件累积：

- KWS 仅在 recognizedText 为空时写入；
- final recognition 覆盖 recognizedText；
- commandEcho 覆盖 recognizedText；
- TTS 文本去重，最多展示最后 2 条（历史保存全部）；
- semantic 保存 `domain.intent\nanswer`；
- protocol command 计数按出现次数降序，用中文逗号连接；
- tts/nonfinal 识别/semantic 都可能设置 responseSeen，具体见源码。

### 8.4 `Tools/LogicChecks` 执行边界

`./Tools/check-logic.sh`：

- 编译真实源码的纯函数部分；
- 不启动窗口、不执行 ADB、不合成鼠标键盘；
- 当前用例数 208；README 也以 208 为准（AGENTS 旧快照的 205 不能作为回归基线）；
- 编译文件包括 Adb/Devices/DeviceToolkit/MockLocation/RF/QR、虚拟麦克风模型、
  Edge token、AssistantLogMonitor、ScreenMirror、AppState 及 DeviceTools；
- 不包含 `EdgeTTSClient`/`VirtualMicTTS`，因为依赖 AVFoundation；Token 和
  pure parser 单独覆盖。

### 8.5 208 项离线向量清单

下表覆盖 `Tools/LogicChecks/main.swift` 的全部 208 个 `check` 用例。`null` 对应
Swift 的 `nil`；“包含”表示测试使用子串断言。

| # | 用例 | 预期 |
|---:|---|---|
| 1 | IP + 端口 | `192.168.41.131:42455` |
| 2 | 直接粘贴完整地址 | `192.168.41.131:42455` |
| 3 | 端口 0 被拒绝 | null |
| 4 | 端口 65536 被拒绝 | null |
| 5 | 端口不是数字被拒绝 | null |
| 6 | 未加括号的 IPv6 自动补括号 | `[fe80::1]:42455` |
| 7 | 模板没有 query | `txznet://com.txznet.txz/comm.asr.startWithRawText?打开空调` |
| 8 | 模板已有 query | `txznet://host/path?a=1&打开空调` |
| 9 | 模板以 `?` 结尾 | `txznet://host/path?打开空调` |
| 10 | 模板带 fragment | `txznet://host/path?打开空调#frag` |
| 11 | query 与 fragment 同时存在 | `txznet://host/path?a=1&打开空调#frag` |
| 12 | 百分号编码 | `%E6%89%93%E5%BC%80%E7%A9%BA%E8%B0%83` |
| 13 | mDNS serial 带空格不截断 | `adb-e984fe62-IFaVzt (2)._adb-tls-connect._tcp` |
| 14 | mDNS 状态 | `device` |
| 15 | mDNS 可用目标 | yes |
| 16 | mDNS 模型 | `24018RPACC` |
| 17 | TCP serial 不被当长字段 | `192.168.41.131:42455` |
| 18 | TCP transport | `3` |
| 19 | 无长字段状态 | `offline` |
| 20 | 无长字段 serial | `emulator-5554` |
| 21 | 只有表头 | 0 台 |
| 22 | 未手动选择 | `phone` |
| 23 | 手动选在线 | `pad` |
| 24 | 选中离线禁止回退 | null |
| 25 | 选中消失禁止回退 | null |
| 26 | 自动模式跳过离线 | `pad` |
| 27 | 没有在线设备 | null |
| 28 | 锁屏 dump | `locked` |
| 29 | 解锁亮屏 dump | `unlocked` |
| 30 | 未锁屏熄屏 dump | `screenOff` |
| 31 | 自动选择无选择 | `phone` |
| 32 | 自动选择当前离线 | `pad` |
| 33 | 自动选择当前在线 | `pad` |
| 34 | 自动选择无在线设备 | null |
| 35 | 定位目标离线不强切 | 原 mdns serial |
| 36 | 定位目标换通道跟随 | mdnsNew.serial |
| 37 | 重连换通道迁移 | mdnsNew.serial |
| 38 | 旧 serial 仍在列表不迁移 | mdnsOld.serial |
| 39 | 设备真消失不迁移 | mdnsOld.serial |
| 40 | 稳定键多命中不迁移 | mdnsOld.serial |
| 41 | 无选择保持空 | null |
| 42 | 迁移后目标解析 | mdnsNew.serial |
| 43 | 有目标广播带 `-s` | 前两 token `-s S` |
| 44 | 有目标命令结构 | 后五 token `broadcast -a <action> -d <uri>` |
| 45 | 附加参数按空格切分 | `-s S shell am broadcast -a <action> -d <uri> --user 0` |
| 46 | 无目标广播首 token | `shell` |
| 47 | 无目标广播结构 | `shell am broadcast -a <action> -d <uri>` |
| 48 | Action trim | `shell am broadcast -a com.x -d u` |
| 49 | 全局指令 | `devices` |
| 50 | 设备级 reboot | `-s S reboot` |
| 51 | shell 指令 | `-s S shell pm list packages` |
| 52 | 无目标设备级 token | `shell getprop` |
| 53 | 空指令 | 空 |
| 54 | 单应用开静音 | `-s S shell cmd appops set --user 0 --uid com.txzing.voiceassistant RECORD_AUDIO ignore` |
| 55 | 单应用关静音 | 同命令，最后为 `default` |
| 56 | 整机开静音 | `-s S shell cmd sensor_privacy enable 0 microphone` |
| 57 | 整机关静音 | `-s S shell cmd sensor_privacy disable 0 microphone` |
| 58 | 投屏媒体关键帧 | yes |
| 59 | 投屏媒体包长度 | 42 |
| 60 | 投屏会话包 | yes |
| 61 | 投屏宽 | 1080 |
| 62 | 投屏高 | 1920 |
| 63 | Annex-B NAL 数 | 2 |
| 64 | 首个 NAL 类型 | `103`（0x67） |
| 65 | PPS 内容 | `680304` |
| 66 | H.264 长度前缀 | `00000002650100000003410203` |
| 67 | 投屏协议版本 | `5.0.1` |
| 68 | SCID socket | `scrcpy_1234abcd` |
| 69 | 投屏禁音频 | 包含 `audio=false` |
| 70 | 默认只读 | 包含 `control=false` |
| 71 | 使用 adb forward | 包含 `tunnel_forward=true` |
| 72 | cleanup | 包含 `cleanup=true` |
| 73 | 不点亮设备 | 包含 `power_on=false` |
| 74 | 关剪贴板同步 | 包含 `clipboard_autosync=false` |
| 75 | 开控制 | 包含 `control=true` |
| 76 | 分辨率上限 | 包含 `max_size=1280` |
| 77 | 帧率上限 | 包含 `max_fps=30` |
| 78 | 触摸包长度 | 32 |
| 79 | 触摸包类型 | 2 |
| 80 | 触摸坐标字节 | `00ffffffffffffffff00000064000000c8` |
| 81 | 滚轮包长度 | 21 |
| 82 | 滚轮量 | `00008000` |
| 83 | 键盘包 | `0001000000420000000500000041` |
| 84 | 文本包 | `0100000006e68993e5bc80` |
| 85 | 居中坐标映射 | `540,960` |
| 86 | 黑边不发送触摸 | yes |
| 87 | 拖出画面夹紧 | `1079,1919` |
| 88 | Esc → Android 返回 | 4 |
| 89 | 删除键 | 67 |
| 90 | 上方向键 | 19 |
| 91 | 普通字符不是特殊键 | yes |
| 92 | 单应用静音要求包名 | 空 |
| 93 | 包名含空白拒绝 | 空 |
| 94 | 无目标静音命令 | 空 |
| 95 | 查询单应用静音 | `-s S shell cmd appops get --user 0 --uid com.txzing.voiceassistant RECORD_AUDIO` |
| 96 | 解除先写 default | `-s S shell cmd appops set --user 0 --uid com.txzing.voiceassistant RECORD_AUDIO default` |
| 97 | 兜底 allow | `-s S shell cmd appops set --user 0 --uid com.txzing.voiceassistant RECORD_AUDIO allow` |
| 98 | 无目标解除命令 | 空 |
| 99 | `ignore` 挡住 | yes |
| 100 | `deny` 挡住 | yes |
| 101 | HyperOS `foreground` 已恢复 | no |
| 102 | `allow`/`default` 已恢复 | no |
| 103 | 读不到模式不算已解除 | no |
| 104 | UID 模式 ignore | `ignore` |
| 105 | 包模式 allow | `allow` |
| 106 | 未识别 AppOps | null |
| 107 | 无线重连 stableKey | 同一 `device\|model` |
| 108 | 同 stableKey 解除重连静音 | yes |
| 109 | 不同设备解除静音 | no |
| 110 | 融合定位标题 | 融合定位 |
| 111 | Android 12 支持 | yes |
| 112 | Android 11 不支持 | no |
| 113 | 版本未知不预判失败 | yes |
| 114 | 坐标格式 | `31.2304000,121.4737000` |
| 115 | MapKit 中国坐标不变 | `39.9091870,116.3974630` |
| 116 | WGS-84 到 MapKit 不变 | `23.1064280,113.3245210` |
| 117 | 反查开始 | resolving yes |
| 118 | 取消后 resolving | no |
| 119 | 已取消结果不能落地 | stale |
| 120 | 新选点使旧请求失效 | stale |
| 121 | 旧请求完成不休新进度 | yes |
| 122 | 当前请求完成 | accepted |
| 123 | 完成后 resolving | no |
| 124 | 定位进行中切设备 | blocked |
| 125 | 清理未完成切设备 | blocked |
| 126 | 定位状态不阻止同设备 | allowed |
| 127 | 无定位可切设备 | allowed |
| 128 | 仅有未清理记录禁止切设备 | blocked |
| 129 | 同稳定键换通道 | allowed |
| 130 | 无 applied 时选记录稳定键 | mdnsOld.stableKey |
| 131 | 无记录不锁定 | null |
| 132 | 查询定位总开关 | `-s S shell cmd location is-location-enabled` |
| 133 | 开启定位总开关 | `-s S shell cmd location set-location-enabled true` |
| 134 | 查询 mock AppOps | `-s S shell appops get 2000 android:mock_location` |
| 135 | 开启 mock AppOps | `-s S shell appops set 2000 android:mock_location allow` |
| 136 | 添加 GPS provider | `-s S shell cmd location providers add-test-provider gps` |
| 137 | 启用 GPS provider | `-s S shell cmd location providers set-test-provider-enabled gps true` |
| 138 | 写 GPS 坐标 | `-s S shell cmd location providers set-test-provider-location gps --location 31.2304000,121.4737000 --accuracy 5.0` |
| 139 | 移除 fused provider | `-s S shell cmd location providers remove-test-provider fused` |
| 140 | 非法纬度 | 空 |
| 141 | 非法精度 | 空 |
| 142 | 解析定位 true | yes |
| 143 | 解析定位 false | no |
| 144 | 解析 mock AppOps | `allow` |
| 145 | 未配置 mock AppOps | null |
| 146 | 识别 provider missing | yes |
| 147 | 普通权限错误不视为 missing | no |
| 148 | 包列表解析 | `com.a,com.z` |
| 149 | 空包列表 | 空 |
| 150 | TXZ 进入倒车 | `-s S shell am broadcast -a com.txznet.txz.invoke -d txznet://com.txznet.txz/comm.power.ENTER_REVERSE` |
| 151 | TXZ 开启语音日志 | `-s S shell touch /sdcard/txz/log_enable_file` |
| 152 | TXZ 清空录音 | `-s S shell rm -rf /sdcard/txz/voice` |
| 153 | 按键 HOME | `-s S shell input keyevent 3` |
| 154 | 媒体播放暂停 | `-s S shell input keyevent 85` |
| 155 | 无目标按键 | 空 |
| 156 | 来电 URI | 包含 `txz.call.notifyIncoming?` |
| 157 | 来电 JSON 编码 | 包含 `%7B%22asr%22%3Atrue%2C%22name%22%3A%22%E4%B8%AD%E5%9B%BD%E7%A7%BB%E5%8A%A8%22` |
| 158 | 来电号码空 | 空 |
| 159 | 接听不要求号码 | 包含 `txz.call.notifyOffhook` |
| 160 | 空闲不要求号码 | 包含 `txz.call.notifyIdle` |
| 161 | PS 进程数 | 2 |
| 162 | 进程排序 | `com.txznet.txz,init` |
| 163 | 进程 PID | `200` |
| 164 | 子进程包名 | `com.txznet.txz` |
| 165 | 重复语音一条 | 1 |
| 166 | 重复次数 | 2 |
| 167 | 收藏越限保留 | `收藏命令` |
| 168 | RF 版本 | 1 |
| 169 | RF 类型 | ASR |
| 170 | RF 采样率 | 16000 |
| 171 | RF UID | 42 |
| 172 | RF 识别文本 | 打开空调 |
| 173 | RF PCM 长度 | 4 |
| 174 | RF DES 解密 | `1,2,3,4` |
| 175 | WAV 头 | `RIFF` |
| 176 | WAV 采样率 | 16000 |
| 177 | SDK 版本 | 33 |
| 178 | shell UID | 2000 |
| 179 | 路由权限授予 | yes |
| 180 | 仅请求未授予 | no |
| 181 | r_submix 存在 | yes |
| 182 | 目标 UID | 10123 |
| 183 | 目标已安装 | yes |
| 184 | 目标未安装 | no |
| 185 | 录音条目数量 | 2 |
| 186 | 首个设备 | `AUDIO_DEVICE_IN_BUILTIN_MIC` |
| 187 | submix 识别 | yes |
| 188 | UID 过滤 | no（不包含 uid 2000） |
| 189 | 物理录音优先 | yes |
| 190 | 选路到 submix | `.submix(..., active=true)` |
| 191 | 无录音文案 | 等待目标应用录音 |
| 192 | 日志显示行 | `20:15:46.398 D/MdsMixSpeechSynthesizer: speak Synthesis(type=11, state=Created, text=, extras=Bundle[{LLM_ID=zhuc}], id=x, voiceInfo=null)` |
| 193 | TTS 事件 | `tts(11, )` |
| 194 | TTS 文本事件 | `tts(10, 深圳市今天……级(北风))` |
| 195 | 语义事件 | `semantic(weather, query, 深圳市今天的天气情况是：晴，15至22℃，2级(北风))` |
| 196 | 中间识别 | `recognition(深圳的天气怎么样, false)` |
| 197 | 最终识别 | `recognition(深圳的天气怎么样, true)` |
| 198 | 唤醒 | `kws(你好小踢)` |
| 199 | 广播回显 | `echo(今天天气怎么样)` |
| 200 | connect_id | `connect(3b673914519f37599fa216df4075b141)` |
| 201 | cancel | `cancel` |
| 202 | session start | `start` |
| 203 | session end | `end` |
| 204 | 心跳不算活动 | no |
| 205 | TTS 算回答活动 | yes |
| 206 | Edge token ts=0 | `52BC7A17B50DFEC9-28C4394775C8751CD2F6859C030C06DB1489ACAB3B3A7651831FC26895177ED6` |
| 207 | Edge token ts=1700000000 | `2CD23A2CA0B2595A-F3C846C370E05F9CC83ACC5F995C5F5D87A4D0F14CE8936A0F902E64099E38A2` |
| 208 | Edge token ts=1762800000 | `C4CCAE68AFC68D7B-D52D8B66E2ED15BD2476AC6D620EC16F20E3156DE3BE31CD3D4E4811DA7A2F64` |

### 8.6 `LogicChecks` 原始标签索引

下表行号 N 与 §8.5 的 N 一一对应；这里保留源测试标签的原始写法，便于在
TypeScript 测试中按同名用例回放：

```text
1   IP + 端口
2   直接粘贴完整地址
3   端口 0 被拒绝
4   端口 65536 被拒绝
5   端口不是数字被拒绝
6   未加括号的 IPv6 自动补括号
7   模板没有 query
8   模板已有 query
9   模板以 ? 结尾
10  模板带 fragment
11  query 与 fragment 同时存在
12  百分号编码
13  mDNS serial 带空格时不被截断
14  mDNS 设备状态解析为 device
15  mDNS 设备可用作目标
16  mDNS 设备模型解析正确
17  TCP serial 不被当作长字段
18  TCP 设备传输号解析正确
19  无长字段时状态仍是最后一个 token
20  无长字段时 serial 完整
21  只有表头时没有设备
22  未手动选择时取首台在线设备
23  手动选择在线设备
24  选中设备离线时禁止回退
25  选中设备消失时禁止回退
26  自动模式跳过离线设备
27  没有在线设备
28  锁屏并以 dumpsys 输出判为 locked
29  已解锁且亮屏判为 unlocked
30  未锁屏但熄屏判为 screenOff
31  自动选择：没有选择时取首台在线设备
32  自动选择：当前设备离线时改选下一台
33  自动选择：当前设备仍在线时保持不动
34  自动选择：没有任何在线设备时不改选
35  虚拟定位目标离线时不能自动切到另一台设备
36  虚拟定位目标换通道后仍自动跟随同一稳定键
37  重连换了通道后选择跟随稳定键
38  旧 serial 仍在列表时不迁移
39  设备真的消失时不迁移（继续阻止下发）
40  稳定键命中多台同型号设备时不迁移
41  没有选择时保持为空
42  迁移后目标立刻解析到新通道
43  有目标时带 -s
44  有目标时命令结构
45  附加参数按空格切分
46  无目标时首项是 shell
47  无目标时命令结构
48  Action 首尾空白被裁剪
49  全局指令原样执行
50  设备级 reboot 带 -s
51  shell 指令带 -s
52  无目标时设备级指令原样保留 token
53  空指令
54  单应用开启静音
55  单应用关闭静音
56  整机开启静音
57  整机关闭静音
58  投屏媒体包识别关键帧
59  投屏媒体包长度
60  投屏会话包识别
61  投屏画面宽度
62  投屏画面高度
63  Annex B NAL 数量
64  Annex B SPS 类型
65  Annex B PPS 内容
66  H.264 长度前缀转换
67  投屏使用固定协议版本
68  投屏 SCID 格式
69  投屏禁用音频
70  默认只读投屏
71  投屏使用 adb forward
72  投屏退出自动清理解码器
73  投屏不主动点亮设备
74  投屏关闭剪贴板同步
75  开启控制时建立控制通道
76  投屏分辨率上限
77  投屏帧率上限
78  投屏触摸包长度
79  投屏触摸包类型
80  投屏触摸包坐标
81  投屏滚轮包长度
82  投屏滚轮包滚动量
83  投屏键盘包
84  投屏文本包
85  投屏居中坐标映射
86  投屏黑边不发送触摸
87  拖出画面后坐标夹紧到边界
88  Esc 映射为 Android 返回
89  ⌫ 映射为 Android 删除
90  方向键映射
91  普通字符不误判为特殊键
92  单应用静音要求包名
93  单应用静音拒绝含空白的包名
94  没有目标设备时不生成静音命令
95  查询单应用静音状态参数
96  解除静音先写 default
97  兜底模式写 allow
98  没有目标设备时不生成解除命令
99  ignore 仍挡住麦克风
100 deny 仍挡住麦克风
101 HyperOS 的 foreground 视为已恢复
102 allow 与 default 视为已恢复
103 读不到模式时不算已解除
104 解析 UID 模式 ignore
105 解析包模式 allow
106 解析未识别输出
107 无线重连后 stableKey 不变
108 同一 stableKey 可以解除重连后的静音
109 不同设备不能解除静音
110 融合定位 Provider 使用中文标题
111 Android 12 支持 test provider
112 Android 11 不支持 test provider
113 无法读取 Android 版本时不预判失败
114 虚拟定位坐标使用固定小数点格式
115 MapKit 中国坐标直接作为 WGS-84 使用
116 WGS-84 坐标直接用于 MapKit 展示
117 开始反向地理编码后显示进度
118 选择搜索结果的替代动作会停止旧地址解析进度
119 已取消的反向地理编码结果不能落地
120 新地图选点使上一轮反向地理编码失效
121 旧请求完成后仍保持新请求的解析进度
122 当前反向地理编码完成后才结束进度
123 当前反向地理编码完成后关闭进度
124 虚拟定位进行中禁止切换目标设备
125 清理未完成时禁止切换目标设备
126 虚拟定位状态不妨碍重新选择同一设备
127 没有虚拟定位时可以切换目标设备
128 仅有未清理记录时也禁止切换目标设备
129 未清理记录允许同一设备换通道
130 未清理记录优先锁定对应稳定键
131 没有虚拟定位记录时不锁定设备
132 查询定位总开关
133 开启定位总开关
134 查询 shell 的 mock_location AppOps
135 给 shell 开启 mock_location AppOps
136 添加 GPS test provider
137 启用 GPS test provider
138 写入 GPS 坐标
139 移除 fused test provider
140 非法纬度不生成定位命令
141 非法精度不生成定位命令
142 解析定位总开关 true
143 解析定位总开关 false
144 解析 mock_location AppOps 模式
145 未配置 mock_location AppOps
146 识别 test provider 已不存在
147 普通 provider 错误不视为已清理
148 包列表去前缀、去重并排序
149 空包列表
150 TXZ 进入倒车
151 TXZ 开启语音日志
152 TXZ 清空录音
153 按键 HOME
154 媒体播放暂停按键
155 无目标时不生成按键命令
156 模拟来电命令名
157 模拟来电 JSON 被编码
158 模拟来电号码不能为空
159 模拟接听不要求号码
160 模拟空闲不要求号码
161 进程数量
162 进程按名称排序
163 进程 PID
164 应用子进程提取包名
165 重复语音只保留一条
166 重复语音累计次数
167 收藏项在历史上限内保留
168 RF 魔数版本
169 RF 录音类型
170 RF 采样率
171 RF UID
172 RF 识别文本
173 RF PCM 长度
174 RF DES 解密
175 WAV 头
176 WAV 采样率
177 SDK 版本
178 shell uid 解析
179 shell 持有 MODIFY_AUDIO_ROUTING
180 shell 只有请求但没有授予
181 remote submix 存在
182 目标 UID
183 目标包已安装
184 目标包未安装
185 录音条目数
186 录音设备归属
187 submix 识别
188 uid 过滤
189 已打开物理录音优先报警
190 选路到虚拟麦克风
191 没有录音
192 日志行去掉 pid/tid
193 TTS 事件
194 TTS 文本事件
195 语义事件
196 识别上屏事件
197 最终识别事件
198 唤醒事件
199 广播指令回显
200 connect_id 事件
201 取消事件
202 助手会话开始
203 助手会话结束
204 心跳不算会话活动
205 TTS 算回答活动
206 Edge TTS token ts=0
207 Edge TTS token ts=1700000000
208 Edge TTS token ts=1762800000
```

---

## 9. 必须保留的坑与不变量

以下项目是移植验收的硬条件，不是“优化建议”。标注“尚未真机验证”的行为必须
保留开关、提示和恢复路径，不能用离线截图或假 ADB 代替真机结论。

### 9.1 虚拟麦克风时序

- **先 READY，后 connect**：`adb forward` 的本地监听可以早于设备端
  `LocalServerSocket` 接受连接。连接成功不等于 helper 已就绪。
- 当前 helper 是 `TXZ_VMIC_READY` 在 `LocalServerSocket` 创建之前打印，
  存在极小残余竞态；连接必须带重试，不能删。
- **连接后立即持续送 20 ms 静音帧**：960 samples / 1920 bytes @ 48 kHz mono
  PCM16。不能先等待录音选路再发数据。
- AudioTrack 约 **0.7 秒**没有 PCM 会被 AudioFlinger 按 buffer timeout 移除；
  submix 输出停止后目标应用会回退物理麦克风。
- 目标应用启动存在冷启动崩溃，必须用“连续存活 14 秒”判定稳定，最多 3 次。
  不能用 `monkey` 等 idle。
- 启动注册 mix 要在目标应用打开 `AudioRecord` 之前；应用内启动会重启目标应用。
- 重新注册 mix 是运行中回到虚拟麦克风的恢复路径；不需要重启目标应用，
  但不能断开 mix 后等新录音。
- 设备端任何路径都要清理：
  `txz_vmic_*` forward、`/data/local/tmp/txz-vmic-*.jar`、
  `/data/local/tmp/txz-vmic-*.pid`、helper 进程、AudioPolicy。
- helper 身份是 `com.android.shell`/uid 2000；不 root、不安装 APK；
  `MODIFY_AUDIO_ROUTING` 必须已授予；SDK 必须 ≥33。
- 物理麦克风隔离命令是全局 `cmd sensor_privacy enable/disable 0 microphone`；
  屏蔽成功才可声称隔离，失败必须清理并报告。
- **「仅接收注入音频」尚未真机验证**：`sensor_privacy` 可能把
  `REMOTE_SUBMIX` 注入通路也静音。必须保留恢复 pending 记录和手动恢复入口。

### 9.2 Edge TTS

- Token 算法是源码中的自定义 SHA-256/CS64 变体，不是标准 SHA-256；
  `Sec-MS-GEC` 失败通常是 403 或握手拒绝，不是普通网络错误。
- 令牌时间以 300 秒为窗口，外加 Windows epoch 偏移 11,644,473,600 秒，
  再乘 10,000,000；必须使用整数/回绕语义。
- 测试向量必须与 §5.5 三个固定值一致。
- 合成失败不能静默回退到系统语音；发送按钮在 `isSynthesizing` 期间不可重复。
- 注入前后静音必须保留：120 ms lead + 300 ms tail；TTS 本身是
  24 kHz MP3 → 48 kHz mono PCM16。
- 试听走本机播放器，不经过设备；注入不经过本机扬声器。

### 9.3 ADB 与设备选择

- 所有普通 ADB 参数都走数组；不得把 URI、中文或用户输入重新拼成 shell 命令。
  唯一例外是设备端 `CLASSPATH=... app_process ...` shell 字符串。
- 默认超时 15 秒；超时先 SIGTERM，1 秒后 SIGKILL；管道读取和退出等待都要有界。
- `adbOutputIndicatesFailure` 是启发式；数据命令（尤其 dumpsys）应以退出码为准，
  避免正文中的 `failed` 误判。
- 设备 serial 可包含空格；必须从右剥离长字段，不能按第一个空格切。
- 稳定键是 `(device ?? "")|(model ?? product ?? "")`（都空才 `serial:`）；
  选择跟随、昵称、静音记录、定位记录都以它为准。
- 旧 serial 仍存在时不要迁移；稳定键匹配多台设备时不要迁移。
- 虚拟定位存在记录时，即使 active=false、cleanupPending=false，也阻止切换到
  不同稳定键。
- 目标选择在投屏/虚拟麦克风运行期间固定；会话 serial 优先于普通 selectedSerial。
- 投屏中杀 ADB、断开全部、移除全部 forward、切换来源/设备必须由业务层阻止，
  不能只把按钮置灰。

### 9.4 投屏

- scrcpy server 固定 `5.0.1`；视频固定 H.264，音频关闭；默认 `control=false`。
- 每次会话随机 SCID 1..0x7FFFFFFF；远端 JAR/PID、socket、forward 都按会话隔离。
- 推包、forward、server 启动、socket 握手期间占用 busy；`session.start()`
  返回后立即释放，不等首帧。
- 视频 12 字节头：
  - `1<<63` session；
  - `1<<62` config；
  - `1<<61` keyframe；
  - 低位 PTS。
- session 包 offset 4/8 是宽高；config packet 只更新 SPS/PPS；解码等待关键帧。
- `AVSampleBufferDisplayLayer`/Windows 解码器输入用 4 字节 AVCC 长度前缀；
  非关键帧标 notSync。解码器 not ready 时 flush 并重新等待关键帧，不能堆积延迟。
- control 编码全部 big-endian；触摸 32、滚动 21、键盘 14、文本 1+4+UTF-8。
- 黑边点击默认不发送；拖拽/抬起才允许夹紧到视频边界。
- 断线必须先抓最后一帧（模糊半径 24）再清 renderer；从未收到画面显示黑底。
- 主/监控两路 renderer 不能共用同一个 decoder/layer。
- 清理必须有界：socket shutdown、server terminate 1.5 秒、PID/forward/远端文件
  最多 5 秒；不能让应用退出时残留无窗口进程。

### 9.5 窗口与退出

- 主窗口关闭 = 应用退出；投屏或独立窗口存在时先确认。
- `windowShouldClose` 只决定是否允许关闭；真正的清理在
  `applicationShouldTerminate`。不要在 `windowWillClose`/`windowShouldClose`
  直接 terminate。
- 退出清理顺序按 §1.7；全局独立 watchdog 10 秒兜底，正常回复后 2 秒再兜底。
- 所有清理等待都有界；任意一个 ADB/socket 清理卡住不能阻止最终退出。
- 没有后台常驻功能；退出后不得保留无窗口进程。

### 9.6 RF、音量与文件

- RF 头是大端；protobuf 是 varint/length-delimited；未知 wire type 要报错。
- DES 密钥是 `MD5(uid+crc+userKey)` 的小写十六进制字符串前 8 个 **ASCII**
  字节，IV=`12345678`，DES-CBC/PKCS7；不是 digest 前 8 字节。
- 默认用户密钥 `AHzVgmaqV`。
- WAV 是 16-bit mono PCM，所有整数 little-endian。
- 导出路径 `/sdcard/txz/log` 和 `/sdcard/txz/voice`；ZIP 保留父目录。
- 截图必须验证 PNG 魔数，不能把文本错误保存成 `.png`。

### 9.7 定位与麦克风静音

- 定位坐标全程 WGS-84；Windows 的高德底图使用 GCJ-02，必须只在显示边界转换，
  不能把偏移后的坐标写入状态或设备。
- 先记录原定位总开关与 shell `mock_location` AppOps，再修改；恢复失败要保留
  `providerRemoved` 记录和“重试恢复”入口。
- provider missing 关键词可视为已移除；普通权限错误不能当作已清理。
- 退出清理使用独立 deadline：单命令 1.2 秒、总 3.2 秒，不能拖垮 10 秒退出兜底。
- 单应用解除静音必须先写 `default`，读回 `ignore`/`deny` 才写 `allow`；
  HyperOS 的 `foreground` 视为已恢复。
- 整机 `sensor_privacy` 没有查询子命令，只能依赖本机记录；仍要提供强制恢复。
- 现有源码中 `micMuteModeBlocksMic(null)` 返回 false，解除流程在“读不到模式”时
  可能清除记录；注释与实现存在语义差异。移植时应保留测试向量并明确产品选择，
  不能悄悄把“读不到”当成“设备确认已恢复”而不记录风险。
- 虚拟麦克风运行中开启麦克风静音必须阻止；静音覆盖当前目标时不启动/不发送 TTS。

### 9.8 日志与 UI 边界

- 语音助手实时日志 UI 暂时移除，但解析器、历史文件格式、20 条上限、离线回放
  必须保留；恢复 UI 前先评估产品体验。
- 自有界面文案不使用中点分隔符和中文冒号；不能为了文案过滤命令、URI、
  用户输入、设备输出或旧存储值。
- 界面状态不要使用 SwiftUI `@State` 的生产约定是 macOS 工具链历史限制；
  Windows 重写可以自由使用自身状态框架，但业务状态归属必须与本文一致。

### 9.9 已知的高风险/需决策点

1. **READY/LocalServerSocket 残余竞态**：当前 helper 先打印 READY，后建
   LocalServerSocket；连接重试是必需的，未来可改为 `TXZ_VMIC_LISTENING`。
2. **目标应否总是重启**：当前每次 start 都重启目标应用；是否提供“跳过重启”
   是产品决策，不能默认改变可靠性路径。
3. **选路是否自动恢复**：当前只显示 physical，需用户点“重新选路”；自动
   reapply 需冷却/抖动保护。
4. **sensor_privacy 是否同时静音注入**：尚未真机验证。
5. **TTS 队列/取消/长文本**：当前是单句单任务，无多句队列。
6. **helper 版本/校验**：当前 JAR 是静态资源，helper 不打印版本；排障只能看
   READY/错误行。
7. **无 Session/进程自动化测试**：`check-logic.sh` 只覆盖纯函数，真机仍要
   harness/脚本。
8. **Android 12 及以下、root 方案 B**：未实现；不要用伪成功绕过能力检测。
9. **VirtualMic setup 的 busy 分支**：如果 setup 阶段拿不到 busy，源码会跳过
   隔离和目标应用重启但仍进入 streaming；移植时应显式记录该行为和产品决策。
10. **ADB 失败启发式**：对 dumpsys/package 数据不要复用关键词判断，否则可能
    把正常内容中的 `failed` 当失败。
11. **mDNS IPv6 匹配**：当前 `findMDNSService` 用第一个冒号之前作为地址 IP，
    IPv6 不是完整匹配；若 Windows 实现支持 IPv6，需要补齐并保留同 IP 约束。
12. **无窗口后台进程**：macOS 的关闭/退出约束必须完整映射到 Electron 生命周期；
    仅关闭窗口不清理设备会话的移植是不可接受的。

---

## 10. 建议的 TypeScript 模块边界

这不是实现代码，只是为了避免逻辑散落而建议的模块边界：

- `adb/exec`：参数数组执行、超时、binary stdout、source resolution。
- `adb/device`：`devices -l` 解析、稳定键、选择/重连迁移。
- `state/app-state`：busy、日志、配对、广播、进程、静音、定位。
- `protocol/scrcpy`：头部、NAL、control 编码。
- `session/virtual-mic`：helper 生命周期、PCM streamer、选路。
- `tts/edge`：WebSocket、令牌、MP3 转换。
- `media/rf`：protobuf、DES、WAV。
- `parsers/assistant-log`：后台保留的可测试纯函数。
- `persistence`：UserDefaults 兼容 key、JSON/plist 迁移、日志文件。

验收优先顺序：

1. 纯函数向量与 `LogicChecks` 等价；
2. 假 ADB 下的设备/配对/命令拼接；
3. 真机 ADB 设备发现与文字广播；
4. scrcpy 首帧/控制/断线清理；
5. 虚拟麦克风 READY、持续静音、目标重启、选路；
6. sensor_privacy 隔离和异常退出补恢复；
7. Edge TTS 令牌/音频端到端；
8. RF、ZIP、定位恢复、退出 watchdog。




