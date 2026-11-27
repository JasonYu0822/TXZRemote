import { EventEmitter } from 'node:events'
import type {
  AdbDevice,
  EdgeTTSVoice,
  LogLevel,
  VirtualMicCapabilities,
  VirtualMicPhase,
  VirtualMicRoutingState,
  VirtualMicSnapshot
} from '../../../shared/domain'
import {
  EDGE_CHINESE_VOICES,
  edgeVoice
} from '../../../shared/model/ttsCatalog'
import {
  canInject,
  capabilityFailureReason,
  hasRemoteSubmix,
  parseShellUid,
  parseTargetUid,
  parseVirtualMicSDK,
  routingStateFromRecords,
  routingText as routingStateText,
  sensorPrivacyArgs,
  shellHasModifyAudioRouting,
  targetIsInstalled,
  type VirtualMicRecord,
  virtualMicCapabilityCommands
} from '../../../shared/model/virtualMic'
import { adbOutputIndicatesFailure } from '../adb/adbFailure'
import type { AdbRunner } from '../adb/adbRunner'
import type { SettingsStore } from '../settings/settingsStore'
import {
  VirtualMicSession,
  resolveVirtualMicJarPath,
  type VirtualMicSessionOptions
} from './virtualMicSession'

const DEFAULT_TARGET_PACKAGE = 'com.txzing.voiceassistant'
const STABLE_START_SECONDS = 14
const RESTART_ATTEMPTS = 3
const PCM_LEAD_SAMPLES = 48_000 * 120 / 1_000
const PCM_TAIL_SAMPLES = 48_000 * 300 / 1_000

export interface VirtualMicHost {
  readonly adb: AdbRunner
  readonly settings: SettingsStore
  readonly targetSerial: string | null
  readonly selectedSerial: string | null
  readonly devices: readonly AdbDevice[]
  readonly busy: boolean
  readonly adbMissing: boolean
  acquireBusy(): boolean
  releaseBusy(): void
  setVirtualMicActive(active: boolean, serial?: string | null): void
  micMuteCovers(packageName: string): boolean
  log(level: LogLevel, text: string, detail?: string | null): void
  changed?(): void
}

export interface VirtualMicSessionLike {
  readonly serial: string
  start(): Promise<void>
  stop(): Promise<void>
  enqueue(samples: Int16Array | readonly number[]): void
  clearPendingAudio(): void
  recordRouting(): Promise<VirtualMicRecord[]>
}

export interface VirtualMicControllerOptions {
  jarPath?: string
  sessionFactory?: (
    options: VirtualMicSessionOptions
  ) => VirtualMicSessionLike
}

export class VirtualMicController extends EventEmitter {
  readonly voices: readonly EdgeTTSVoice[] = EDGE_CHINESE_VOICES

  phase: VirtualMicPhase = 'idle'
  capabilities: VirtualMicCapabilities | null = null
  capabilitiesSerial: string | null = null
  statusDetail = '填写目标应用并检测兼容性'
  lastError: string | null = null
  isSynthesizing = false
  isPreviewing = false
  sentAudioSeconds = 0
  routingState: VirtualMicRoutingState = { kind: 'unknown' }
  isReapplyingMix = false
  isolateDeviceMicrophone: boolean
  micIsolationActive: boolean
  micIsolationPendingSerial: string | null
  micIsolationError: string | null = null
  isTogglingMicIsolation = false

  private targetPackageValue: string
  private selectedVoiceValue: string
  private session: VirtualMicSessionLike | null = null
  private startToken = 0
  private mixGeneration = 0
  private routeGeneration = 0
  private routeTimer: NodeJS.Timeout | null = null
  private stopTask: Promise<void> | null = null
  private emitScheduled = false
  private readonly host: VirtualMicHost
  private readonly options: VirtualMicControllerOptions
  private readonly settings: SettingsStore

  constructor(
    host: VirtualMicHost,
    options: VirtualMicControllerOptions = {}
  ) {
    super()
    this.host = host
    this.options = options
    this.settings = host.settings

    const savedPackage =
      this.settings.current.virtualMicTargetPackage.trim()
    this.targetPackageValue = savedPackage || DEFAULT_TARGET_PACKAGE
    if (savedPackage !== this.targetPackageValue) {
      this.settings.update({
        virtualMicTargetPackage: this.targetPackageValue
      })
    }

    const savedVoice = edgeVoice(
      this.settings.current.virtualMicVoiceIdentifier
    ).id
    this.selectedVoiceValue = savedVoice
    if (
      savedVoice !==
      this.settings.current.virtualMicVoiceIdentifier
    ) {
      this.settings.update({
        virtualMicVoiceIdentifier: savedVoice
      })
    }

    this.isolateDeviceMicrophone =
      this.settings.current.virtualMicIsolateDeviceMicrophone
    this.micIsolationPendingSerial =
      this.settings.current.virtualMicMicIsolationPendingSerial
    this.micIsolationActive =
      this.micIsolationPendingSerial !== null
  }

  get targetPackage(): string {
    return this.targetPackageValue
  }

  get selectedVoiceIdentifier(): string {
    return this.selectedVoiceValue
  }

  get isStreaming(): boolean {
    return this.phase === 'streaming'
  }

  get isBusy(): boolean {
    return (
      this.phase === 'checking' ||
      this.phase === 'starting' ||
      this.phase === 'stopping'
    )
  }

  get canDetect(): boolean {
    return !this.isBusy && !this.isStreaming
  }

  get canStart(): boolean {
    return (
      !this.isBusy &&
      !this.isStreaming &&
      this.capabilities !== null &&
      canInject(this.capabilities) &&
      !this.host.micMuteCovers(this.targetPackageValue)
    )
  }

  get canStop(): boolean {
    return this.phase === 'starting' || this.phase === 'streaming'
  }

  get canSpeak(): boolean {
    return (
      this.phase === 'streaming' &&
      this.session !== null &&
      !this.isSynthesizing &&
      !this.host.micMuteCovers(this.targetPackageValue)
    )
  }

  get canReapplyMix(): boolean {
    return (
      this.phase === 'streaming' &&
      !this.isReapplyingMix &&
      this.session !== null
    )
  }

  get canToggleMicIsolation(): boolean {
    return !this.isBusy && !this.isTogglingMicIsolation
  }

  get statusText(): string {
    switch (this.phase) {
      case 'idle':
        return '尚未启动'
      case 'checking':
        return '正在检查兼容性'
      case 'ready':
        return '设备支持语音注入'
      case 'starting':
        return '正在准备注入'
      case 'streaming':
        return '语音注入已启动'
      case 'stopping':
        return '正在结束注入'
      case 'failed':
        return this.lastError ?? '语音注入失败'
    }
  }

  get routingText(): string {
    return routingStateText(this.routingState)
  }

  get targetUidText(): string {
    return this.capabilities?.targetUid?.toString() ?? '—'
  }

  get capabilitySummary(): string {
    const capabilities = this.capabilities
    if (!capabilities) return '尚无检测结果'
    const lines = [
      `Android ${capabilities.release}（SDK ${capabilities.sdkInt}）`,
      capabilities.shellHasRouting
        ? '路由权限  MODIFY_AUDIO_ROUTING ✓'
        : '路由权限  MODIFY_AUDIO_ROUTING ✗',
      capabilities.hasRemoteSubmix
        ? '音频模块  remote submix ✓'
        : '音频模块  remote submix ✗',
      capabilities.targetInstalled
        ? '应用安装  已安装 ✓'
        : '应用安装  未找到 ✗'
    ]
    if (capabilities.targetUid !== null) {
      lines.push(`应用 UID  ${capabilities.targetUid}`)
    }
    if (capabilities.shellUid !== null) {
      lines.push(
        capabilities.shellUid === 0
          ? '当前 adb shell 是 root（本功能不要求 root）'
          : `Shell UID  ${capabilities.shellUid}`
      )
    }
    const reason = capabilityFailureReason(capabilities)
    if (reason) lines.push(`无法启动\n${reason}`)
    return lines.join('\n')
  }

  setTargetPackage(packageName: string): void {
    const trimmed = packageName.trim()
    if (trimmed === this.targetPackageValue) return
    this.targetPackageValue = trimmed
    this.settings.update({ virtualMicTargetPackage: trimmed })
    this.capabilities = null
    this.capabilitiesSerial = null
    this.lastError = null
    if (this.phase === 'ready' || this.phase === 'failed') {
      this.phase = 'idle'
      this.statusDetail = '填写目标应用并检测兼容性'
    }
    this.changed()
  }

  setVoiceIdentifier(voiceId: string): void {
    const resolved = edgeVoice(voiceId).id
    if (resolved === this.selectedVoiceValue) return
    this.selectedVoiceValue = resolved
    this.settings.update({
      virtualMicVoiceIdentifier: resolved
    })
    this.changed()
  }

  async detect(): Promise<void> {
    if (!this.canDetect) return
    const serial = this.host.targetSerial
    if (!serial) {
      this.setFailed(
        this.host.selectedSerial === null
          ? '请先连接设备'
          : '设备已离线，连接后自动选择可用设备'
      )
      return
    }
    const packageName = this.targetPackageValue.trim()
    if (!packageName) {
      this.setFailed('目标包名不能为空')
      return
    }

    this.phase = 'checking'
    this.lastError = null
    this.statusDetail = '正在检查系统、路由权限和目标应用'
    this.host.log('info', '开始检测虚拟麦克风能力', serial)
    this.changed()

    try {
      const commands = virtualMicCapabilityCommands(
        serial,
        packageName
      )
      const sdkText = await this.runAdb(commands.sdk)
      const releaseText = await this.runAdb(commands.release)
      const [
        shellDump,
        policyDump,
        packageDump,
        idText,
        submixLib32,
        submixLib64,
        permissionCheck
      ] = await Promise.all([
        this.runAdbBestEffort(commands.shellPackage),
        this.runAdbBestEffort(commands.audioPolicy),
        this.runAdbBestEffort(commands.targetPackage),
        this.runAdbBestEffort(commands.id),
        this.runAdbBestEffort(commands.submixLib32),
        this.runAdbBestEffort(commands.submixLib64),
        this.runAdbBestEffort(commands.permissionCheck)
      ])

      if (this.host.targetSerial !== serial) {
        this.phase = 'idle'
        this.statusDetail = '目标设备已更换，请再次检测'
        this.changed()
        return
      }

      const sdkInt = parseVirtualMicSDK(sdkText) ?? 0
      const release = releaseText.trim() || '未知'
      const hasRouting =
        shellHasModifyAudioRouting(shellDump) ||
        permissionCheck.toLowerCase().includes('granted')
      const hasSubmix =
        hasRemoteSubmix(policyDump) ||
        submixLib32.toLowerCase().includes('r_submix') ||
        submixLib64.toLowerCase().includes('r_submix')
      const capabilities: VirtualMicCapabilities = {
        sdkInt,
        release,
        shellHasRouting: hasRouting,
        hasRemoteSubmix: hasSubmix,
        targetInstalled: targetIsInstalled(packageDump),
        targetUid: parseTargetUid(packageDump),
        shellUid: parseShellUid(idText)
      }
      this.capabilities = capabilities
      this.capabilitiesSerial = serial
      this.statusDetail = this.capabilitySummary

      if (canInject(capabilities)) {
        this.phase = 'ready'
        this.host.log(
          'success',
          '虚拟麦克风能力检测通过',
          this.capabilitySummary
        )
      } else {
        const reason =
          capabilityFailureReason(capabilities) ??
          '设备不满足虚拟麦克风条件'
        this.setFailed(reason, false)
        this.statusDetail = this.capabilitySummary
        this.host.log(
          'warning',
          '虚拟麦克风能力检测未通过',
          this.capabilitySummary
        )
      }
      this.changed()
    } catch (error) {
      this.setFailed(errorText(error))
      this.host.log(
        'error',
        '虚拟麦克风能力检测失败',
        errorText(error)
      )
    }
  }

  async start(): Promise<void> {
    if (this.session !== null || this.phase === 'streaming') return
    if (!this.canStart) {
      if (this.host.micMuteCovers(this.targetPackageValue)) {
        this.setFailed(
          '麦克风静音中，无法启动虚拟麦克风；请先解除静音'
        )
      }
      return
    }
    if (this.host.adbMissing || !this.host.adb.binaryPath) {
      this.setFailed('ADB 不可用，请检查连接环境')
      return
    }
    const serial = this.host.targetSerial
    if (!serial) return
    const capabilities = this.capabilities
    const uid = capabilities?.targetUid
    if (!capabilities || uid == null || uid <= 0) return
    if (this.capabilitiesSerial !== serial) {
      this.setFailed('设备已变化，请重新检测虚拟麦克风能力')
      return
    }
    const packageName = this.targetPackageValue.trim()
    if (!packageName) {
      this.setFailed('目标包名不能为空')
      return
    }
    if (this.host.micMuteCovers(packageName)) {
      this.setFailed('录音已静音，请在场景测试中解除')
      return
    }
    const jarPath = resolveVirtualMicJarPath(this.options.jarPath)
    if (!jarPath) {
      this.setFailed('应用内缺少 txz-vmic.jar，请重新构建应用')
      return
    }
    if (!this.host.acquireBusy()) {
      this.setFailed('等待当前操作完成')
      return
    }

    const token = ++this.startToken
    this.mixGeneration += 1
    this.phase = 'starting'
    this.lastError = null
    this.isSynthesizing = false
    this.statusDetail = '正在连接设备端注入组件'
    this.host.setVirtualMicActive(true, serial)
    this.host.log(
      'info',
      '开始虚拟麦克风',
      `${serial}\n${packageName}\nUID ${uid}`
    )
    this.changed()

    let session: VirtualMicSessionLike
    try {
      session = this.createSession(serial, uid, jarPath)
    } catch (error) {
      this.host.releaseBusy()
      this.host.setVirtualMicActive(false)
      this.setFailed(errorText(error))
      return
    }
    this.session = session
    let startError: unknown = null
    try {
      await session.start()
    } catch (error) {
      startError = error
    } finally {
      this.host.releaseBusy()
    }

    if (token !== this.startToken || this.session !== session) {
      await session.stop()
      return
    }
    if (startError) {
      await this.failStart(session, errorText(startError))
      return
    }

    this.host.setVirtualMicActive(true, serial)
    this.statusDetail = '正在重启目标应用'
    this.changed()

    let note = ''
    let setupFailure: string | null = null
    if (
      packageName &&
      this.session === session &&
      this.host.acquireBusy()
    ) {
      try {
        if (this.isolateDeviceMicrophone) {
          try {
            await this.setDeviceMicPrivacy(true, serial)
            this.micIsolationActive = true
            this.markMicIsolationPending(serial)
            this.micIsolationError = null
            this.host.log(
              'info',
              '已屏蔽设备物理麦克风',
              serial
            )
          } catch (error) {
            setupFailure =
              `物理麦克风屏蔽失败\n${errorText(error)}`
            this.micIsolationError = setupFailure
            this.host.log(
              'error',
              '屏蔽设备麦克风失败',
              errorText(error)
            )
          }
        }

        if (setupFailure === null) {
          try {
            await this.restartTargetUntilStable(
              serial,
              packageName,
              () => token !== this.startToken
            )
            note = '目标应用已重启'
          } catch (error) {
            if (!(error instanceof CancelledError)) {
              note =
                `目标应用重启失败\n${errorText(error)}`
              this.host.log(
                'warning',
                '目标应用重启失败',
                errorText(error)
              )
            }
          }
        }
      } finally {
        this.host.releaseBusy()
      }
    } else if (this.session === session) {
      this.host.log(
        'warning',
        '未取得 busy，已跳过目标应用重启与物理麦克风隔离'
      )
    }

    if (token !== this.startToken || this.session !== session) {
      await session.stop()
      return
    }
    if (setupFailure !== null) {
      await this.failStart(session, setupFailure)
      return
    }

    this.phase = 'streaming'
    this.statusDetail =
      note.length > 0
        ? `${note}\n正在检查录音来源`
        : '正在检查录音来源'
    this.host.log('success', '虚拟麦克风已启动', serial)
    this.startRouteMonitor(session)
    this.changed()
  }

  async stop(): Promise<void> {
    if (this.stopTask) return await this.stopTask
    const task = this.performStop()
    this.stopTask = task
    try {
      await task
    } finally {
      if (this.stopTask === task) this.stopTask = null
    }
  }

  async shutdownAndWait(): Promise<void> {
    this.startToken += 1
    this.mixGeneration += 1
    this.isSynthesizing = false
    this.isPreviewing = false
    this.stopRouteMonitor()
    this.routingState = { kind: 'unknown' }

    const pendingStop = this.stopTask
    if (pendingStop) {
      await Promise.race([
        pendingStop.catch(() => undefined),
        delay(15_000)
      ])
    }
    const active = this.session
    this.session = null
    if (active) {
      await Promise.race([
        active.stop().catch(() => undefined),
        delay(15_000)
      ])
    }
    const serial =
      active?.serial ?? this.micIsolationPendingSerial
    if (serial) {
      await this.restoreMicIsolationAfterStop(serial, 4_000)
    }
    this.host.setVirtualMicActive(false)
    this.phase = 'idle'
    this.statusDetail = '尚未启动'
    this.changed()
  }

  async reapplyMix(): Promise<void> {
    if (!this.canReapplyMix || !this.session) return
    const oldSession = this.session
    const serial = this.host.targetSerial
    if (!serial) return
    if (serial !== this.capabilitiesSerial) {
      this.lastError =
        '目标设备已变化，请重新检测虚拟麦克风能力'
      this.changed()
      return
    }
    const uid = this.capabilities?.targetUid
    if (uid === null || uid === undefined) return
    const jarPath = resolveVirtualMicJarPath(this.options.jarPath)
    if (!jarPath) {
      this.lastError =
        '应用内缺少 txz-vmic.jar，请重新构建应用'
      this.changed()
      return
    }
    if (!this.host.acquireBusy()) {
      this.lastError = '等待当前操作完成'
      this.changed()
      return
    }

    const generation = ++this.mixGeneration
    this.isReapplyingMix = true
    this.lastError = null
    this.statusDetail = '正在重新连接录音输入'
    this.host.log('info', '重新注册注入 mix', serial)
    this.changed()

    try {
      await oldSession.stop()
      if (
        generation !== this.mixGeneration ||
        this.session !== oldSession
      ) {
        return
      }
      this.session = null
      this.stopRouteMonitor()

      const newSession = this.createSession(serial, uid, jarPath)
      this.session = newSession
      await newSession.start()
      if (
        generation !== this.mixGeneration ||
        this.session !== newSession
      ) {
        await newSession.stop()
        return
      }

      this.phase = 'streaming'
      this.host.setVirtualMicActive(true, serial)
      this.statusDetail = '重新选路完成，正在检查录音来源'
      this.host.log(
        'success',
        '注入 mix 已重新注册',
        '目标应用已打开的录音会被重新选到虚拟麦克风'
      )
      this.startRouteMonitor(newSession)
    } catch (error) {
      const active = this.session
      this.session = null
      if (active) await active.stop()
      this.stopRouteMonitor()
      this.host.setVirtualMicActive(false)
      this.phase = 'failed'
      this.lastError = errorText(error)
      this.statusDetail = this.lastError
      this.host.log(
        'error',
        '重新注册注入失败',
        this.lastError
      )
    } finally {
      this.isReapplyingMix = false
      this.host.releaseBusy()
      this.changed()
    }
  }

  setSynthesizing(value: boolean): void {
    if (this.isSynthesizing === value) return
    this.isSynthesizing = value
    if (value) {
      this.lastError = null
      this.statusDetail = '正在合成语音'
    }
    this.changed()
  }

  enqueuePcm(
    samples: Int16Array,
    sourceSampleCount = samples.length
  ): boolean {
    const session = this.session
    if (!session || this.phase !== 'streaming') {
      this.lastError = '虚拟麦克风尚未启动'
      this.changed()
      return false
    }
    if (this.host.micMuteCovers(this.targetPackageValue)) {
      this.isSynthesizing = false
      this.lastError =
        '麦克风静音中，TTS 未发送；请先解除静音'
      this.statusDetail = this.lastError
      this.changed()
      return false
    }
    if (samples.length === 0) {
      this.isSynthesizing = false
      this.lastError = '语音服务未返回音频'
      this.statusDetail = this.lastError
      this.changed()
      return false
    }

    const wrapped = new Int16Array(
      PCM_LEAD_SAMPLES + samples.length + PCM_TAIL_SAMPLES
    )
    wrapped.set(samples, PCM_LEAD_SAMPLES)
    session.enqueue(wrapped)

    const counted = Math.max(
      0,
      Math.min(sourceSampleCount, samples.length)
    )
    const seconds = counted / 48_000
    this.sentAudioSeconds += seconds
    this.isSynthesizing = false
    this.lastError = null
    this.statusDetail = `本次注入 ${seconds.toFixed(1)} 秒语音`
    this.host.log(
      'success',
      'TTS 已送入虚拟麦克风',
      `${counted} samples @ 48 kHz`
    )
    this.changed()
    return true
  }

  async setIsolateDeviceMicrophone(enabled: boolean): Promise<void> {
    if (enabled === this.isolateDeviceMicrophone) return
    const actualBefore = this.micIsolationActive
    this.isolateDeviceMicrophone = enabled
    this.settings.update({
      virtualMicIsolateDeviceMicrophone: enabled
    })
    this.micIsolationError = null
    this.changed()

    const needsImmediate =
      this.phase === 'streaming' || this.micIsolationActive
    if (!needsImmediate) return
    const serial =
      this.host.targetSerial ?? this.micIsolationPendingSerial
    if (!serial) {
      await this.rollbackIsolationPreference(actualBefore)
      this.micIsolationError =
        '没有可用的目标设备，无法切换麦克风屏蔽'
      this.changed()
      return
    }
    if (!this.host.acquireBusy()) {
      this.micIsolationError = '等待当前操作完成后再试'
      this.changed()
      return
    }

    this.isTogglingMicIsolation = true
    this.changed()
    try {
      if (enabled) {
        await this.setDeviceMicPrivacy(true, serial)
        this.micIsolationActive = true
        this.markMicIsolationPending(serial)
        this.host.log('info', '已屏蔽设备物理麦克风', serial)
      } else {
        await this.setDeviceMicPrivacy(false, serial)
        this.micIsolationActive = false
        this.clearMicIsolationPending()
        this.host.log('info', '已恢复设备物理麦克风', serial)
      }
    } catch (error) {
      await this.rollbackIsolationPreference(actualBefore)
      this.micIsolationError =
        enabled
          ? `物理麦克风屏蔽失败\n${errorText(error)}`
          : `设备收音恢复失败\n${errorText(error)}`
      this.host.log(
        'error',
        enabled
          ? '屏蔽设备麦克风失败'
          : '恢复物理麦克风失败',
        errorText(error)
      )
    } finally {
      this.isTogglingMicIsolation = false
      this.host.releaseBusy()
      this.changed()
    }
  }

  async restorePendingMicIsolation(): Promise<void> {
    if (this.session || this.isBusy) return
    const serial = this.micIsolationPendingSerial
    if (!serial) return
    if (!this.host.devices.some((device) => device.serial === serial)) {
      this.micIsolationError =
        `上次屏蔽的物理麦克风尚未恢复；连接设备 ${serial} 后再试`
      this.changed()
      return
    }
    if (this.host.busy || !this.host.acquireBusy()) return

    this.isTogglingMicIsolation = true
    this.changed()
    try {
      await this.setDeviceMicPrivacy(false, serial)
      this.micIsolationActive = false
      this.clearMicIsolationPending()
      this.micIsolationError = null
      this.host.log('info', '已补恢复设备物理麦克风', serial)
    } catch (error) {
      this.micIsolationError =
        `设备收音恢复失败\n${errorText(error)}`
    } finally {
      this.isTogglingMicIsolation = false
      this.host.releaseBusy()
      this.changed()
    }
  }

  async restoreMicIsolationManually(): Promise<void> {
    if (!this.canToggleMicIsolation) return
    const serial =
      this.micIsolationPendingSerial ?? this.host.targetSerial
    if (!serial) {
      this.micIsolationError = '没有可用的目标设备'
      this.changed()
      return
    }
    if (!this.host.devices.some((device) => device.serial === serial)) {
      this.micIsolationError = `设备 ${serial} 当前不在线`
      this.changed()
      return
    }
    if (!this.host.acquireBusy()) {
      this.micIsolationError = '等待当前操作完成'
      this.changed()
      return
    }

    this.isTogglingMicIsolation = true
    this.changed()
    try {
      await this.setDeviceMicPrivacy(false, serial)
      this.micIsolationActive = false
      this.clearMicIsolationPending()
      this.micIsolationError = null
      this.host.log(
        'info',
        '已手动恢复设备物理麦克风',
        serial
      )
    } catch (error) {
      this.micIsolationError =
        `设备收音恢复失败\n${errorText(error)}`
    } finally {
      this.isTogglingMicIsolation = false
      this.host.releaseBusy()
      this.changed()
    }
  }

  snapshot(): VirtualMicSnapshot {
    return {
      phase: this.phase,
      phaseMessage:
        this.phase === 'failed' ? this.lastError : null,
      targetPackage: this.targetPackageValue,
      selectedVoiceIdentifier: this.selectedVoiceValue,
      capabilities: this.capabilities,
      capabilitiesSerial: this.capabilitiesSerial,
      statusDetail: this.statusDetail,
      lastError: this.lastError,
      isSynthesizing: this.isSynthesizing,
      isPreviewing: this.isPreviewing,
      sentAudioSeconds: this.sentAudioSeconds,
      routingState: this.routingState,
      routingText: this.routingText,
      isReapplyingMix: this.isReapplyingMix,
      isolateDeviceMicrophone: this.isolateDeviceMicrophone,
      micIsolationActive: this.micIsolationActive,
      micIsolationPendingSerial: this.micIsolationPendingSerial,
      micIsolationError: this.micIsolationError,
      isTogglingMicIsolation: this.isTogglingMicIsolation,
      canDetect: this.canDetect,
      canStart: this.canStart,
      canStop: this.canStop,
      canSpeak: this.canSpeak,
      canReapplyMix: this.canReapplyMix,
      canToggleMicIsolation: this.canToggleMicIsolation,
      statusText: this.statusText,
      targetUidText: this.targetUidText,
      capabilitySummary: this.capabilitySummary
    }
  }

  getSnapshot(): VirtualMicSnapshot {
    return this.snapshot()
  }

  private createSession(
    serial: string,
    uid: number,
    jarPath: string
  ): VirtualMicSessionLike {
    let session: VirtualMicSessionLike
    const options: VirtualMicSessionOptions = {
      serial,
      targetUid: uid,
      jarPath,
      adb: this.host.adb,
      onLog: (line) => {
        if (this.session !== session) return
        this.host.log('info', '虚拟麦克风', line)
        this.statusDetail = line
        this.changed()
      },
      onTerminated: (message) => {
        void this.handleTermination(session, message)
      }
    }
    session =
      this.options.sessionFactory?.(options) ??
      new VirtualMicSession(options)
    return session
  }

  private async performStop(): Promise<void> {
    this.stopRouteMonitor()
    this.routingState = { kind: 'unknown' }
    this.startToken += 1
    this.mixGeneration += 1
    this.isSynthesizing = false
    this.isReapplyingMix = false

    const session = this.session
    this.session = null
    if (!session) {
      this.host.setVirtualMicActive(false)
      if (this.micIsolationActive || this.micIsolationPendingSerial) {
        const serial = this.micIsolationPendingSerial
        if (serial) {
          await this.restoreMicIsolationAfterStop(serial)
        }
      }
      this.phase = 'idle'
      this.statusDetail = '尚未启动'
      this.changed()
      return
    }

    this.phase = 'stopping'
    this.statusDetail = '正在清理注入会话'
    this.changed()
    try {
      await session.stop()
      await this.restoreMicIsolationAfterStop(session.serial)
    } finally {
      this.host.setVirtualMicActive(false)
      this.phase = 'idle'
      this.statusDetail = '注入已结束'
      this.host.log('info', '已停止虚拟麦克风')
      this.changed()
    }
  }

  private async failStart(
    session: VirtualMicSessionLike,
    message: string
  ): Promise<void> {
    await session.stop()
    if (this.session === session) this.session = null
    this.stopRouteMonitor()
    this.host.setVirtualMicActive(false)
    this.phase = 'failed'
    this.lastError = message
    this.statusDetail = message
    this.host.log('error', '虚拟麦克风启动失败', message)
    this.changed()
  }

  private async handleTermination(
    terminated: VirtualMicSessionLike,
    message: string
  ): Promise<void> {
    if (this.session !== terminated) return
    this.startToken += 1
    this.mixGeneration += 1
    this.session = null
    this.stopRouteMonitor()
    this.host.setVirtualMicActive(false)
    this.phase = 'failed'
    this.lastError = message
    this.statusDetail = message
    this.isSynthesizing = false
    this.host.log('error', '虚拟麦克风中断', message)
    this.changed()
    await terminated.stop()
  }

  private startRouteMonitor(session: VirtualMicSessionLike): void {
    this.stopRouteMonitor()
    const generation = this.routeGeneration
    this.routingState = { kind: 'unknown' }
    let lastStateKey: string | null = null
    let first = true

    const poll = async (): Promise<void> => {
      if (
        generation !== this.routeGeneration ||
        this.session !== session
      ) {
        return
      }
      const records = await session.recordRouting()
      if (
        generation !== this.routeGeneration ||
        this.session !== session
      ) {
        return
      }
      const state = routingStateFromRecords(records)
      const key = routingKey(state)
      if (key !== lastStateKey) {
        lastStateKey = key
        this.routingState = state
        this.statusDetail = routingStateText(state)
        this.logRoutingTransition(state, records)
        this.changed()
      }
      if (
        generation === this.routeGeneration &&
        this.session === session
      ) {
        first = false
        this.routeTimer = setTimeout(() => {
          void poll()
        }, 3_000)
      }
    }

    const delayMs = first ? 1_000 : 3_000
    this.routeTimer = setTimeout(() => {
      void poll()
    }, delayMs)
  }

  private stopRouteMonitor(): void {
    this.routeGeneration += 1
    if (this.routeTimer) clearTimeout(this.routeTimer)
    this.routeTimer = null
  }

  private logRoutingTransition(
    state: VirtualMicRoutingState,
    records: VirtualMicRecord[]
  ): void {
    const sessions = records
      .map(
        (record) =>
          `session ${record.session} ${recordDevice(record.device)} ${
            record.state
          }`
      )
      .join('\n')
    switch (state.kind) {
      case 'unknown':
        return
      case 'noRecord':
        this.host.log(
          'info',
          '目标应用还没有打开录音',
          '让语音助手进入录音/唤醒状态后会自动走虚拟麦克风'
        )
        return
      case 'physical':
        this.host.log(
          'warning',
          '目标应用录音仍在物理麦克风上',
          `${sessions}\n可在语音注入中重新选路`
        )
        return
      case 'submix':
        this.host.log(
          state.active ? 'success' : 'info',
          state.active
            ? '录音已走虚拟麦克风'
            : '录音已选到虚拟麦克风，等待开始采集',
          sessions
        )
        return
    }
  }

  private async restartTargetUntilStable(
    serial: string,
    packageName: string,
    isCancelled: () => boolean,
    attempts = RESTART_ATTEMPTS,
    stableSeconds = STABLE_START_SECONDS
  ): Promise<void> {
    for (let attempt = 1; attempt <= attempts; attempt += 1) {
      if (isCancelled()) throw new CancelledError()
      if (attempt > 1) {
        this.statusDetail =
          `目标应用已退出，正在重试 ${attempt}/${attempts}`
        this.host.log(
          'warning',
          '目标应用启动后又退出',
          `第 ${attempt} 次尝试`
        )
        this.changed()
      }

      await this.runAdb([
        '-s',
        serial,
        'shell',
        'am',
        'force-stop',
        packageName
      ])
      await delay(1_000)
      if (isCancelled()) throw new CancelledError()

      const resolved = await this.runAdb([
        '-s',
        serial,
        'shell',
        'cmd',
        'package',
        'resolve-activity',
        '--brief',
        packageName
      ])
      const component = resolved
        .split(/\r?\n/)
        .map((line) => line.trim())
        .filter((line) => line.includes('/'))
        .at(-1)
      if (!component) {
        throw new Error(
          `cmd package resolve-activity --brief ${packageName}\n` +
            (resolved.trim() || '没有返回启动 Activity')
        )
      }
      await this.runAdb([
        '-s',
        serial,
        'shell',
        'am',
        'start',
        '-n',
        component
      ])

      let aliveSince: number | null = null
      const deadline =
        Date.now() + (stableSeconds + 20) * 1_000
      while (Date.now() < deadline) {
        await delay(2_000)
        if (isCancelled()) throw new CancelledError()
        if (await this.targetIsAlive(serial, packageName)) {
          if (aliveSince === null) aliveSince = Date.now()
          if (
            aliveSince !== null &&
            Date.now() - aliveSince >= stableSeconds * 1_000
          ) {
            return
          }
        } else {
          aliveSince = null
        }
      }
    }
    throw new Error(
      '目标应用启动后反复崩溃（InitVocabCompiler / MDS 初始化），请稍后重试'
    )
  }

  private async targetIsAlive(
    serial: string,
    packageName: string
  ): Promise<boolean> {
    try {
      const output = await this.host.adb.run(
        ['-s', serial, 'shell', 'ps', '-A', '-o', 'PID,NAME'],
        10_000
      )
      if (!output.isSuccess) return false
      return output.stdoutText.split(/\r?\n/).some((line) => {
        const tokens = line.trim().split(/\s+/)
        return tokens.at(-1) === packageName
      })
    } catch {
      return false
    }
  }

  private async setDeviceMicPrivacy(
    enabled: boolean,
    serial: string,
    timeoutMs = 10_000
  ): Promise<void> {
    const args = sensorPrivacyArgs(serial, enabled)
    if (args.length === 0) {
      throw new Error('目标设备 serial 为空')
    }
    const output = await this.host.adb.run(args, timeoutMs)
    const lower = output.combined.toLowerCase()
    const unsupported =
      lower.includes('unknown command') ||
      lower.includes('not supported') ||
      lower.includes('unsupported')
    if (
      !output.isSuccess ||
      adbOutputIndicatesFailure(output.combined) ||
      unsupported
    ) {
      throw new Error(
        `sensor_privacy ${enabled ? 'enable' : 'disable'} 失败\n` +
          (output.combined || `adb exit ${output.exitCode}`)
      )
    }
  }

  private async restoreMicIsolationAfterStop(
    serial: string,
    timeoutMs = 10_000
  ): Promise<void> {
    if (!this.micIsolationActive) return
    try {
      await this.setDeviceMicPrivacy(false, serial, timeoutMs)
      this.micIsolationActive = false
      this.clearMicIsolationPending()
      this.micIsolationError = null
    } catch (error) {
      this.micIsolationError =
        `设备收音恢复失败\n${errorText(error)}`
    }
  }

  private markMicIsolationPending(serial: string): void {
    this.micIsolationPendingSerial = serial
    this.settings.update({
      virtualMicMicIsolationPendingSerial: serial
    })
  }

  private clearMicIsolationPending(): void {
    this.micIsolationPendingSerial = null
    this.settings.update({
      virtualMicMicIsolationPendingSerial: null
    })
  }

  private async rollbackIsolationPreference(
    value: boolean
  ): Promise<void> {
    this.isolateDeviceMicrophone = value
    this.settings.update({
      virtualMicIsolateDeviceMicrophone: value
    })
  }

  private setFailed(message: string, updateDetail = true): void {
    this.phase = 'failed'
    this.lastError = message
    if (updateDetail) this.statusDetail = message
    this.changed()
  }

  private async runAdb(args: string[]): Promise<string> {
    const output = await this.host.adb.run(args, 20_000)
    if (!output.isSuccess) {
      throw new Error(
        `${this.host.adb.display(args)}\n` +
          (output.combined || `adb exit ${output.exitCode}`)
      )
    }
    return output.stdoutText
  }

  private async runAdbBestEffort(args: string[]): Promise<string> {
    try {
      const output = await this.host.adb.run(args, 20_000)
      return output.isSuccess ? output.stdoutText : ''
    } catch {
      return ''
    }
  }

  private changed(): void {
    if (this.emitScheduled) return
    this.emitScheduled = true
    queueMicrotask(() => {
      this.emitScheduled = false
      const snapshot = this.snapshot()
      this.emit('snapshot', snapshot)
      this.emit('state', snapshot)
      this.host.changed?.()
    })
  }
}

class CancelledError extends Error {
  constructor() {
    super('操作已取消')
    this.name = 'CancelledError'
  }
}

function routingKey(state: VirtualMicRoutingState): string {
  switch (state.kind) {
    case 'unknown':
    case 'noRecord':
      return state.kind
    case 'physical':
      return `${state.kind}:${state.device}`
    case 'submix':
      return `${state.kind}:${state.device}:${state.active}`
  }
}

function recordDevice(device: string): string {
  return device.split(',', 1)[0] ?? ''
}

function delay(milliseconds: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
