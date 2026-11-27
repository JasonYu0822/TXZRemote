import { EventEmitter } from 'node:events'
import type {
  LogLevel,
  MirrorCache,
  MirrorPhaseKind,
  MirrorSnapshot,
  MirrorVideoPacket,
  VideoSize
} from '../../../shared/domain'
import type { AdbRunner } from '../adb/adbRunner'
import {
  MirrorSession,
  type MirrorSessionOptions,
  type MirrorVideoPacketHandler
} from './mirrorSession'

const MAX_CACHED_GOP_BYTES = 12 * 1024 * 1024

export interface MirrorHost {
  readonly adb: AdbRunner
  readonly targetSerial: string | null
  readonly selectedSerial: string | null
  readonly mirrorControlPreference?: boolean
  acquireBusy(): boolean
  releaseBusy(): void
  setScreenMirrorActive(active: boolean, serial?: string | null): void
  log(level: LogLevel, text: string, detail?: string | null): void
  setMirrorControlPreference?(enabled: boolean): void
}

export interface MirrorSessionLike {
  start(): Promise<void>
  stop(): Promise<void>
  sendControl(data: Uint8Array): boolean
  getCache(): MirrorCache
}

export interface MirrorControllerOptions {
  controlEnabled?: boolean
  serverPath?: string
  maxSize?: number
  maxFPS?: number
  bitRate?: number
  sessionFactory?: (options: MirrorSessionOptions) => MirrorSessionLike
}

export class MirrorController extends EventEmitter {
  phase: MirrorPhaseKind = 'idle'
  phaseMessage: string | null = null
  controlEnabled: boolean
  firstFrameReceived = false
  videoSize: VideoSize | null = null
  statusDetail = ''

  private session: MirrorSessionLike | null = null
  private configPayload: Uint8Array | null = null
  private gopPackets: MirrorVideoPacket[] = []
  private gopBytes = 0
  private startTask: Promise<void> | null = null
  private stopTask: Promise<void> | null = null
  private generation = 0
  private stopRequested = false
  private restartAfterStop = false
  private holdsSetupBusy = false
  private everReceivedFrame = false
  private emitScheduled = false
  private readonly options: MirrorControllerOptions
  private readonly host: MirrorHost

  constructor(host: MirrorHost, options: MirrorControllerOptions = {}) {
    super()
    this.host = host
    this.options = options
    this.controlEnabled =
      options.controlEnabled ??
      host.mirrorControlPreference ??
      false
  }

  get isRunning(): boolean {
    return (
      this.phase === 'starting' ||
      this.phase === 'waitingForVideo' ||
      this.phase === 'streaming' ||
      this.phase === 'stopping'
    )
  }

  get isControlActive(): boolean {
    return (
      this.controlEnabled &&
      this.phase === 'streaming' &&
      this.session !== null
    )
  }

  get canStart(): boolean {
    return this.phase === 'idle' || this.phase === 'failed'
  }

  get canStop(): boolean {
    return (
      this.phase === 'starting' ||
      this.phase === 'waitingForVideo' ||
      this.phase === 'streaming'
    )
  }

  get canChangeControlMode(): boolean {
    return this.phase !== 'starting' && this.phase !== 'stopping'
  }

  get statusText(): string {
    switch (this.phase) {
      case 'idle':
        return '尚未连接画面'
      case 'starting':
        return '正在准备投屏'
      case 'waitingForVideo':
        return '通道已就绪，等待画面'
      case 'streaming':
        return this.controlEnabled
          ? '画面已连接，可操作设备'
          : '画面已连接，仅查看'
      case 'stopping':
        return '正在结束投屏'
      case 'failed':
        return this.phaseMessage ?? '投屏失败'
    }
  }

  start(): Promise<void> {
    if (this.startTask) return this.startTask
    if (!this.canStart) return Promise.resolve()
    const task = this.performStart()
    this.startTask = task
    void task
      .then(() => {
        if (this.startTask === task) this.startTask = null
      })
      .catch(() => {
        if (this.startTask === task) this.startTask = null
      })
    return task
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

  async stopAndWait(timeoutMs = 15_000): Promise<boolean> {
    this.restartAfterStop = false
    const stopped = this.stop()
    return await Promise.race([
      stopped.then(() => true),
      new Promise<boolean>((resolve) =>
        setTimeout(() => resolve(false), timeoutMs)
      )
    ])
  }

  async shutdownAndWait(): Promise<void> {
    this.restartAfterStop = false
    this.generation += 1
    const startTask = this.startTask
    if (startTask) {
      await Promise.race([
        startTask.catch(() => undefined),
        new Promise<void>((resolve) => setTimeout(resolve, 15_000))
      ])
    }
    const stopTask = this.stopTask
    if (stopTask) {
      await Promise.race([
        stopTask.catch(() => undefined),
        new Promise<void>((resolve) => setTimeout(resolve, 15_000))
      ])
    }

    const active = this.session
    this.session = null
    if (active) {
      await Promise.race([
        active.stop(),
        new Promise<void>((resolve) => setTimeout(resolve, 15_000))
      ])
    }

    this.releaseSetupBusy()
    this.host.setScreenMirrorActive(false)
    this.phase = 'idle'
    this.phaseMessage = null
    this.statusDetail = ''
    this.firstFrameReceived = false
    this.videoSize = null
    this.configPayload = null
    this.resetGopCache()
    this.stopRequested = false
    this.changed()
  }

  async setControlEnabled(enabled: boolean): Promise<void> {
    if (!this.canChangeControlMode || enabled === this.controlEnabled) {
      return
    }
    this.controlEnabled = enabled
    this.host.setMirrorControlPreference?.(enabled)
    this.host.log(
      'info',
      enabled ? '投屏控制已开启' : '投屏已切换为只读',
      this.phase === 'streaming' || this.phase === 'waitingForVideo'
        ? '正在重启投屏以应用控制模式'
        : null
    )
    this.changed()

    if (this.phase === 'streaming' || this.phase === 'waitingForVideo') {
      this.restartAfterStop = true
      await this.stop()
    }
  }

  reportFirstFrame(): void {
    if (!this.session) return
    if (this.phase !== 'waitingForVideo' && this.phase !== 'starting') {
      return
    }
    this.firstFrameReceived = true
    this.everReceivedFrame = true
    this.phase = 'streaming'
    this.statusDetail = this.controlEnabled
      ? '键鼠输入将发送到设备'
      : '设备画面已同步'
    this.changed()
  }

  sendControl(data: Uint8Array): boolean {
    if (!this.isControlActive) return false
    return this.session?.sendControl(data) ?? false
  }

  getCache(): MirrorCache {
    return {
      videoSize: this.videoSize,
      configPayload: this.configPayload,
      gopPackets: this.gopPackets,
      controlEnabled: this.controlEnabled,
      serial: this.session ? this.sessionSerial : null
    }
  }

  get cache(): MirrorCache {
    return this.getCache()
  }

  snapshot(): MirrorSnapshot {
    return {
      phase: this.phase,
      phaseMessage: this.phase === 'failed' ? this.phaseMessage : null,
      controlEnabled: this.controlEnabled,
      firstFrameReceived: this.firstFrameReceived,
      videoSize: this.videoSize,
      statusText: this.statusText,
      statusDetail: this.statusDetail,
      canStart: this.canStart,
      canStop: this.canStop,
      canChangeControlMode: this.canChangeControlMode,
      showsDisconnectedOverlay:
        this.phase === 'failed' ||
        (this.phase === 'idle' && this.everReceivedFrame)
    }
  }

  getSnapshot(): MirrorSnapshot {
    return this.snapshot()
  }

  private sessionSerial: string | null = null

  private async performStart(): Promise<void> {
    const serial = this.host.targetSerial
    if (!serial) {
      this.fail(
        this.host.selectedSerial === null
          ? '请先连接设备'
          : '设备已离线，连接后自动选择可用设备'
      )
      return
    }
    if (!this.host.acquireBusy()) {
      this.fail('等待当前操作完成')
      return
    }

    this.holdsSetupBusy = true
    const generation = ++this.generation
    this.stopRequested = false
    this.restartAfterStop = false
    this.firstFrameReceived = false
    this.videoSize = null
    this.configPayload = null
    this.resetGopCache()
    this.statusDetail = '正在准备设备端组件'
    this.phase = 'starting'
    this.phaseMessage = null
    this.sessionSerial = serial
    this.host.setScreenMirrorActive(true, serial)
    this.host.log(
      'info',
      '开始屏幕投屏',
      `${serial}\n${this.controlEnabled ? '允许控制' : '只读'}`
    )
    this.changed()

    let session: MirrorSessionLike
    try {
      session = this.createSession(serial)
    } catch (error) {
      this.releaseSetupBusy()
      this.host.setScreenMirrorActive(false)
      this.fail(errorText(error))
      return
    }
    this.session = session
    let startError: unknown = null
    try {
      await session.start()
    } catch (error) {
      startError = error
    } finally {
      this.releaseSetupBusy()
    }

    if (
      generation !== this.generation ||
      this.stopRequested ||
      this.session !== session
    ) {
      return
    }

    if (startError) {
      this.session = null
      this.sessionSerial = null
      this.host.setScreenMirrorActive(false)
      this.phase = 'failed'
      this.phaseMessage = errorText(startError)
      this.statusDetail = this.phaseMessage
      this.host.log('error', '屏幕投屏启动失败', this.phaseMessage)
      this.changed()
      return
    }

    this.phase = 'waitingForVideo'
    this.statusDetail = '正在解码设备画面'
    this.changed()
  }

  private async performStop(): Promise<void> {
    const previousPhase = this.phase
    this.stopRequested = true
    this.generation += 1
    const session = this.session

    if (previousPhase === 'idle' || previousPhase === 'failed') {
      this.host.setScreenMirrorActive(false)
      this.sessionSerial = null
      if (previousPhase === 'failed') {
        this.finishStopped()
      }
      return
    }

    this.phase = 'stopping'
    this.statusDetail =
      previousPhase === 'starting'
        ? '正在取消连接'
        : '正在清理投屏会话'
    this.session = null
    this.sessionSerial = null
    this.changed()

    if (session) {
      await session.stop()
    }
    this.releaseSetupBusy()
    this.host.setScreenMirrorActive(false)
    this.finishStopped()

    if (this.restartAfterStop) {
      this.restartAfterStop = false
      await this.start()
    }
  }

  private createSession(serial: string): MirrorSessionLike {
    let session: MirrorSessionLike
    const onVideoPacket: MirrorVideoPacketHandler = (
      payload,
      isConfig,
      isKeyFrame,
      presentationTime
    ) => {
      if (this.session !== session) return
      if (isConfig) {
        this.configPayload = Uint8Array.from(payload)
      }
      const packet: MirrorVideoPacket = {
        payload,
        isConfig,
        isKeyFrame,
        presentationTime
      }
      if (!isConfig) {
        if (isKeyFrame) {
          this.gopPackets = []
          this.gopBytes = 0
        }
        if (this.gopPackets.length > 0 || isKeyFrame) {
          this.gopPackets.push({
            payload: Uint8Array.from(payload),
            isConfig: false,
            isKeyFrame,
            presentationTime
          })
          this.gopBytes += payload.byteLength
          if (this.gopBytes > MAX_CACHED_GOP_BYTES) {
            this.resetGopCache()
          }
        }
      }
      this.emit('video', packet)
    }

    const options: MirrorSessionOptions = {
      serial,
      control: this.controlEnabled,
      adb: this.host.adb,
      serverPath: this.options.serverPath,
      maxSize: this.options.maxSize,
      maxFPS: this.options.maxFPS,
      bitRate: this.options.bitRate,
      onVideoPacket,
      onSessionSize: (size) => {
        if (this.session !== session) return
        this.videoSize = size
        this.changed()
      },
      onState: (message) => {
        if (this.session !== session) return
        this.statusDetail = message
        this.changed()
      },
      onLog: (line) => {
        this.host.log('warning', '投屏', line)
      },
      onTerminated: (message) => {
        void this.handleTermination(session, message)
      }
    }

    session =
      this.options.sessionFactory?.(options) ?? new MirrorSession(options)
    return session
  }

  private async handleTermination(
    terminated: MirrorSessionLike,
    message: string
  ): Promise<void> {
    if (this.session !== terminated) return
    if (this.phase === 'stopping' || this.stopRequested) return

    this.generation += 1
    this.session = null
    this.sessionSerial = null
    this.firstFrameReceived = false
    this.videoSize = null
    this.configPayload = null
    this.resetGopCache()
    this.phase = 'failed'
    this.phaseMessage = message || '设备端投屏服务已结束'
    this.statusDetail = this.phaseMessage
    this.releaseSetupBusy()
    this.host.setScreenMirrorActive(false)
    this.host.log('error', '屏幕投屏已结束', this.phaseMessage)
    this.changed()
    await terminated.stop()
  }

  private finishStopped(): void {
    this.firstFrameReceived = false
    this.videoSize = null
    this.configPayload = null
    this.resetGopCache()
    this.phase = 'idle'
    this.phaseMessage = null
    this.statusDetail = ''
    this.stopRequested = false
    this.sessionSerial = null
    this.host.log('info', '已停止屏幕投屏')
    this.changed()
  }

  private fail(message: string): void {
    this.phase = 'failed'
    this.phaseMessage = message
    this.statusDetail = message
    this.host.log('error', '屏幕投屏失败', message)
    this.changed()
  }

  private resetGopCache(): void {
    this.gopPackets = []
    this.gopBytes = 0
  }

  private releaseSetupBusy(): void {
    if (!this.holdsSetupBusy) return
    this.holdsSetupBusy = false
    this.host.releaseBusy()
  }

  private changed(): void {
    if (this.emitScheduled) return
    this.emitScheduled = true
    queueMicrotask(() => {
      this.emitScheduled = false
      const snapshot = this.snapshot()
      this.emit('snapshot', snapshot)
      this.emit('state', snapshot)
    })
  }
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
