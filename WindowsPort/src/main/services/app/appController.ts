import { randomBytes, randomInt } from 'node:crypto'
import {
  existsSync,
  readFileSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { join } from 'node:path'
import { EventEmitter } from 'node:events'
import type {
  AdbDevice,
  AppSnapshot,
  LogEntry,
  LogLevel,
  ProcessInfo,
  QRPayload,
  QRPairState,
  SendCallEventInput,
  VoiceHistoryEntry
} from '../../../shared/domain'
import {
  applicationPackage,
  broadcastArgs,
  broadcastBlockingReason,
  callEventArgs,
  commandArgsFor,
  commandTokens,
  deviceToolBlockingReason,
  GLOBAL_ADB_COMMANDS,
  LOG_LEVEL_SYMBOL,
  makeAddress,
  makeDataUri,
  parsePS,
  quickActionArgs,
  QUICK_ACTIONS,
  remoteKeyArgs,
  REMOTE_KEYS,
  toggleVoiceFavorite,
  updateVoiceHistory,
  type CallEvent,
  type DeviceToolState,
  type QuickActionId,
  type RemoteKeyId
} from '../../../shared/model/commands'
import {
  autoSelectedSerial,
  parseAdbDevices,
  parseDeviceScreenState,
  reconciledSelection,
  resolveTargetSerial,
  stableKey
} from '../../../shared/model/device'
import { decodeRF } from '../../../shared/model/rf'
import { adbOutputIndicatesFailure } from '../adb/adbFailure'
import type { AdbRunner } from '../adb/adbRunner'
import {
  stagingRoot,
  uniqueArchivePath,
  zipDirectory
} from '../files/fileService'
import {
  MockLocationService,
  type MockLocationHost
} from '../location/mockLocationService'
import {
  MicMuteService,
  type MicMuteHost
} from '../micMute/micMuteService'
import { MirrorController } from '../mirror/mirrorController'
import type { SettingsStore } from '../settings/settingsStore'
import { VirtualMicController } from '../virtualMic/virtualMicController'
import {
  availableLogcatSerial,
  formatLogcatSection,
  isTargetedAdbArgs,
  logcatArgs
} from './logcat'

const LOG_LIMIT = 800

export class AppController
  extends EventEmitter
  implements MicMuteHost, MockLocationHost
{
  readonly adb: AdbRunner
  readonly settings: SettingsStore
  readonly micMute: MicMuteService
  readonly mockLocation: MockLocationService
  readonly mirror: MirrorController
  readonly virtualMic: VirtualMicController

  adbMode: 'bundled' | 'custom'
  adbCustomPath: string
  adbVersion: string | null = null
  adbSource = ''
  adbMissing = false
  restartAdbOnLaunch: boolean
  captureLogcatOnLog: boolean

  devices: AdbDevice[] = []
  selectedSerial: string | null = null
  selectedStableKey: string | null = null
  deviceScreenState: 'unknown' | 'unlocked' | 'locked' | 'screenOff' =
    'unknown'

  pairHost: string
  pairPort: string
  pairCode = ''
  connectHost: string
  connectPort: string

  qrPayload: QRPayload | null = null
  qrState: QRPairState = { kind: 'idle' }

  voiceText = '打开空调'
  broadcastAction = 'com.txznet.txz.invoke'
  uriTemplate =
    'txznet://com.txznet.txz/comm.asr.startWithRawText'
  broadcastExtraArgs = ''
  voiceHistory: VoiceHistoryEntry[]

  processes: ProcessInfo[] = []
  processesSerial: string | null = null
  processLoading = false
  decodedAudioPath: string | null = null

  freeCommand = 'shell dumpsys window displays'
  logs: LogEntry[] = []
  busy = false

  screenMirrorActive = false
  virtualMicActive = false
  private screenMirrorSerial: string | null = null
  private virtualMicSerial: string | null = null

  nicknames: Record<string, string>

  private pollTimer: NodeJS.Timeout | null = null
  private refreshing = false
  private screenQueryInFlight = false
  private deviceScreenStateSerial: string | null = null
  private qrGeneration = 0
  private emitScheduled = false
  private stopped = false
  private logcatQueue: Promise<void> = Promise.resolve()
  private queuedLogcatCaptures = 0

  constructor(adb: AdbRunner, settings: SettingsStore) {
    super()
    this.adb = adb
    this.settings = settings
    const value = settings.current
    this.adbMode = value.adbMode
    this.adbCustomPath = value.adbCustomPath
    this.restartAdbOnLaunch = value.restartAdbOnLaunch
    this.captureLogcatOnLog = value.captureLogcatOnLog
    this.nicknames = { ...value.nicknames }
    this.pairHost = value.pairHost
    this.pairPort = value.pairPort
    this.connectHost = value.connectHost
    this.connectPort = value.connectPort
    this.voiceHistory = [...value.voiceHistory]
    this.adb.configure(this.adbMode, this.adbCustomPath)
    this.syncAdbAvailability()

    this.micMute = new MicMuteService(this)
    this.mockLocation = new MockLocationService(this)
    this.mirror = new MirrorController(this, {
      controlEnabled: value.screenMirrorControlEnabled
    })
    this.virtualMic = new VirtualMicController(this)
    this.mirror.on('snapshot', () => this.changed())
    this.virtualMic.on('snapshot', () => this.changed())
  }

  get targetSerial(): string | null {
    if (this.screenMirrorActive && this.screenMirrorSerial) {
      return this.screenMirrorSerial
    }
    if (this.virtualMicActive && this.virtualMicSerial) {
      return this.virtualMicSerial
    }
    return resolveTargetSerial(this.devices, this.selectedSerial)
  }

  get targetDevice(): AdbDevice | null {
    const serial = this.targetSerial
    return serial
      ? this.devices.find((device) => device.serial === serial) ?? null
      : null
  }

  get selectedDevice(): AdbDevice | null {
    return this.selectedSerial
      ? this.devices.find(
          (device) => device.serial === this.selectedSerial
        ) ?? null
      : null
  }

  get adbCurrentPath(): string {
    return this.adb.binaryPath ?? '未找到 adb'
  }

  get adbOverrideProblem(): string | null {
    return this.adb.overrideProblem
  }

  get deviceToolBlockingReason(): string {
    return this.toolBlockingReason()
  }

  get mirrorControlPreference(): boolean {
    return this.settings.current.screenMirrorControlEnabled
  }

  get broadcastBlockingReason(): string {
    return broadcastBlockingReason({
      adbMissing: this.adbMissing,
      busy: this.busy,
      selectedSerial: this.selectedSerial,
      targetSerial: this.targetSerial,
      voiceText: this.voiceText,
      broadcastAction: this.broadcastAction,
      uriTemplate: this.uriTemplate
    })
  }

  get dataUri(): string {
    return makeDataUri(this.uriTemplate, this.voiceText, false)
  }

  get broadcastArgs(): string[] {
    return broadcastArgs(
      this.broadcastAction,
      this.dataUri,
      this.broadcastExtraArgs,
      this.targetSerial
    )
  }

  get pairAddress(): string | null {
    return makeAddress(this.pairHost, this.pairPort)
  }

  get connectAddress(): string | null {
    return makeAddress(this.connectHost, this.connectPort)
  }

  get pairBlockingReason(): string {
    if (this.adbMissing) return 'ADB 不可用，请检查连接环境'
    if (this.busy) return '等待当前操作完成'
    if (!this.pairHost.trim()) return '请填写设备弹窗里的 IP 地址'
    if (!this.pairAddress) return '配对端口应为 1–65535 之间的数字'
    const code = this.pairCode.trim()
    if (!code) return '请填写设备弹窗里的 6 位配对码'
    if (!/^\d{6}$/.test(code)) return '配对码应为 6 位数字'
    return ''
  }

  get connectBlockingReason(): string {
    if (this.adbMissing) return 'ADB 不可用，请检查连接环境'
    if (this.busy) return '等待当前操作完成'
    if (!this.connectHost.trim()) {
      return '请填写「无线调试」主界面的 IP 地址'
    }
    if (!this.connectAddress) {
      return '连接端口应为 1–65535 之间的数字'
    }
    return ''
  }

  get freeCommandBlockingReason(): string {
    if (this.adbMissing) return 'ADB 不可用，请检查连接环境'
    if (this.busy) return '等待当前操作完成'
    const tokens = commandTokens(this.freeCommand)
    if (tokens.length === 0) return '请输入 adb 指令'
    const destructive =
      tokens[0] === 'kill-server' ||
      (tokens[0] === 'disconnect' && !tokens.includes('-s')) ||
      (tokens[0] === 'forward' &&
        tokens.slice(1).includes('--remove-all'))
    if (this.screenMirrorActive && destructive) {
      return '投屏中不能重启 adb 服务、断开设备或移除全部端口转发'
    }
    if (this.virtualMicActive && destructive) {
      return '虚拟麦克风运行中不能重启 adb 服务、断开设备或移除全部端口转发'
    }
    if (GLOBAL_ADB_COMMANDS.has(tokens[0])) return ''
    if (!this.targetSerial) {
      return this.selectedSerial === null
        ? '设备级命令需要先在左侧选中一台在线设备'
        : '设备已离线，请重新连接或选择其他设备'
    }
    return ''
  }

  get freeCommandPreview(): string {
    if (commandTokens(this.freeCommand).length === 0) return ''
    return this.adb.display(
      commandArgsFor(this.freeCommand, this.targetSerial)
    )
  }

  get logText(): string {
    return [...this.logs]
      .reverse()
      .map((entry) => {
        let line = `[${new Date(entry.date).toLocaleTimeString('zh-CN', {
          hour12: false
        })}] ${LOG_LEVEL_SYMBOL[entry.level]} ${entry.text}`
        if (entry.detail) {
          line += `\n${entry.detail
            .split(/\r?\n/)
            .map((part) => `    ${part}`)
            .join('\n')}`
        }
        return line
      })
      .join('\n')
  }

  changed(): void {
    if (this.emitScheduled) return
    this.emitScheduled = true
    queueMicrotask(() => {
      this.emitScheduled = false
      this.emit('state', this.snapshot())
    })
  }

  snapshot(): AppSnapshot {
    const args = this.broadcastArgs
    const pairAddress = this.pairAddress
    const connectAddress = this.connectAddress
    return {
      adbMode: this.adbMode,
      adbCustomPath: this.adbCustomPath,
      adbCurrentPath: this.adbCurrentPath,
      adbVersion: this.adbVersion,
      adbSource: this.adbSource,
      adbMissing: this.adbMissing,
      adbOverrideProblem: this.adbOverrideProblem,
      restartAdbOnLaunch: this.restartAdbOnLaunch,
      captureLogcatOnLog: this.captureLogcatOnLog,
      devices: this.devices,
      selectedSerial: this.selectedSerial,
      selectedStableKey: this.selectedStableKey,
      targetSerial: this.targetSerial,
      targetDevice: this.targetDevice,
      deviceScreenState: this.deviceScreenState,
      nicknames: this.nicknames,
      pairHost: this.pairHost,
      pairPort: this.pairPort,
      pairCode: this.pairCode,
      connectHost: this.connectHost,
      connectPort: this.connectPort,
      qrPayload: this.qrPayload,
      qrState: this.qrState,
      voiceText: this.voiceText,
      broadcastAction: this.broadcastAction,
      uriTemplate: this.uriTemplate,
      broadcastExtraArgs: this.broadcastExtraArgs,
      voiceHistory: this.voiceHistory,
      processes: this.processes,
      processesSerial: this.processesSerial,
      processLoading: this.processLoading,
      decodedAudioPath: this.decodedAudioPath,
      freeCommand: this.freeCommand,
      micMute: this.micMute.snapshot(),
      mockLocation: this.mockLocation.snapshot(),
      logs: this.logs,
      busy: this.busy,
      screenMirrorActive: this.screenMirrorActive,
      virtualMicActive: this.virtualMicActive,
      canSendBroadcast: this.broadcastBlockingReason === '',
      broadcastBlockingReason: this.broadcastBlockingReason,
      broadcastArgs: args,
      broadcastPreview: args.length > 0 ? this.adb.display(args) : '',
      dataUri: this.dataUri,
      canPair: this.pairBlockingReason === '',
      pairBlockingReason: this.pairBlockingReason,
      pairAddress,
      pairPreview:
        pairAddress && this.pairCode.trim()
          ? this.adb.display([
              'pair',
              pairAddress,
              this.pairCode.trim()
            ])
          : '',
      canConnect: this.connectBlockingReason === '',
      connectBlockingReason: this.connectBlockingReason,
      connectAddress,
      connectPreview: connectAddress
        ? this.adb.display(['connect', connectAddress])
        : '',
      deviceToolBlockingReason: this.toolBlockingReason(),
      canRunFreeCommand: this.freeCommandBlockingReason === '',
      freeCommandBlockingReason: this.freeCommandBlockingReason,
      freeCommandPreview: this.freeCommandPreview
    }
  }

  bootstrap(): void {
    if (this.stopped) return
    this.log('info', '启动应用', this.adbCurrentPath)
    void this.loadVersion()
    void (async () => {
      if (this.restartAdbOnLaunch && !this.adbMissing) {
        this.busy = true
        this.log(
          'info',
          '启动时重启 adb 服务',
          '让 mDNS 重新发现无线调试设备'
        )
        this.changed()
        await this.restartAdbServerAsync(false)
        this.busy = false
        await delay(3_000)
      }
      await this.refreshDevices()
      setTimeout(() => {
        void this.virtualMic.restorePendingMicIsolation()
      }, 6_000)
      if (this.pollTimer) clearInterval(this.pollTimer)
      this.pollTimer = setInterval(() => {
        void this.refreshDevices()
      }, 4_000)
    })()
  }

  shutdown(): void {
    this.stopped = true
    this.qrGeneration += 1
    if (this.pollTimer) {
      clearInterval(this.pollTimer)
      this.pollTimer = null
    }
  }

  async shutdownForTermination(): Promise<void> {
    this.shutdown()
    await Promise.allSettled([
      this.virtualMic.shutdownAndWait(),
      this.mirror.shutdownAndWait(),
      this.mockLocation.stopForTermination()
    ])
  }

  setMirrorControlPreference(enabled: boolean): void {
    this.settings.update({ screenMirrorControlEnabled: enabled })
    this.changed()
  }

  acquireBusy(): boolean {
    if (this.busy) {
      this.log('warning', '等待当前操作完成')
      return false
    }
    this.busy = true
    this.changed()
    return true
  }

  releaseBusy(): void {
    if (!this.busy) return
    this.busy = false
    this.changed()
  }

  setScreenMirrorActive(active: boolean, serial?: string | null): void {
    this.screenMirrorSerial = active ? serial ?? null : null
    if (this.screenMirrorActive !== active) {
      this.screenMirrorActive = active
      this.changed()
    }
  }

  setVirtualMicActive(active: boolean, serial?: string | null): void {
    this.virtualMicSerial = active ? serial ?? null : null
    if (this.virtualMicActive !== active) {
      this.virtualMicActive = active
      this.changed()
    }
  }

  log(
    level: LogLevel,
    text: string,
    detail?: string | null,
    options: { captureLogcat?: boolean } = {}
  ): string {
    const id = `${Date.now()}-${randomBytes(4).toString('hex')}`
    this.logs = [
      ...this.logs,
      {
        id,
        date: new Date().toISOString(),
        level,
        text,
        detail: detail || null
      }
    ]
    if (this.logs.length > LOG_LIMIT) {
      this.logs = this.logs.slice(this.logs.length - LOG_LIMIT)
    }
    this.changed()
    const captureLogcat =
      options.captureLogcat ??
      (level === 'success' || level === 'error')
    if (captureLogcat) this.scheduleLogcatCapture(id)
    return id
  }

  private scheduleLogcatCapture(entryId: string): void {
    const serial = availableLogcatSerial({
      enabled: this.captureLogcatOnLog,
      stopped: this.stopped,
      adbAvailable: Boolean(this.adb.binaryPath),
      targetSerial: this.targetSerial
    })
    if (!serial) return
    if (this.queuedLogcatCaptures >= 3) {
      this.appendLogDetail(
        entryId,
        '--- logcat 未读取 ---\n等待中的 logcat 请求过多'
      )
      return
    }

    this.queuedLogcatCaptures += 1
    const task = this.logcatQueue.then(async () => {
      if (!this.captureLogcatOnLog || this.stopped) return
      let section: string
      try {
        const output = await this.adb.run(logcatArgs(serial), 4_000)
        section = formatLogcatSection(output)
      } catch (error) {
        section =
          '--- logcat 最近 200 行 ---\n读取失败\n' +
          (error instanceof Error ? error.message : String(error))
      }
      this.appendLogDetail(entryId, section)
    })
    this.logcatQueue = task
      .finally(() => {
        this.queuedLogcatCaptures = Math.max(
          0,
          this.queuedLogcatCaptures - 1
        )
      })
      .catch(() => undefined)
  }

  private appendLogDetail(entryId: string, section: string): void {
    let updated = false
    const logs = this.logs.map((entry) => {
      if (entry.id !== entryId) return entry
      updated = true
      return {
        ...entry,
        detail: [entry.detail, section].filter(Boolean).join('\n')
      }
    })
    if (!updated) return
    this.logs = logs
    this.changed()
  }

  clearLogs(): void {
    this.logs = []
    this.changed()
  }

  async loadVersion(): Promise<void> {
    if (!this.adb.binaryPath) {
      this.syncAdbAvailability()
      return
    }
    this.adbVersion = await this.adb.readVersion()
    this.syncAdbAvailability()
    this.changed()
  }

  async setAdbMode(mode: 'bundled' | 'custom'): Promise<void> {
    this.adbMode = mode
    this.settings.update({ adbMode: mode })
    await this.applyAdbSettings()
  }

  async setAdbCustomPath(path: string): Promise<void> {
    this.adbCustomPath = path
    this.settings.update({ adbCustomPath: path })
    if (this.adbMode === 'custom') await this.applyAdbSettings()
    else this.changed()
  }

  async applyAdbSettings(refresh = true): Promise<void> {
    if (this.screenMirrorActive) {
      this.log(
        'warning',
        '投屏中不能切换 adb 来源',
        '请先停止投屏，避免设备端投屏服务失去 adb 服务'
      )
      return
    }
    if (this.virtualMicActive) {
      this.log(
        'warning',
        '虚拟麦克风运行中不能切换 adb 来源',
        '请先在语音注入中停止会话'
      )
      return
    }
    this.settings.update({
      adbMode: this.adbMode,
      adbCustomPath: this.adbCustomPath
    })
    this.adb.configure(this.adbMode, this.adbCustomPath)
    this.syncAdbAvailability()
    if (this.adbOverrideProblem) {
      this.log(
        'error',
        '指定 ADB 不可用',
        `${this.adbCustomPath}\n${this.adbOverrideProblem}\n已使用默认来源`
      )
    }
    const source = this.adb.binaryPath ? this.adb.sourceName : '未找到 adb'
    this.log('info', `adb 来源切换为 ${source}`, this.adbCurrentPath)
    await this.loadVersion()
    if (refresh) await this.refreshDevices()
    this.changed()
  }

  setRestartAdbOnLaunch(enabled: boolean): void {
    this.restartAdbOnLaunch = enabled
    this.settings.update({ restartAdbOnLaunch: enabled })
    this.changed()
  }

  setCaptureLogcatOnLog(enabled: boolean): void {
    if (this.captureLogcatOnLog === enabled) return
    this.captureLogcatOnLog = enabled
    this.settings.update({ captureLogcatOnLog: enabled })
    this.changed()
  }

  async refreshDevices(): Promise<void> {
    if (this.stopped || this.refreshing) return
    this.refreshing = true
    try {
      if (!this.adb.binaryPath) {
        this.syncAdbAvailability()
        if (this.devices.length > 0) this.devices = []
        this.clearScreenState()
        this.changed()
        return
      }
      let output
      try {
        output = await this.adb.run(['devices', '-l'])
      } catch {
        this.syncAdbAvailability()
        return
      }
      const wasMissing = this.adbMissing
      this.syncAdbAvailability()
      if (wasMissing) void this.loadVersion()
      if (!output.isSuccess) return
      const parsed = parseAdbDevices(output.stdoutText)
      if (JSON.stringify(parsed) !== JSON.stringify(this.devices)) {
        this.devices = parsed
      }
      this.reconcileSelection(parsed)
      this.autoSelectIfNeeded(parsed)
      this.mockLocation.restoreForTarget()
      this.micMute.restoreForTarget()
      await this.refreshSelectedDeviceScreenState()
      this.changed()
    } finally {
      this.refreshing = false
    }
  }

  async restartAdbServerAsync(announce = true): Promise<boolean> {
    if (this.screenMirrorActive) {
      if (announce) {
        this.log('warning', '投屏中不能重启 adb 服务', '请先停止投屏')
      }
      return false
    }
    if (this.virtualMicActive) {
      if (announce) {
        this.log(
          'warning',
          '虚拟麦克风运行中不能重启 adb 服务',
          '请先在语音注入中停止会话'
        )
      }
      return false
    }
    if (this.adbMissing) {
      if (announce) {
        this.log('warning', 'ADB 重启未执行', 'ADB 不可用，请检查连接环境')
      }
      return false
    }
    try {
      const stop = await this.adb.run(['kill-server'], 20_000)
      const start = await this.adb.run(['start-server'], 30_000)
      const detail = [stop.combined, start.combined]
        .filter(Boolean)
        .join('\n')
      const ok = stop.isSuccess && start.isSuccess
      if (announce) {
        this.log(
          ok ? 'success' : 'error',
          ok ? 'adb 服务已重启' : 'adb 服务重启失败',
          detail
        )
      }
      return ok
    } catch (error) {
      if (announce) {
        this.log(
          'error',
          'adb 服务重启失败',
          error instanceof Error ? error.message : String(error)
        )
      }
      return false
    }
  }

  async restartAdbServer(): Promise<void> {
    if (!this.acquireBusy()) return
    try {
      await this.restartAdbServerAsync()
      await this.refreshDevices()
    } finally {
      this.releaseBusy()
    }
  }

  async disconnectAll(): Promise<void> {
    if (this.screenMirrorActive) {
      this.log('warning', '投屏中不能断开全部设备', '请先停止投屏')
      return
    }
    if (this.virtualMicActive) {
      this.log(
        'warning',
        '虚拟麦克风运行中不能断开全部设备',
        '请先在语音注入中停止会话'
      )
      return
    }
    if (this.adbMissing) {
      this.log('warning', '断开未执行', 'ADB 不可用，请检查连接环境')
      return
    }
    await this.perform(
      '断开',
      ['disconnect'],
      () => '已断开全部无线通道',
      { refresh: true }
    )
  }

  setPairField(
    field:
      | 'pairHost'
      | 'pairPort'
      | 'pairCode'
      | 'connectHost'
      | 'connectPort',
    value: string
  ): void {
    this[field] = value
    this.settings.update({
      pairHost: this.pairHost,
      pairPort: this.pairPort,
      connectHost: this.connectHost,
      connectPort: this.connectPort
    })
    this.changed()
  }

  async pair(): Promise<void> {
    const reason = this.pairBlockingReason
    const address = this.pairAddress
    if (reason || !address) {
      this.log(
        'warning',
        '无法开始配对',
        reason || '配对地址无效'
      )
      return
    }
    const code = this.pairCode.trim()
    const ok = await this.perform(
      '配对',
      ['pair', address, code],
      () => {
        this.rememberConnectHost(address)
        return `已与 ${address} 建立信任，后续只需 adb connect`
      },
      { failureIf: adbOutputIndicatesFailure, refresh: true }
    )
    if (ok) this.changed()
  }

  async connect(): Promise<void> {
    const reason = this.connectBlockingReason
    const address = this.connectAddress
    if (reason || !address) {
      this.log(
        'warning',
        '无法连接设备',
        reason || '连接地址无效'
      )
      return
    }
    await this.perform(
      '连接',
      ['connect', address],
      (body) => {
        this.rememberConnectionEndpoint(address)
        return body.includes('already connected')
          ? '已处于连接状态'
          : `通道 ${address} 已建立`
      },
      { failureIf: adbOutputIndicatesFailure, refresh: true }
    )
  }

  startQrPairing(): void {
    if (this.adbMissing) {
      this.qrState = {
        kind: 'failed',
        message: 'ADB 不可用，请检查连接环境'
      }
      this.log('error', '无法开始扫码配对', 'ADB 不可用，请检查连接环境')
      this.changed()
      return
    }
    if (this.busy) {
      this.log('warning', '等待当前操作完成')
      return
    }
    const generation = ++this.qrGeneration
    const serviceName = randomAlphanumeric(10)
    const password = Array.from({ length: 10 }, () =>
      String(randomInt(0, 10))
    ).join('')
    this.qrPayload = {
      serviceName,
      password,
      stringValue: `WIFI:T:ADB;S:${serviceName};P:${password};;`
    }
    this.qrState = { kind: 'waiting' }
    this.log(
      'info',
      '已生成二维码配对载荷',
      this.qrPayload.stringValue
    )
    this.changed()
    void this.runQrPairing(this.qrPayload, generation)
  }

  cancelQrPairing(): void {
    const wasRunning = this.qrIsRunning
    this.qrGeneration += 1
    this.qrPayload = null
    this.qrState = { kind: 'idle' }
    if (wasRunning) this.log('info', '已取消二维码配对')
    this.changed()
  }

  async selectDevice(device: AdbDevice): Promise<void> {
    if (this.screenMirrorActive) {
      this.log(
        'warning',
        '投屏中不能切换目标设备',
        '请先停止投屏，再选择另一台设备'
      )
      return
    }
    if (this.virtualMicActive) {
      this.log(
        'warning',
        '虚拟麦克风运行中不能切换目标设备',
        '请先在语音注入中停止会话'
      )
      return
    }
    if (this.mockLocation.blocksTargetSwitch(device)) {
      this.log(
        'warning',
        this.mockLocation.cleanupPendingState
          ? '虚拟定位尚未清理完成，不能切换目标设备'
          : this.mockLocation.protectedStableKey
            ? '有虚拟定位记录尚未清理，不能切换目标设备'
            : '虚拟定位进行中不能切换目标设备',
        this.mockLocation.targetSwitchBlockingReason(device)
      )
      return
    }
    this.selectedSerial = device.serial
    this.selectedStableKey = stableKey(device)
    this.micMute.restoreForTarget(true)
    this.mockLocation.restoreForTarget()
    this.log('info', '切换目标设备', `${device.serial}`)
    this.changed()
  }

  deviceSwitchBlockingReason(device: AdbDevice): string | null {
    if (this.virtualMicActive) return '请先停止语音注入，再切换设备。'
    const mockReason = this.mockLocation.targetSwitchBlockingReason(device)
    if (mockReason) return mockReason
    return null
  }

  setNickname(serial: string, name: string): void {
    const device = this.devices.find((item) => item.serial === serial)
    if (!device) return
    const trimmed = name.trim()
    if (trimmed) this.nicknames[stableKey(device)] = trimmed
    else delete this.nicknames[stableKey(device)]
    this.settings.update({ nicknames: this.nicknames })
    this.log(
      'info',
      trimmed ? '设备已重命名' : '已清除设备昵称',
      trimmed ? `${serial} → ${trimmed}` : `${serial} → （恢复默认）`
    )
    this.changed()
  }

  setBroadcastText(text: string): void {
    this.voiceText = text
    this.changed()
  }

  setBroadcastAction(action: string): void {
    this.broadcastAction = action
    this.changed()
  }

  setUriTemplate(template: string): void {
    this.uriTemplate = template
    this.changed()
  }

  setBroadcastExtraArgs(extra: string): void {
    this.broadcastExtraArgs = extra
    this.changed()
  }

  async sendBroadcast(): Promise<void> {
    const reason = this.broadcastBlockingReason
    if (reason) {
      this.log('warning', '无法发送语音指令', reason)
      return
    }
    const submitted = this.voiceText
    this.log('info', '发送文字', submitted)
    await this.perform(
      '发送广播',
      this.broadcastArgs,
      () => {
        this.recordVoiceUse(submitted)
        return null
      },
      { failureIf: adbOutputIndicatesFailure }
    )
  }

  toggleVoiceFavorite(text: string): void {
    this.voiceHistory = toggleVoiceFavorite(this.voiceHistory, text)
    this.settings.update({ voiceHistory: this.voiceHistory })
    this.changed()
  }

  async runQuickAction(action: QuickActionId): Promise<void> {
    const definition = QUICK_ACTIONS.find((item) => item.id === action)
    const reason = this.toolBlockingReason()
    if (reason) {
      this.log('warning', `无法执行 ${definition?.title ?? action}`, reason)
      return
    }
    const args = quickActionArgs(action, this.targetSerial)
    if (args.length === 0) {
      this.log('warning', `无法执行 ${definition?.title ?? action}`, '命令参数为空')
      return
    }
    await this.perform(definition?.title ?? action, args, undefined, {
      timeoutMs: 30_000
    })
  }

  async pressRemoteKey(key: RemoteKeyId): Promise<void> {
    const definition = REMOTE_KEYS.find((item) => item.id === key)
    const reason = this.toolBlockingReason()
    if (reason) {
      this.log('warning', `无法发送按键 ${definition?.title ?? key}`, reason)
      return
    }
    await this.perform(
      `发送按键 ${definition?.title ?? key}`,
      remoteKeyArgs(key, this.targetSerial)
    )
  }

  async sendCallEvent(input: SendCallEventInput): Promise<void> {
    const reason = this.toolBlockingReason()
    const title = {
      incoming: '来电',
      makeCall: '呼出',
      offhook: '接听',
      idle: '空闲'
    }[input.event]
    if (reason) {
      this.log('warning', `无法${title}`, reason)
      return
    }
    const args = callEventArgs(
      input.event as CallEvent,
      input.name,
      input.number,
      this.targetSerial
    )
    if (args.length === 0) {
      this.log(
        'warning',
        `无法${title}`,
        input.event === 'incoming' || input.event === 'makeCall'
          ? '电话号码不能为空'
          : '命令参数为空'
      )
      return
    }
    await this.perform(title, args)
  }

  async loadProcesses(force = false): Promise<ProcessInfo[]> {
    if (this.adbMissing) {
      this.log('warning', '进程读取未执行', 'ADB 不可用，请检查连接环境')
      return []
    }
    const serial = this.targetSerial
    if (!serial) {
      this.log('warning', '无法读取进程', '需要先在左侧选中一台在线设备')
      return []
    }
    if (!force && this.processesSerial === serial && this.processes.length > 0) {
      return this.processes
    }
    if (!this.acquireBusy()) return this.processes
    this.processLoading = true
    this.changed()
    try {
      let output = await this.adb.run(
        ['-s', serial, 'shell', 'ps', '-A'],
        30_000
      )
      let body = output.stdoutText || output.combined
      if (
        !output.isSuccess ||
        adbOutputIndicatesFailure(body) ||
        body.trim() === ''
      ) {
        output = await this.adb.run(
          ['-s', serial, 'shell', 'ps'],
          30_000
        )
        body = output.stdoutText || output.combined
      }
      if (!output.isSuccess || adbOutputIndicatesFailure(body)) {
        this.log('error', '读取进程失败', output.combined)
        return []
      }
      if (this.targetSerial !== serial) return []
      this.processes = parsePS(body)
      this.processesSerial = serial
      this.log(
        'success',
        '进程列表已刷新',
        `${serial}\n${this.processes.length} 个进程`
      )
      return this.processes
    } catch (error) {
      this.log(
        'error',
        '读取进程出错',
        error instanceof Error ? error.message : String(error)
      )
      return []
    } finally {
      this.processLoading = false
      this.releaseBusy()
    }
  }

  async killProcess(pid: string): Promise<void> {
    const process = this.processes.find((item) => item.pid === pid)
    const numeric = Number(pid)
    if (!process || !Number.isInteger(numeric) || numeric <= 0) {
      this.log('warning', '进程无法结束', `无效 PID  ${pid}`)
      return
    }
    const serial = this.targetSerial
    if (!serial) {
      this.log('warning', '无法结束进程', this.toolBlockingReason())
      return
    }
    await this.perform(
      `结束进程 ${process.name}`,
      ['-s', serial, 'shell', 'kill', '-9', String(numeric)],
      () => {
        this.refreshProcessesSoon()
        return null
      }
    )
  }

  async forceStopProcess(pid: string): Promise<void> {
    const process = this.processes.find((item) => item.pid === pid)
    const serial = this.targetSerial
    if (!process || !serial) {
      this.log('warning', '无法强制停止应用', this.toolBlockingReason())
      return
    }
    const packageName = applicationPackage(process.name)
    await this.perform(
      `强制停止 ${packageName}`,
      ['-s', serial, 'shell', 'am', 'force-stop', packageName],
      () => {
        this.refreshProcessesSoon()
        return null
      }
    )
  }

  async clearAppData(pid: string): Promise<void> {
    const process = this.processes.find((item) => item.pid === pid)
    const serial = this.targetSerial
    if (!process || !serial) {
      this.log('warning', '无法清除应用数据', '请选择应用进程')
      return
    }
    const packageName = applicationPackage(process.name)
    await this.perform(
      `清除应用数据 ${packageName}`,
      ['-s', serial, 'shell', 'pm', 'clear', packageName],
      () => {
        this.refreshProcessesSoon()
        return null
      }
    )
  }

  async uninstallApp(pid: string): Promise<void> {
    const process = this.processes.find((item) => item.pid === pid)
    const serial = this.targetSerial
    if (!process || !serial) {
      this.log('warning', '无法卸载应用', '请选择应用进程')
      return
    }
    const packageName = applicationPackage(process.name)
    await this.perform(
      `卸载应用 ${packageName}`,
      ['-s', serial, 'uninstall', packageName],
      () => {
        this.refreshProcessesSoon()
        return null
      },
      { refresh: true, timeoutMs: 120_000 }
    )
  }

  async installApk(path: string): Promise<void> {
    const reason = this.toolBlockingReason()
    if (reason) {
      this.log('warning', '无法安装 APK', reason)
      return
    }
    const serial = this.targetSerial
    if (!serial) return
    if (!path.toLowerCase().endsWith('.apk')) {
      this.log('warning', '无法安装 APK', '请选择 .apk 文件')
      return
    }
    if (!existsSync(path)) {
      this.log('warning', '安装未执行', `文件不存在\n${path}`)
      return
    }
    await this.perform(
      '安装 APK',
      ['-s', serial, 'install', '-r', '-t', '-d', path],
      () => path.split(/[\\/]/).pop() ?? path,
      { timeoutMs: 300_000 }
    )
  }

  async captureScreenshot(path: string): Promise<void> {
    const reason = this.toolBlockingReason()
    if (reason) {
      this.log('warning', '无法截图', reason)
      return
    }
    const serial = this.targetSerial
    if (!serial || !this.acquireBusy()) return
    try {
      const output = await this.adb.run(
        ['-s', serial, 'exec-out', 'screencap', '-p'],
        30_000
      )
      if (!output.isSuccess) {
        this.log('error', '截图失败', output.combined)
        return
      }
      if (
        output.stdout.length < 4 ||
        output.stdout[0] !== 0x89 ||
        output.stdout[1] !== 0x50 ||
        output.stdout[2] !== 0x4e ||
        output.stdout[3] !== 0x47
      ) {
        this.log('error', '截图失败', 'adb 没有返回 PNG 数据')
        return
      }
      writeFileSync(path, output.stdout)
      this.log('success', '截图已保存', path)
    } catch (error) {
      this.log(
        'error',
        '截图出错',
        error instanceof Error ? error.message : String(error)
      )
    } finally {
      this.releaseBusy()
    }
  }

  async exportRemoteZip(
    remotePath: string,
    archivePrefix: string,
    directory: string
  ): Promise<void> {
    const reason = this.toolBlockingReason()
    if (reason) {
      this.log('warning', '无法导出', reason)
      return
    }
    const serial = this.targetSerial
    if (!serial || !this.acquireBusy()) return
    const root = stagingRoot()
    const contents = join(root, archivePrefix)
    const archive = uniqueArchivePath(directory, archivePrefix)
    try {
      const output = await this.adb.run(
        ['-s', serial, 'pull', remotePath, contents],
        180_000
      )
      if (!output.isSuccess || adbOutputIndicatesFailure(output.combined)) {
        this.log(
          'error',
          '导出失败',
          output.combined || `adb exit ${output.exitCode}`
        )
        return
      }
      if (!existsSync(contents)) {
        this.log('error', '导出失败', `设备上没有找到 ${remotePath}`)
        return
      }
      await zipDirectory(contents, archive, true)
      this.log('success', '导出完成', `${archive}\n${output.combined}`)
    } catch (error) {
      this.log(
        'error',
        '导出出错',
        error instanceof Error ? error.message : String(error)
      )
    } finally {
      rmSync(root, { recursive: true, force: true })
      this.releaseBusy()
    }
  }

  decodeRf(inputPath: string, outputPath: string, userKey: string): void {
    if (!this.acquireBusy()) return
    try {
      const data = readFileSync(inputPath)
      const result = decodeRF(
        data,
        userKey.trim() || undefined,
        inputPath
      )
      writeFileSync(outputPath, result.wav)
      this.decodedAudioPath = outputPath
      this.log(
        'success',
        'RF 录音已解码',
        [
          `录音类型  ${recordType(result.record.metadata.recordType)}`,
          `采样率  ${result.record.metadata.sampleRate} Hz`,
          `UID  ${result.record.metadata.uid}`,
          result.record.metadata.result.length > 0
            ? `识别结果  ${result.record.metadata.result.toString('utf8')}`
            : null,
          `PCM 大小  ${result.pcm.length} 字节`,
          outputPath
        ]
          .filter(Boolean)
          .join('\n')
      )
    } catch (error) {
      this.log(
        'error',
        'RF 录音解码失败',
        error instanceof Error ? error.message : String(error)
      )
    } finally {
      this.releaseBusy()
    }
  }

  micMuteCovers(packageName: string): boolean {
    return this.micMute.covers(packageName)
  }

  setFreeCommand(command: string): void {
    this.freeCommand = command
    this.changed()
  }

  async runFreeCommand(): Promise<void> {
    const reason = this.freeCommandBlockingReason
    if (reason) {
      this.log('warning', '无法执行 adb 指令', reason)
      return
    }
    await this.perform(
      '执行',
      commandArgsFor(this.freeCommand, this.targetSerial),
      undefined,
      { refresh: true }
    )
  }

  async perform(
    label: string,
    args: string[],
    onSuccess?: (body: string) => string | null | void,
    options: {
      refresh?: boolean
      failureIf?: (body: string) => boolean
      onFailure?: (detail: string) => void
      timeoutMs?: number
    } = {}
  ): Promise<boolean> {
    if (this.busy) {
      this.log('warning', '等待当前操作完成')
      return false
    }
    const commandLine = this.adb.display(args)
    const captureLogcat =
      isTargetedAdbArgs(args) && args[1] === this.targetSerial
    this.busy = true
    this.changed()
    let ok = false
    try {
      const output = await this.adb.run(args, options.timeoutMs ?? 15_000)
      const body = output.combined
      if (output.isSuccess) {
        if (options.failureIf?.(body)) {
          const failure = body || 'adb 返回失败状态'
          this.log(
            'error',
            `${label}失败`,
            [commandLine, body].filter(Boolean).join('\n'),
            { captureLogcat }
          )
          options.onFailure?.(failure)
          return false
        }
        const extra = onSuccess?.(body)
        this.log(
          'success',
          `${label}成功`,
          [extra, body || null, commandLine]
            .filter(Boolean)
            .join('\n'),
          { captureLogcat }
        )
        ok = true
      } else {
        const failure = body || `adb exit ${output.exitCode}`
        this.log(
          'error',
          `${label}失败（exit ${output.exitCode}）`,
          [commandLine, body].filter(Boolean).join('\n'),
          { captureLogcat }
        )
        options.onFailure?.(failure)
      }
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      this.log(
        'error',
        `${label}出错`,
        `${commandLine}\n${message}`,
        { captureLogcat }
      )
      options.onFailure?.(message)
    } finally {
      this.busy = false
      this.changed()
    }
    if (options.refresh) await this.refreshDevices()
    return ok
  }

  private toolBlockingReason(): string {
    const state: DeviceToolState = {
      adbMissing: this.adbMissing,
      busy: this.busy,
      selectedSerial: this.selectedSerial,
      targetSerial: this.targetSerial
    }
    return deviceToolBlockingReason(state)
  }

  private syncAdbAvailability(): void {
    const available = this.adb.binaryPath !== null
    this.adbMissing = !available
    this.adbSource = available ? this.adb.sourceName : ''
    if (!available) this.adbVersion = null
  }

  private clearScreenState(): void {
    this.deviceScreenStateSerial = null
    this.deviceScreenState = 'unknown'
  }

  private async refreshSelectedDeviceScreenState(): Promise<void> {
    const serial = this.targetSerial
    if (!serial) {
      this.clearScreenState()
      return
    }
    if (this.screenQueryInFlight) return
    this.screenQueryInFlight = true
    try {
      const output = await this.adb.run(
        ['-s', serial, 'shell', 'dumpsys', 'window'],
        5_000
      )
      if (!output.isSuccess || !output.stdoutText) {
        if (this.deviceScreenStateSerial !== serial) {
          this.deviceScreenStateSerial = serial
          this.deviceScreenState = 'unknown'
        }
        return
      }
      const state = parseDeviceScreenState(output.stdoutText)
      if (
        this.deviceScreenStateSerial !== serial ||
        this.deviceScreenState !== state
      ) {
        this.deviceScreenStateSerial = serial
        this.deviceScreenState = state
      }
    } catch {
      if (this.deviceScreenStateSerial !== serial) {
        this.deviceScreenStateSerial = serial
        this.deviceScreenState = 'unknown'
      }
    } finally {
      this.screenQueryInFlight = false
    }
  }

  private reconcileSelection(parsed: AdbDevice[]): void {
    const current = this.selectedSerial
    if (!current) return
    const resolved = reconciledSelection(
      parsed,
      current,
      this.selectedStableKey
    )
    if (resolved && resolved !== current) {
      this.selectedSerial = resolved
      this.selectedStableKey =
        parsed.find((device) => device.serial === resolved)?.serial
          ? stableKey(
              parsed.find((device) => device.serial === resolved)!
            )
          : null
      this.log(
        'info',
        '目标设备通道已变化，自动跟随',
        `${current} → ${resolved}`
      )
      return
    }
    const match = parsed.find((device) => device.serial === current)
    if (match && this.selectedStableKey !== stableKey(match)) {
      this.selectedStableKey = stableKey(match)
    }
  }

  private autoSelectIfNeeded(parsed: AdbDevice[]): void {
    if (this.screenMirrorActive || this.virtualMicActive) return
    const next = autoSelectedSerial(
      parsed,
      this.selectedSerial,
      this.mockLocation.protectedStableKey
    )
    if (!next || next === this.selectedSerial) return
    const previous = this.selectedSerial
    this.selectedSerial = next
    const match = parsed.find((device) => device.serial === next)
    this.selectedStableKey = match ? stableKey(match) : null
    this.log(
      'info',
      '已自动选择下发设备',
      `${previous ? `${previous} → ` : ''}${next}`
    )
  }

  private rememberConnectHost(address: string): void {
    const endpoint = parseEndpoint(address)
    if (!endpoint) return
    this.connectHost = endpoint.host
    this.settings.update({ connectHost: this.connectHost })
  }

  private rememberConnectionEndpoint(address: string): void {
    const endpoint = parseEndpoint(address)
    if (!endpoint) return
    this.connectHost = endpoint.host
    this.connectPort = String(endpoint.port)
    this.settings.update({
      connectHost: this.connectHost,
      connectPort: this.connectPort
    })
  }

  private get qrIsRunning(): boolean {
    return !['idle', 'failed'].includes(this.qrState.kind)
  }

  private async runQrPairing(
    payload: QRPayload,
    generation: number
  ): Promise<void> {
    const address = await this.waitForMdns(
      payload.serviceName,
      '_adb-tls-pairing._tcp',
      null,
      120_000,
      '扫码等待超时。请确认设备与电脑在同一 Wi-Fi，并用设备扫描二维码。',
      generation
    )
    if (!address || generation !== this.qrGeneration) return
    this.qrState = { kind: 'discovered', address }
    this.changed()
    this.log(
      'info',
      'mDNS 发现待配对设备',
      `${payload.serviceName} → ${address}`
    )

    this.qrState = { kind: 'pairing' }
    this.changed()
    try {
      const result = await this.adb.run([
        'pair',
        address,
        payload.password
      ])
      if (
        generation !== this.qrGeneration ||
        !result.isSuccess ||
        adbOutputIndicatesFailure(result.combined)
      ) {
        const reason =
          result.combined || 'adb pair 执行失败'
        if (generation === this.qrGeneration) {
          this.qrState = {
            kind: 'failed',
            message: `配对未完成\n${reason}`
          }
          this.log('error', '二维码配对失败', reason)
          this.changed()
        }
        return
      }
      this.qrState = { kind: 'paired', address }
      this.changed()
      this.log('success', '配对成功', result.combined)
    } catch (error) {
      if (generation !== this.qrGeneration) return
      const reason =
        error instanceof Error ? error.message : String(error)
      this.qrState = {
        kind: 'failed',
        message: `配对未完成\n${reason}`
      }
      this.log('error', '二维码配对失败', reason)
      this.changed()
      return
    }

    const ip = parseEndpoint(address)?.host ?? address
    const connectAddress = await this.waitForMdns(
      null,
      '_adb-tls-connect._tcp',
      ip,
      30_000,
      '配对已完成，未发现连接服务。请在连接设备区域填写无线调试首页的地址和端口。',
      generation
    )
    if (!connectAddress || generation !== this.qrGeneration) return
    this.qrState = { kind: 'connecting' }
    this.changed()
    try {
      const connected = await this.adb.run(['connect', connectAddress])
      if (
        connected.isSuccess &&
        !adbOutputIndicatesFailure(connected.combined)
      ) {
        this.rememberConnectionEndpoint(connectAddress)
        this.qrState = { kind: 'connected', address: connectAddress }
        this.log(
          'success',
          '设备已连接',
          `${connectAddress}\n已填入连接地址`
        )
        await this.refreshDevices()
      } else {
        const reason =
          connected.combined || 'adb connect 执行失败'
        this.qrState = {
          kind: 'failed',
          message: `配对已完成，连接失败\n${reason}`
        }
        this.log('error', '连接失败', reason)
      }
      this.changed()
    } catch (error) {
      const reason =
        error instanceof Error ? error.message : String(error)
      this.qrState = {
        kind: 'failed',
        message: `配对已完成，连接失败\n${reason}`
      }
      this.log('error', '连接失败', reason)
      this.changed()
    }
  }

  private async waitForMdns(
    instance: string | null,
    type: string,
    matchingIP: string | null,
    timeoutMs: number,
    failure: string,
    generation: number
  ): Promise<string | null> {
    const deadline = Date.now() + timeoutMs
    while (Date.now() < deadline) {
      if (generation !== this.qrGeneration) return null
      const address = await this.findMdnsService(
        instance,
        type,
        matchingIP
      )
      if (address) return address
      await delay(1_500)
    }
    if (generation === this.qrGeneration) {
      this.qrState = { kind: 'failed', message: failure }
      this.log('error', '二维码配对未完成', failure)
      this.changed()
    }
    return null
  }

  private async findMdnsService(
    instance: string | null,
    type: string,
    matchingIP: string | null
  ): Promise<string | null> {
    try {
      const output = await this.adb.run(['mdns', 'services'])
      for (const line of output.stdoutText.split(/\r?\n/)) {
        const parts = line.split(/[\t ]+/).filter(Boolean)
        if (parts.length < 3) continue
        if (parts[1] !== type) continue
        if (instance && parts[0] !== instance) continue
        const address = parts[2]
        if (matchingIP) {
          const ip = parseEndpoint(address)?.host
          if (ip !== matchingIP) continue
        }
        return address
      }
    } catch {
      return null
    }
    return null
  }

  private recordVoiceUse(text: string): void {
    this.voiceHistory = updateVoiceHistory(
      this.voiceHistory,
      text
    )
    this.settings.update({ voiceHistory: this.voiceHistory })
    this.changed()
  }

  private refreshProcessesSoon(): void {
    setTimeout(() => {
      void this.loadProcesses(true)
    }, 300)
  }
}

function delay(milliseconds: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}

function randomAlphanumeric(length: number): string {
  const alphabet =
    'abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789'
  const bytes = randomBytes(length)
  return Array.from(bytes, (value) => alphabet[value % alphabet.length]).join(
    ''
  )
}

function parseEndpoint(
  address: string
): { host: string; port: number } | null {
  if (address.startsWith('[')) {
    const close = address.indexOf(']')
    if (close < 0) return null
    const host = address.slice(1, close)
    const rest = address.slice(close + 1)
    if (!rest.startsWith(':')) return null
    const port = Number(rest.slice(1))
    return Number.isInteger(port) && port >= 1 && port <= 65_535
      ? { host, port }
      : null
  }
  const index = address.lastIndexOf(':')
  if (index < 0) return null
  const host = address.slice(0, index)
  const port = Number(address.slice(index + 1))
  return host && Number.isInteger(port) && port >= 1 && port <= 65_535
    ? { host, port }
    : null
}

function recordType(value: number): string {
  switch (value) {
    case 1:
      return 'WAKEUP_KW'
    case 2:
      return 'WAKEUP_CMD'
    case 3:
      return 'CLICK'
    case 4:
      return 'TRIGGER_KW'
    case 5:
      return 'ASR'
    case 6:
      return 'TIME'
    default:
      return '未知'
  }
}

