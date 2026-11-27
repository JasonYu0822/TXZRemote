# 同行者设备测试助手 Windows 版

> 本目录是迁移前的 Electron/React 行为基线与回归环境，不再是最终发布技术栈。
> 最终产品为仓库根目录下的 WinUI 3 + .NET 10 实现，验收状态见
> `../docs/winui-parity.md`。协议、命令、文案和清理语义仍以本目录源码与测试为准。

原生 Windows 界面的 Android 调试工具，使用 Electron、React 与 TypeScript
实现。界面延续 macOS 版的三组十页结构、卡片层级、蓝色强调色和线性图标，
业务上通过 ADB、scrcpy 5.0.1 协议和设备端 `txz-vmic.jar` 完成设备操作。

## 功能

- 文字指令：广播文本、历史收藏、Action/URI 参数、完整命令预览
- 语音注入：能力检测、目标应用重启、Edge 在线 TTS、48 kHz PCM、录音选路、
  物理麦克风隔离与恢复
- 设备画面：WebCodecs H.264 投屏、只读/键鼠控制、独立查看窗口、
  锁屏/熄屏/断线快照、16 个远程按键
- 连接管理：USB/无线设备、手动配对、六位码、真实二维码配对、mDNS 自动连接、
  ADB 来源切换、服务重启与六步指引
- 位置模拟：高德地图瓦片、百度地点搜索、高德反向地址解析、拖动选点、
  GPS/融合定位、Android test provider、停止恢复与失败重试
- 场景测试：倒车、调试页、模拟通话、单应用或整机录音静音
- 应用管理：进程筛选、自动刷新、结束进程、停止应用、清除数据、卸载、安装 APK
- 文件与录音：PNG 截图、日志 ZIP、录音 ZIP、RF 转 WAV、本地播放
- ADB 命令：自由子命令、目标自动补全、六个快捷命令、完整预览
- 操作记录：倒序时间线、级别、原始输出、可选附带最近 200 行 logcat、导出和清空

## Windows 窗口

窗口采用 DWM 自定义框架，不在网页里伪造窗口圆角：

- 自绘 40 px 标题内容与左侧品牌区
- 原生最小化、最大化、关闭按钮
- Windows 11 原生 Mica 背景，左侧侧栏与标题栏透出系统材质
- DWM 原生圆角、阴影、缩放边框、Snap Layouts 与最小化/最大化动画
- 浅色设计，内容卡片以白色为主，侧栏与标题栏为 Mica 半透明模糊材质
- 窄窗口自动收为图标侧栏，页面内容独立滚动

Windows 11 22H2 及以上使用 Mica。Windows 10 或旧版 Windows 11 回退到浅色
半透明侧栏，但窗口边框仍由系统绘制。

## 环境

- Windows 10/11 x64
- Node.js 22.12 或更新
- 与电脑连接的 Android 设备，或 Android 模拟器
- 语音注入需要 Android 13+ 且目标 ROM 支持 remote submix
- Edge TTS、高德地图和百度地点搜索需要联网

ADB、scrcpy server 和虚拟麦克风 helper 已随应用打包，不需要另外安装。
首次启动会把 ADB 复制到稳定的本机运行目录，避免 portable 版本每次换临时路径
后重复触发防火墙确认。

## 开发

```powershell
cd WindowsPort
npm install
npm run dev
```

验证：

```powershell
npm run typecheck
npm test
npm run build
```

生成 Windows 应用：

```powershell
npm run package
```

输出 portable 可执行文件到 `dist`。调试打包目录可运行：

```powershell
npm run package:dir
```

## 快捷键

| 快捷键 | 操作 |
|---|---|
| `Ctrl+R` | 扫描设备 |
| `Ctrl+K` | 打开连接管理 |
| `Alt+Q` | 退出应用 |
| `Ctrl+Shift+Enter` | 发送当前文字广播 |
| `Ctrl+Shift+M` | 打开独立查看窗口 |
| `Ctrl+Enter` | 在设备画面连接画面，或在 ADB 命令页执行 |

## 数据位置

设备昵称、语音历史、连接地址、麦克风静音记录、虚拟定位恢复记录和虚拟麦克风
偏好保存在 Electron userData 目录下的 `settings.json`。Windows 通常位于：

```text
%APPDATA%\同行者设备测试助手\settings.json
```

应用不修改设备系统分区，不安装 APK，不使用 root。

## 开发结构

```text
WindowsPort/
├─ src/main/       ADB、设备状态、配对、投屏、虚拟麦克风、文件与窗口
├─ src/preload/    窄 IPC 桥
├─ src/renderer/   十页 React 界面、地图、投屏画布与独立监控窗口
├─ src/shared/     领域类型、纯函数、命令构造与离线测试
├─ resources/      随包 ADB、scrcpy server、虚拟麦克风 jar、许可证、图标
├─ build/          DWM 窗口应用图标
└─ scripts/        图标生成与 CDP 调试辅助
```

详细业务边界见 `docs/logic-spec.md`，界面规范见 `docs/ui-spec.md`，
构建与验证记录见 `docs/build.md`。

## 已知限制

- 当前构建未签名，首次运行可能显示 SmartScreen 提示。
- 首次启动 ADB 服务时，Windows 防火墙可能询问是否允许 `adb.exe` 访问网络。
- 应用只构建 x64，未生成 arm64。
- Windows 10 不提供 Mica，使用浅色半透明回退。
- WebCodecs H.264 依赖系统 Chromium/GPU 解码能力。
- 虚拟麦克风隔离对部分 ROM 的 remote submix 影响仍需真机确认。
- 语音助手实时日志 UI 按原产品决定保持移除，解析器仍保留。

