import { join } from 'node:path'
import { release as osRelease } from 'node:os'
import {
  app,
  BrowserWindow,
  ipcMain,
  nativeTheme
} from 'electron'
import type { AppCommand, CloseRequest } from '../shared/domain'
import { IPC_CHANNELS } from '../shared/api'

const PRODUCT_NAME = '同行者设备测试助手'

function supportsMica(): boolean {
  const build = Number(osRelease().split('.')[2] ?? 0)
  return build >= 22_621
}

export interface WindowManagerOptions {
  closeRequest: () => CloseRequest
  onMonitorClosed?: () => void
  onMainClosed?: () => void
}

export class WindowManager {
  private mainWindow: BrowserWindow | null = null
  private monitorWindow: BrowserWindow | null = null
  private allowMainClose = false
  private closePromptOpen = false

  constructor(private readonly options: WindowManagerOptions) {
    ipcMain.handle(IPC_CHANNELS.confirmClose, () => {
      this.confirmClose()
    })
    ipcMain.handle(IPC_CHANNELS.cancelClose, () => {
      this.closePromptOpen = false
    })
    ipcMain.handle(IPC_CHANNELS.openMonitorWindow, () => {
      this.openMonitorWindow()
    })
    ipcMain.handle(IPC_CHANNELS.closeMonitorWindow, () => {
      this.monitorWindow?.close()
    })

    nativeTheme.themeSource = 'light'
  }

  get main(): BrowserWindow | null {
    return this.mainWindow
  }

  get monitor(): BrowserWindow | null {
    return this.monitorWindow
  }

  get hasMonitor(): boolean {
    return Boolean(this.monitorWindow && !this.monitorWindow.isDestroyed())
  }

  createMainWindow(): BrowserWindow {
    if (this.mainWindow && !this.mainWindow.isDestroyed()) {
      this.mainWindow.show()
      this.mainWindow.focus()
      return this.mainWindow
    }

    const useMica = supportsMica()
    const window = new BrowserWindow({
      width: 1120,
      height: 760,
      minWidth: 860,
      minHeight: 660,
      show: false,
      title: PRODUCT_NAME,
      icon: app.isPackaged
        ? join(process.resourcesPath, 'resources', 'app-icon.png')
        : join(app.getAppPath(), 'build', 'icon.png'),
      // Keep the native DWM frame. `transparent: true` turns the window into
      // a layered window on Windows and loses native rounding, shadow and
      // some of the shell animations. Mica is requested through DWM instead.
      backgroundColor: useMica ? '#00000000' : '#f5f5f5',
      backgroundMaterial: useMica ? 'mica' : 'none',
      roundedCorners: true,
      thickFrame: true,
      hasShadow: true,
      titleBarStyle: 'hidden',
      titleBarOverlay: this.titleBarOverlay(),
      autoHideMenuBar: true,
      useContentSize: true,
      webPreferences: this.webPreferences()
    })
    this.configureWindow(window)
    window.once('ready-to-show', () => window.show())
    window.on('close', (event) => {
      if (this.allowMainClose) return
      const impact = this.options.closeRequest()
      if (!impact.mirroring && !impact.monitorOpen) return
      event.preventDefault()
      if (this.closePromptOpen) return
      this.closePromptOpen = true
      this.send(window, IPC_CHANNELS.onCloseRequest, impact)
    })
    window.on('closed', () => {
      this.mainWindow = null
      this.options.onMainClosed?.()
    })
    this.loadRenderer(window, 'main')
    this.mainWindow = window
    return window
  }

  openMonitorWindow(): BrowserWindow {
    if (this.monitorWindow && !this.monitorWindow.isDestroyed()) {
      if (this.monitorWindow.isMinimized()) this.monitorWindow.restore()
      this.monitorWindow.show()
      this.monitorWindow.focus()
      return this.monitorWindow
    }

    const window = new BrowserWindow({
      width: 760,
      height: 680,
      minWidth: 480,
      minHeight: 360,
      show: false,
      title: '独立查看',
      icon: app.isPackaged
        ? join(process.resourcesPath, 'resources', 'app-icon.png')
        : join(app.getAppPath(), 'build', 'icon.png'),
      backgroundColor: '#000000',
      titleBarStyle: 'hidden',
      titleBarOverlay: this.titleBarOverlay(),
      roundedCorners: true,
      thickFrame: true,
      hasShadow: true,
      autoHideMenuBar: true,
      useContentSize: true,
      webPreferences: this.webPreferences()
    })
    this.configureWindow(window)
    window.once('ready-to-show', () => window.show())
    window.on('closed', () => {
      this.monitorWindow = null
      this.options.onMonitorClosed?.()
    })
    this.loadRenderer(window, 'monitor')
    this.monitorWindow = window
    return window
  }

  closeMonitorWindow(): void {
    this.monitorWindow?.close()
  }

  sendCommand(command: AppCommand): void {
    if (this.mainWindow && !this.mainWindow.isDestroyed()) {
      this.send(this.mainWindow, IPC_CHANNELS.onCommand, command)
    }
  }

  broadcast(channel: string, payload?: unknown): void {
    for (const window of [this.mainWindow, this.monitorWindow]) {
      if (window && !window.isDestroyed()) {
        this.send(window, channel, payload)
      }
    }
  }

  prepareToQuit(): void {
    this.allowMainClose = true
    if (this.monitorWindow && !this.monitorWindow.isDestroyed()) {
      this.monitorWindow.close()
    }
    if (this.mainWindow && !this.mainWindow.isDestroyed()) {
      this.mainWindow.close()
    }
  }

  private confirmClose(): void {
    this.closePromptOpen = false
    this.allowMainClose = true
    if (this.monitorWindow && !this.monitorWindow.isDestroyed()) {
      this.monitorWindow.close()
    }
    this.mainWindow?.close()
  }

  private configureWindow(window: BrowserWindow): void {
    window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }))
    window.webContents.on('will-navigate', (event) => event.preventDefault())
    window.on('unresponsive', () => {
      window.webContents.send(
        IPC_CHANNELS.onCommand,
        { kind: 'refresh' } satisfies AppCommand
      )
    })
  }

  private webPreferences(): Electron.WebPreferences {
    return {
      preload: join(__dirname, '../preload/index.js'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      allowRunningInsecureContent: false,
      spellcheck: false
    }
  }

  private loadRenderer(window: BrowserWindow, role: 'main' | 'monitor'): void {
    if (!app.isPackaged && process.env.ELECTRON_RENDERER_URL) {
      const url = new URL(process.env.ELECTRON_RENDERER_URL)
      url.searchParams.set('role', role)
      void window.loadURL(url.toString())
      return
    }
    void window.loadFile(join(__dirname, '../renderer/index.html'), {
      query: { role }
    })
  }

  private send(
    window: BrowserWindow,
    channel: string,
    payload?: unknown
  ): void {
    if (!window.isDestroyed()) {
      window.webContents.send(channel, payload)
    }
  }

  private titleBarOverlay(): Electron.TitleBarOverlay {
    return { color: '#00000000', symbolColor: '#1c1c1e', height: 40 }
  }
}

