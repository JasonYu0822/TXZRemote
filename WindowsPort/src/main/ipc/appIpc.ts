import { writeFileSync } from 'node:fs'
import {
  app,
  ipcMain
} from 'electron'
import type {
  AppInfo,
  ApplyMockLocationInput,
  EnqueuePcmInput,
  MockLocationCoordinate,
  MockLocationPlace,
  MockLocationProvider,
  ProcessInfo,
  RuntimeStatus,
  SendCallEventInput
} from '../../shared/domain'
import { IPC_CHANNELS } from '../../shared/api'
import type { AppController } from '../services/app/appController'
import {
  chooseAdbExecutable,
  chooseApk,
  chooseExportDirectory,
  chooseLogPath,
  chooseRfFile,
  chooseScreenshotPath,
  chooseWavPath,
  readFileBytes
} from '../services/files/fileService'
import {
  reverseGeocode,
  searchPlaces
} from '../services/location/geocodeService'
import { getRuntimeStatus } from '../services/resources/resourceService'
import type { WindowManager } from '../windowManager'
import { isTrustedSender } from './trust'

export interface AppIpcContext {
  appController: AppController
  windows: WindowManager
}

function handle<TArgs extends unknown[], TResult>(
  channel: string,
  listener: (...args: TArgs) => TResult | Promise<TResult>
): void {
  ipcMain.handle(channel, (event, ...args) => {
    if (!isTrustedSender(event)) throw new Error('IPC sender is not trusted')
    return listener(...(args as TArgs))
  })
}

export function registerAppIpc(context: AppIpcContext): void {
  const { appController: controller, windows } = context
  const mainWindow = (): Electron.BrowserWindow | null => windows.main

  handle<[], AppInfo>(IPC_CHANNELS.getAppInfo, () => ({
    name: app.getName(),
    version: app.getVersion(),
    platform: process.platform,
    arch: process.arch,
    isPackaged: app.isPackaged
  }))

  handle<[], RuntimeStatus>(IPC_CHANNELS.getRuntimeStatus, () =>
    getRuntimeStatus()
  )

  handle(IPC_CHANNELS.getSnapshot, () => controller.snapshot())
  handle(IPC_CHANNELS.setAdbMode, (mode: 'bundled' | 'custom') =>
    controller.setAdbMode(mode)
  )
  handle(IPC_CHANNELS.setAdbCustomPath, (path: string) =>
    controller.setAdbCustomPath(path)
  )
  handle(IPC_CHANNELS.chooseAdbPath, async () => {
    const path = await chooseAdbExecutable(mainWindow())
    if (!path) return null
    await controller.setAdbMode('custom')
    await controller.setAdbCustomPath(path)
    await controller.applyAdbSettings()
    return path
  })
  handle(IPC_CHANNELS.applyAdbSettings, () =>
    controller.applyAdbSettings()
  )
  handle(IPC_CHANNELS.setRestartAdb, (enabled: boolean) =>
    controller.setRestartAdbOnLaunch(enabled)
  )
  handle(IPC_CHANNELS.restartAdb, () => controller.restartAdbServer())
  handle(IPC_CHANNELS.refreshDevices, () => controller.refreshDevices())
  handle(IPC_CHANNELS.selectDevice, async (serial: string) => {
    const device = controller.devices.find((item) => item.serial === serial)
    if (device) await controller.selectDevice(device)
  })
  handle(
    IPC_CHANNELS.renameDevice,
    (serial: string, name: string) => {
      controller.setNickname(serial, name)
    }
  )
  handle(IPC_CHANNELS.disconnectAll, () => controller.disconnectAll())

  handle(
    IPC_CHANNELS.setPairField,
    (
      field:
        | 'pairHost'
        | 'pairPort'
        | 'pairCode'
        | 'connectHost'
        | 'connectPort',
      value: string
    ) => controller.setPairField(field, value)
  )
  handle(IPC_CHANNELS.pair, () => controller.pair())
  handle(IPC_CHANNELS.connect, () => controller.connect())
  handle(IPC_CHANNELS.startQrPairing, () => controller.startQrPairing())
  handle(IPC_CHANNELS.cancelQrPairing, () => controller.cancelQrPairing())

  handle(IPC_CHANNELS.setBroadcastText, (text: string) =>
    controller.setBroadcastText(text)
  )
  handle(IPC_CHANNELS.setBroadcastAction, (action: string) =>
    controller.setBroadcastAction(action)
  )
  handle(IPC_CHANNELS.setUriTemplate, (template: string) =>
    controller.setUriTemplate(template)
  )
  handle(IPC_CHANNELS.setBroadcastExtraArgs, (extra: string) =>
    controller.setBroadcastExtraArgs(extra)
  )
  handle(IPC_CHANNELS.sendBroadcast, () => controller.sendBroadcast())
  handle(IPC_CHANNELS.toggleVoiceFavorite, (text: string) =>
    controller.toggleVoiceFavorite(text)
  )
  handle(IPC_CHANNELS.setCaptureLogcat, (enabled: boolean) =>
    controller.setCaptureLogcatOnLog(enabled)
  )
  handle(IPC_CHANNELS.clearLogs, () => controller.clearLogs())
  handle(IPC_CHANNELS.exportLogs, async () => {
    const path = await chooseLogPath(mainWindow())
    if (!path) return
    writeFileSync(path, controller.logText, 'utf8')
    controller.log('success', '日志已导出', path)
  })

  handle(IPC_CHANNELS.quickAction, (action: string) =>
    controller.runQuickAction(
      action as Parameters<AppController['runQuickAction']>[0]
    )
  )
  handle(IPC_CHANNELS.remoteKey, (key: string) =>
    controller.pressRemoteKey(
      key as Parameters<AppController['pressRemoteKey']>[0]
    )
  )
  handle(IPC_CHANNELS.callEvent, (input: SendCallEventInput) =>
    controller.sendCallEvent(input)
  )
  handle(IPC_CHANNELS.loadProcesses, (force: boolean): Promise<ProcessInfo[]> =>
    controller.loadProcesses(force)
  )
  handle(IPC_CHANNELS.killProcess, (pid: string) =>
    controller.killProcess(pid)
  )
  handle(IPC_CHANNELS.forceStopProcess, (pid: string) =>
    controller.forceStopProcess(pid)
  )
  handle(IPC_CHANNELS.clearAppData, (pid: string) =>
    controller.clearAppData(pid)
  )
  handle(IPC_CHANNELS.uninstallApp, (pid: string) =>
    controller.uninstallApp(pid)
  )
  handle(IPC_CHANNELS.chooseAndInstallApk, async () => {
    const path = await chooseApk(mainWindow())
    if (path) await controller.installApk(path)
  })
  handle(IPC_CHANNELS.captureScreenshot, async () => {
    const path = await chooseScreenshotPath(mainWindow())
    if (path) await controller.captureScreenshot(path)
  })
  handle(IPC_CHANNELS.exportTxzLog, async () => {
    const directory = await chooseExportDirectory(
      mainWindow(),
      '保存 TXZ 日志压缩包'
    )
    if (directory) {
      await controller.exportRemoteZip(
        '/sdcard/txz/log',
        'txz_log',
        directory
      )
    }
  })
  handle(IPC_CHANNELS.exportVoiceRecordings, async () => {
    const directory = await chooseExportDirectory(
      mainWindow(),
      '保存设备录音压缩包'
    )
    if (directory) {
      await controller.exportRemoteZip(
        '/sdcard/txz/voice',
        'txz_voice',
        directory
      )
    }
  })
  handle(IPC_CHANNELS.decodeRf, async (userKey: string) => {
    const input = await chooseRfFile(mainWindow())
    if (!input) return
    const output = await chooseWavPath(mainWindow(), input)
    if (!output) return
    controller.decodeRf(input, output, userKey)
  })
  handle(IPC_CHANNELS.readFile, (path: string) => {
    if (path !== controller.decodedAudioPath) {
      throw new Error('只允许读取本次解码生成的文件')
    }
    return readFileBytes(path)
  })

  handle(
    IPC_CHANNELS.setMicMuteMode,
    (mode: 'app' | 'device') => controller.micMute.setMode(mode)
  )
  handle(IPC_CHANNELS.setMicMutePackage, (packageName: string) => {
    controller.micMute.setPackageName(packageName)
  })
  handle(IPC_CHANNELS.setMicMute, (enabled: boolean) =>
    controller.micMute.setEnabled(enabled)
  )
  handle(IPC_CHANNELS.refreshMicMute, (force: boolean) =>
    controller.micMute.refresh(force)
  )
  handle(IPC_CHANNELS.loadMicMutePackages, () =>
    controller.micMute.loadPackages()
  )
  handle(IPC_CHANNELS.forceDisableMicMute, () =>
    controller.micMute.forceDisable()
  )

  handle(
    IPC_CHANNELS.searchPlaces,
    (query: string): Promise<MockLocationPlace[]> => searchPlaces(query)
  )
  handle(
    IPC_CHANNELS.reverseGeocode,
    (coordinate: MockLocationCoordinate): Promise<MockLocationPlace | null> =>
      reverseGeocode(coordinate)
  )
  handle(
    IPC_CHANNELS.adoptMockLocation,
    (
      place: MockLocationPlace,
      provider: MockLocationProvider,
      accuracy: number
    ) => controller.mockLocation.adopt(place, provider, accuracy)
  )
  handle(
    IPC_CHANNELS.applyMockLocation,
    (input: ApplyMockLocationInput) =>
      controller.mockLocation.apply(
        input.place,
        input.provider,
        input.accuracy
      )
  )
  handle(
    IPC_CHANNELS.updateMockLocation,
    (input: ApplyMockLocationInput) =>
      controller.mockLocation.update(input.place, input.accuracy)
  )
  handle(IPC_CHANNELS.stopMockLocation, () =>
    controller.mockLocation.stop()
  )
  handle(IPC_CHANNELS.restoreMockLocation, () => {
    controller.mockLocation.restoreForTarget()
  })

  handle(IPC_CHANNELS.setFreeCommand, (command: string) =>
    controller.setFreeCommand(command)
  )
  handle(IPC_CHANNELS.runFreeCommand, () => controller.runFreeCommand())
  handle('app:navigate', (section: string) => {
    windows.sendCommand({
      kind: 'navigate',
      section: section as never
    })
  })
}

