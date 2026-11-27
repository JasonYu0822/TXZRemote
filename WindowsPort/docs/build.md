# Windows 构建与验证记录

> 迁移状态：以下命令和记录属于 Electron 基线，仅用于对照历史行为。最终产品
> 使用 `dotnet build TXZRemote.sln`、`dotnet test TXZRemote.sln` 和
> `dotnet publish`，见根目录 `README.md` 与 `../docs/winui-parity.md`。

日期：2026-11-21

## 环境

| 项 | 值 |
|---|---|
| 系统 | Windows 10.0.28000, AMD64 |
| Node.js | v26.13.1 |
| npm | 11.20.0 |
| Electron | 39.2.7 |
| electron-vite | 5.0.0 |
| Vite | 7.3.1 |
| React | 19.3.1 |
| TypeScript | 5.9.3 |
| electron-builder | 26.18.0 |

项目位于 `WindowsPort`，使用 Electron 三进程结构。运行时资源在
`WindowsPort/resources`，主进程与渲染层通过 `src/shared/api.ts` 的窄接口通信。

## 常用命令

```powershell
npm install
npm run dev
npm run typecheck
npm test
npm run build
npm run package:dir
npm run package
```

`npm run package` 生成 x64 portable 可执行文件。
`npm run package:dir` 生成便于排查的 unpacked 目录。

## 本轮验证

| 命令或检查 | 结果 |
|---|---|
| `npm run typecheck` | 通过，主进程与渲染层均无 TypeScript 错误 |
| `npm test` | 通过，12 个测试文件、55 项测试 |
| `npm run build` | 通过，`out/main`、`out/preload`、`out/renderer` 均生成 |
| 开发态启动 | 通过，识别 `emulator-5554` 与 ADB 37.0.3 |
| 投屏首帧 | 通过，WebCodecs 解码出 886 x 1920 设备画面 |
| 独立查看 | 通过，新窗口用缓存 GOP 立即出画 |
| Edge TTS | 通过，在线返回 9,648 字节 MP3 |
| 位置模拟 | 通过，写入与停止后恢复系统状态 |
| 高德底图 | 通过，`webrd0*.is.autonavi.com` 8 个瓦片全部加载，中文道路与地名正常 |
| 地点搜索 | 通过，百度国内结果返回深圳北站并转换为 WGS-84；Photon 保留为回退 |
| 反向地址解析 | 通过，高德返回中文道路、门牌与附近地标 |
| 二维码 | 通过，194 × 194 方块内完整缩放 340 px 画布，内容区 168 × 168 且带静区 |
| 侧栏高度 | 通过，1120 × 760 导航 412 px 无滚动；900 × 660 展开后设备区 141 px |
| 操作记录圆点 | 通过，状态点实测 6 × 6 px，不再被弹性占位拉伸 |
| 操作记录 logcat | 通过，关闭时详情不含 logcat；开启后成功或失败记录追加最近 200 行 |
| 标题栏 Mica | 通过，标题区、侧栏品牌区与原生按钮区背景连续透出 Mica |
| 单应用录音静音 | 通过，开启、读回、恢复麦克风 |
| portable 启动 | 通过，单文件解压后正常显示窗口 |
| DWM 圆角 | `DWMWA_WINDOW_CORNER_PREFERENCE = 2`，系统圆角 |
| DWM 背景 | `DWMWA_SYSTEMBACKDROP_TYPE = 2`，Mica |
| 原生厚边框 | `WS_THICKFRAME` 为 true，保留系统缩放与窗口动画 |

首帧问题定位并修复：配置包与首个关键帧曾在渲染层并发处理，关键帧会在
解码器配置完成前丢失。现在视频包严格串行消费，并在主进程缓存最近 GOP，
独立查看窗口打开时会先回放关键帧及其后续帧。

## 自定义窗口

主窗口使用 Electron 的 DWM 支持路径，不在 CSS 中伪造圆角：

- `titleBarStyle: 'hidden'`
- `titleBarOverlay` 提供原生最小化、最大化、关闭按钮与 Snap Layouts
- `backgroundMaterial: 'mica'`
- 窗口背景使用透明合成色 `#00000000`，但不设置 `transparent: true`
- `roundedCorners: true`
- `thickFrame: true`
- `hasShadow: true`
- 不使用 `transparent: true`

窗口顶部 40 px 由页面自绘内容，拖动区使用 `-webkit-app-region: drag`。
窗口外轮廓、圆角、阴影和系统动画仍由 DWM 处理。Windows 11 22H2 及以上使用
Mica。顶部标题栏使用透明 `titleBarOverlay` 与原生按钮合成，左侧侧栏和标题栏
都透出系统材质；页面内容区仍铺白色或浅灰底色。

## 运行时资源

### Android platform-tools

- 来源：Google Android SDK Platform-Tools 官方包
- 版本：37.0.3
- 下载：`https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip`
- 官方清单 SHA-1：`7fea85bc18d0480bc81d3603952d666f49496e5a`
- 下载包 SHA-256：`89d108360a3bf2924d3bea837239edaccc22fd6ff5befd3787c4348a9fe4f09d`

| 文件 | SHA-256 |
|---|---|
| `adb.exe` | `bae5ce98846b19caa74a34900850caa8b21d01976932b2ad83baeb5de5651aee` |
| `AdbWinApi.dll` | `ed20abfb8b423029a2278d3947c1a1235774afd1b0e0e08405591e6f1d237a49` |
| `AdbWinUsbApi.dll` | `ac658211ac7991ce581f4f2efff86358abdca8eb1bc0f38d7686cbf4215f7c1f` |
| `NOTICE.txt` | `50ba5419a9e1f9e1236dec2aabb18c0a179d225e29155567c9b0baf2fc94a302` |

应用首次启动会把 platform-tools 复制到稳定的 userData 运行目录：

```text
%APPDATA%\同行者设备测试助手\runtime\platform-tools\adb.exe
```

portable 版本每次会解压到不同的临时目录；固定 adb.exe 路径后，Windows
防火墙只需在首次运行时确认一次，后续启动不会因为可执行文件路径变化重复询问。

### 原项目组件

以下文件从 `Sources/TXZRemote/Resources` 原样复制，未替换版本：

| 文件 | SHA-256 |
|---|---|
| `txz-vmic.jar` | `9b1cb08a53873814d17c0a80c0a3eedbed84cc36414a37fc06ccc53dd34a53cd` |
| `scrcpy-server` | `764eb6f79811d5211fe9df341120882ba9994c7a61b897d7bf3fb662e53bc536` |
| `scrcpy-LICENSE.txt` | 原样复制到 `resources/licenses/` |

应用还包含 `resources/app-icon.png` 与构建用 `build/icon.ico`。图标沿用
原版的蓝色渐变底与白色广播波纹。

## 打包结构

portable 构建的主要结构：

```text
dist/
├─ 同行者设备测试助手-1.0.0-x64.exe
└─ win-unpacked/
   ├─ 同行者设备测试助手.exe
   └─ resources/
      ├─ app.asar
      └─ resources/
         ├─ app-icon.png
         ├─ platform-tools/adb.exe
         ├─ txz-vmic.jar
         ├─ scrcpy-server
         └─ licenses/scrcpy-LICENSE.txt
```

应用 appId 为 `com.local.txzremote`，npm 包名为 `txz-remote-windows`。
Windows 产品名为“同行者设备测试助手”，内部可执行文件名由 electron-builder
根据产品名生成。

最终产物：

```text
dist/同行者设备测试助手-1.0.0-x64.exe
SHA-256 2AD659038CB8B66071852485674DE692DDF8D4DB629CC0F34CE8F1367A95CC5C
```

## 已知限制

- 未配置代码签名证书，当前为未签名应用，首次运行可能出现 SmartScreen 提示。
- 仅配置 x64，未生成 arm64 构建。
- 首次启动 ADB 服务时 Windows 防火墙可能询问是否允许 `adb.exe` 访问网络。
  这是随包 platform-tools 的系统首次运行行为，不是应用发起的外部网络上传。
- Mica 需要 Windows 11 22H2 及以上；旧系统使用浅色半透明回退。
- WebCodecs H.264 解码依赖系统 Chromium/GPU 支持，极少数机器可能回退失败。
- 虚拟麦克风、真实车机和 Edge TTS 仍未完成全部真机回归。
- 语音助手实时日志 UI 保持移除，后端解析器保留。

