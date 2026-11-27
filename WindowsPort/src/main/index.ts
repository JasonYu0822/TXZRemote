import { app, nativeTheme, session, shell } from 'electron'
import { IPC_CHANNELS } from '../shared/api'
import { AppController } from './services/app/appController'
import { adbRunner } from './services/adb/adbRunner'
import { SettingsStore } from './services/settings/settingsStore'
import { registerAppIpc } from './ipc/appIpc'
import { registerSessionIpc } from './ipc/sessionIpc'
import { installApplicationMenu } from './menu'
import { WindowManager } from './windowManager'
import { prepareStableAdbRuntime } from './services/resources/runtimeResources'

const APP_ID = 'com.local.txzremote'
const PRODUCT_NAME = '同行者设备测试助手'

app.setName(PRODUCT_NAME)
app.setAppUserModelId(APP_ID)
nativeTheme.themeSource = 'light'

const hasLock = app.requestSingleInstanceLock()

if (!hasLock) {
  app.quit()
} else {
  let controller: AppController | null = null
  let windows: WindowManager | null = null
  let mirrorRunning = (): boolean => false
  let cleanupStarted = false
  let cleanupFinished = false

  function createWindows(): WindowManager {
    let managerRef: WindowManager | null = null
    const manager: WindowManager = new WindowManager({
      closeRequest: () => ({
        mirroring: mirrorRunning(),
        monitorOpen: managerRef?.hasMonitor ?? false
      }),
      onMonitorClosed: () => {
        controller?.changed()
      },
      onMainClosed: () => {
        // Main window close is application exit. Let Electron finish the
        // window-all-closed path, then run cleanup in before-quit.
      }
    })
    managerRef = manager
    windows = manager
    return manager
  }

  app.on('second-instance', () => {
    windows?.createMainWindow()
  })

  app.whenReady().then(() => {
    session.defaultSession.setPermissionRequestHandler(
      (_webContents, _permission, callback) => callback(false)
    )
    session.defaultSession.setPermissionCheckHandler(() => false)

    const stableAdb = prepareStableAdbRuntime()
    if (stableAdb) adbRunner.configureBundledPath(stableAdb)
    const appController = new AppController(
      adbRunner,
      SettingsStore.inUserData(app.getPath('userData'))
    )
    controller = appController

    const manager = createWindows()
    registerAppIpc({
      appController,
      windows: manager
    })
    registerSessionIpc(appController)
    appController.on('state', (snapshot) => {
      manager.broadcast(IPC_CHANNELS.onSnapshot, snapshot)
    })
    appController.mirror.on('snapshot', (snapshot) => {
      manager.broadcast(IPC_CHANNELS.onMirrorSnapshot, snapshot)
    })
    appController.mirror.on('video', (packet) => {
      manager.broadcast(IPC_CHANNELS.onMirrorVideo, packet)
    })
    appController.virtualMic.on('snapshot', (snapshot) => {
      manager.broadcast(IPC_CHANNELS.onVirtualMicSnapshot, snapshot)
    })
    mirrorRunning = () => appController.mirror.isRunning

    installApplicationMenu(manager, {
      refreshDevices: () => {
        void appController.refreshDevices()
      },
      connect: () => {
        void appController.connect()
      },
      disconnectAll: () => {
        void appController.disconnectAll()
      },
      restartAdb: () => {
        void appController.restartAdbServer()
      },
      stopMirror: () => {
        void appController.mirror.stop()
      },
      sendBroadcast: () => {
        void appController.sendBroadcast()
      }
    })

    manager.createMainWindow()
    appController.bootstrap()

    app.on('activate', () => {
      manager.createMainWindow()
    })
  })

  app.on('web-contents-created', (_event, contents) => {
    contents.setWindowOpenHandler(({ url }) => {
      if (url.startsWith('https://')) {
        void shell.openExternal(url)
      }
      return { action: 'deny' }
    })
  })

  app.on('window-all-closed', () => {
    app.quit()
  })

  app.on('before-quit', (event) => {
    if (cleanupFinished) return
    event.preventDefault()
    if (cleanupStarted) return
    cleanupStarted = true

    const timeout = new Promise<void>((resolve) => {
      setTimeout(resolve, 8_000)
    })
    const task = (async () => {
      if (controller) await controller.shutdownForTermination()
    })()

    void Promise.race([task, timeout]).finally(() => {
      cleanupFinished = true
      windows?.prepareToQuit()
      app.quit()
    })
  })

  app.on('will-quit', () => {
    session.defaultSession.clearStorageData()
  })

}

