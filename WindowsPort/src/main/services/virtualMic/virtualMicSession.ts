import {
  spawn,
  type ChildProcessByStdio
} from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { existsSync, statSync } from 'node:fs'
import { createConnection, type Socket } from 'node:net'
import { join } from 'node:path'
import type { Readable } from 'node:stream'
import type { VirtualMicRecord } from '../../../shared/model/virtualMic'
import { parseRoutingRecords } from '../../../shared/model/virtualMic'
import { adbOutputIndicatesFailure } from '../adb/adbFailure'
import type { AdbRunner } from '../adb/adbRunner'
import { PcmStreamer } from './pcmStreamer'

const READY_TIMEOUT_MS = 15_000
const READY_POLL_MS = 100
const CONNECT_TIMEOUT_MS = 10_000
const CONNECT_RETRY_MS = 120

type AdbShellProcess = ChildProcessByStdio<null, Readable, Readable>

export interface VirtualMicSessionOptions {
  serial: string
  targetUid: number
  jarPath?: string
  adb: AdbRunner
  onLog?: (line: string) => void
  onTerminated?: (message: string) => void
  onFrames?: (totalFrames: number) => void
}

export class VirtualMicSessionError extends Error {
  constructor(
    readonly kind:
      | 'helperMissing'
      | 'commandFailed'
      | 'invalidForwardPort'
      | 'socket'
      | 'timeout'
      | 'helperExited',
    message: string
  ) {
    super(message)
    this.name = 'VirtualMicSessionError'
  }
}

export function resolveVirtualMicJarPath(
  explicit?: string
): string | null {
  const resourcesPath = (
    process as NodeJS.Process & { resourcesPath?: string }
  ).resourcesPath
  const candidates = [
    explicit,
    process.env.TXZ_VMIC_JAR,
    resourcesPath
      ? join(resourcesPath, 'resources', 'txz-vmic.jar')
      : null,
    resourcesPath ? join(resourcesPath, 'txz-vmic.jar') : null,
    join(process.cwd(), 'resources', 'txz-vmic.jar'),
    join(process.cwd(), 'WindowsPort', 'resources', 'txz-vmic.jar'),
    join(
      process.cwd(),
      'Sources',
      'TXZRemote',
      'Resources',
      'txz-vmic.jar'
    )
  ]
  return candidates.find(isReadableFile) ?? null
}

export class VirtualMicSession {
  readonly serial: string
  readonly targetUid: number

  private readonly adb: AdbRunner
  private readonly jarPath: string | null
  private readonly onLog?: (line: string) => void
  private readonly onTerminated?: (message: string) => void
  private readonly onFrames?: (totalFrames: number) => void
  private readonly id = randomSessionId()

  private serverProcess: AdbShellProcess | null = null
  private socket: Socket | null = null
  private streamer: PcmStreamer | null = null
  private forwardedPort: number | null = null
  private remotePID: number | null = null
  private helperReady = false
  private serverExited = false
  private started = false
  private stopped = false
  private terminatedNotified = false
  private cleanupPromise: Promise<void> | null = null
  private streamFailurePromise: Promise<void> | null = null

  private get remoteJarPath(): string {
    return `/data/local/tmp/txz-vmic-${this.id}.jar`
  }

  private get remotePidPath(): string {
    return `/data/local/tmp/txz-vmic-${this.id}.pid`
  }

  private get socketName(): string {
    return `txz_vmic_${this.id}`
  }

  constructor(options: VirtualMicSessionOptions) {
    this.serial = options.serial
    this.targetUid = options.targetUid
    this.adb = options.adb
    this.jarPath = resolveVirtualMicJarPath(options.jarPath)
    this.onLog = options.onLog
    this.onTerminated = options.onTerminated
    this.onFrames = options.onFrames
  }

  async start(): Promise<void> {
    if (this.started) {
      throw new VirtualMicSessionError(
        'socket',
        '虚拟麦克风会话已经开始'
      )
    }
    this.started = true
    if (!this.jarPath) {
      throw new VirtualMicSessionError(
        'helperMissing',
        '缺少注入组件 txz-vmic.jar，请重新构建应用'
      )
    }

    try {
      await this.runAdb(
        ['push', this.jarPath, this.remoteJarPath],
        30_000
      )
      this.ensureNotStopped()

      const forward = await this.runAdb(
        [
          'forward',
          'tcp:0',
          `localabstract:${this.socketName}`
        ],
        10_000
      )
      this.ensureNotStopped()
      const portText = forward.trim()
      const port = Number(portText)
      if (!Number.isInteger(port) || port < 1 || port > 65_535) {
        throw new VirtualMicSessionError(
          'invalidForwardPort',
          `转发端口无效\n${portText}`
        )
      }
      this.forwardedPort = port

      await this.launchServer()
      await this.waitForHelperReady()
      const socket = await this.connectWithRetry(port)
      if (this.stopped) {
        socket.destroy()
        throw new Error('虚拟麦克风会话已停止')
      }
      this.socket = socket
      const streamer = new PcmStreamer(socket, {
        onFailure: (detail) => {
          void this.handleStreamFailure(detail)
        },
        onFrames: this.onFrames
      })
      this.streamer = streamer
      // READY 只保证 AudioTrack 已经开始播放；连接成功后必须立刻
      // 每 20 ms 写静音，不能等待录音选路结果。
      streamer.start()
      this.onLog?.(
        `注入通道已连接\ntcp:${port} → ${this.socketName}`
      )
    } catch (error) {
      await this.stop()
      throw error
    }
  }

  enqueue(samples: Int16Array | readonly number[]): void {
    this.streamer?.enqueue(samples)
  }

  clearPendingAudio(): void {
    this.streamer?.clear()
  }

  async recordRouting(): Promise<VirtualMicRecord[]> {
    try {
      const output = await this.adb.run(
        [
          '-s',
          this.serial,
          'shell',
          'dumpsys',
          'media.audio_policy'
        ],
        10_000
      )
      if (!output.isSuccess) return []
      return parseRoutingRecords(output.stdoutText, this.targetUid)
    } catch {
      return []
    }
  }

  async stop(): Promise<void> {
    if (this.cleanupPromise) return await this.cleanupPromise
    this.cleanupPromise = this.cleanup()
    return await this.cleanupPromise
  }

  private async cleanup(): Promise<void> {
    this.stopped = true
    this.streamer?.stop()
    this.streamer = null

    const socket = this.socket
    this.socket = null
    if (socket) {
      socket.destroy()
    }

    const child = this.serverProcess
    this.serverProcess = null
    if (child && child.exitCode === null && !child.killed) {
      child.kill()
      await waitForExit(child, 1_000)
      if (child.exitCode === null) child.kill('SIGKILL')
    }

    const port = this.forwardedPort
    const pid = this.remotePID
    this.forwardedPort = null
    this.remotePID = null

    if (port !== null) {
      await this.runCleanupAdb(
        ['forward', '--remove', `tcp:${port}`],
        3_000
      )
    }
    if (pid !== null) {
      await this.runCleanupAdb(
        ['shell', 'kill', '-9', String(pid)],
        2_000
      )
    }
    await this.runCleanupAdb(
      ['shell', 'rm', '-f', this.remoteJarPath, this.remotePidPath],
      3_000
    )
  }

  private async launchServer(): Promise<void> {
    const binary = this.adb.binaryPath
    if (!binary) {
      throw new VirtualMicSessionError(
        'commandFailed',
        '未找到 ADB，无法启动虚拟麦克风'
      )
    }
    const shellCommand = [
      `echo $$ > ${this.remotePidPath};`,
      'echo TXZ_VMIC_PID=$$;',
      `CLASSPATH=${this.remoteJarPath}`,
      'exec',
      'app_process',
      '/',
      'com.txzremote.vmic.Server',
      '--socket',
      this.socketName,
      '--uid',
      String(this.targetUid)
    ].join(' ')

    const child = spawn(
      binary,
      ['-s', this.serial, 'shell', shellCommand],
      {
        windowsHide: true,
        stdio: ['ignore', 'pipe', 'pipe']
      }
    )
    this.serverProcess = child
    this.attachServerOutput(child)

    child.on('error', (error) => {
      this.serverExited = true
      if (!this.stopped) {
        this.notifyTerminated(
          `设备端虚拟麦克风进程启动失败\n${error.message}`
        )
      }
    })
    child.on('exit', (code) => {
      this.serverExited = true
      if (this.stopped || this.terminatedNotified) return
      this.notifyTerminated(
        code === 0
          ? '设备端虚拟麦克风进程已结束'
          : `设备端虚拟麦克风进程退出（${code ?? '未知'}）`
      )
    })

    await new Promise<void>((resolve, reject) => {
      let settled = false
      const onSpawn = (): void => {
        if (settled) return
        settled = true
        child.off('error', onError)
        resolve()
      }
      const onError = (error: Error): void => {
        if (settled) return
        settled = true
        child.off('spawn', onSpawn)
        reject(error)
      }
      child.once('spawn', onSpawn)
      child.once('error', onError)
    })
  }

  private attachServerOutput(
    child: AdbShellProcess
  ): void {
    for (const stream of [child.stdout, child.stderr]) {
      let pending = ''
      stream.on('data', (chunk: Buffer | string) => {
        pending += Buffer.isBuffer(chunk)
          ? chunk.toString('utf8')
          : chunk
        for (;;) {
          const newline = pending.indexOf('\n')
          if (newline < 0) break
          const line = pending
            .slice(0, newline)
            .replace(/\r$/, '')
            .trim()
          pending = pending.slice(newline + 1)
          if (line) this.handleServerLine(line)
        }
      })
      stream.on('end', () => {
        const line = pending.replace(/\r$/, '').trim()
        pending = ''
        if (line) this.handleServerLine(line)
      })
    }
  }

  private handleServerLine(line: string): void {
    if (line === 'TXZ_VMIC_READY') {
      this.helperReady = true
      return
    }
    const pidPrefix = 'TXZ_VMIC_PID='
    if (line.startsWith(pidPrefix)) {
      const pid = Number(line.slice(pidPrefix.length).trim())
      if (Number.isInteger(pid) && pid > 0) this.remotePID = pid
      return
    }
    this.onLog?.(line)
  }

  private async waitForHelperReady(): Promise<void> {
    const deadline = Date.now() + READY_TIMEOUT_MS
    while (Date.now() < deadline) {
      this.ensureNotStopped()
      if (this.helperReady) return
      if (this.serverExited) {
        throw new VirtualMicSessionError(
          'helperExited',
          'helper 在 TXZ_VMIC_READY 之前退出（AudioTrack 注册失败），请重试'
        )
      }
      await delay(READY_POLL_MS)
    }
    throw new VirtualMicSessionError(
      'timeout',
      '等待设备端 helper 就绪超时'
    )
  }

  private async connectWithRetry(port: number): Promise<Socket> {
    const deadline = Date.now() + CONNECT_TIMEOUT_MS
    let lastDetail = '没有收到设备端响应'
    while (Date.now() < deadline) {
      this.ensureNotStopped()
      if (this.serverExited) {
        throw new VirtualMicSessionError(
          'helperExited',
          'helper 在建立连接前已退出（AudioTrack 空转被移除或注册失败），请重试'
        )
      }
      try {
        return await connectTcp(port, 1_000)
      } catch (error) {
        lastDetail = errorText(error)
        await delay(CONNECT_RETRY_MS)
      }
    }
    throw new VirtualMicSessionError(
      'timeout',
      `等待设备端虚拟麦克风；${lastDetail}`
    )
  }

  private async handleStreamFailure(detail: string): Promise<void> {
    if (this.stopped) return
    if (!this.streamFailurePromise) {
      this.streamFailurePromise = (async () => {
        await this.stop()
        if (!this.terminatedNotified) {
          this.terminatedNotified = true
          this.onTerminated?.(`注入音频流中断\n${detail}`)
        }
      })()
    }
    await this.streamFailurePromise
  }

  private notifyTerminated(message: string): void {
    if (this.stopped || this.terminatedNotified) return
    this.terminatedNotified = true
    this.onTerminated?.(message)
  }

  private ensureNotStopped(): void {
    if (this.stopped) {
      throw new Error('虚拟麦克风会话已停止')
    }
  }

  private async runAdb(
    args: string[],
    timeoutMs: number
  ): Promise<string> {
    const fullArgs = ['-s', this.serial, ...args]
    const output = await this.adb.run(fullArgs, timeoutMs)
    if (!output.isSuccess || adbOutputIndicatesFailure(output.combined)) {
      throw new VirtualMicSessionError(
        'commandFailed',
        `注入命令执行失败\n${this.adb.display(fullArgs)}\n${
          output.combined || `adb exit ${output.exitCode}`
        }`
      )
    }
    return output.stdoutText
  }

  private async runCleanupAdb(
    args: string[],
    timeoutMs: number
  ): Promise<void> {
    try {
      await this.adb.run(
        ['-s', this.serial, ...args],
        timeoutMs
      )
    } catch {
      // Cleanup is best effort and every command is individually bounded.
    }
  }
}

function randomSessionId(): string {
  return randomUUID().replaceAll('-', '').slice(0, 12).toLowerCase()
}

function isReadableFile(path: string | null | undefined): path is string {
  if (!path) return false
  try {
    return existsSync(path) && statSync(path).isFile()
  } catch {
    return false
  }
}

function delay(milliseconds: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

async function connectTcp(
  port: number,
  timeoutMs: number
): Promise<Socket> {
  return await new Promise<Socket>((resolve, reject) => {
    const socket = createConnection({
      host: '127.0.0.1',
      port
    })
    let settled = false
    const finish = (error: Error | null): void => {
      if (settled) return
      settled = true
      clearTimeout(timer)
      socket.off('connect', onConnect)
      socket.off('error', onError)
      socket.off('close', onClose)
      if (error) {
        socket.destroy()
        reject(error)
      } else {
        socket.setNoDelay(true)
        resolve(socket)
      }
    }
    const onConnect = (): void => finish(null)
    const onError = (error: Error): void =>
      finish(
        new VirtualMicSessionError(
          'socket',
          `连接 127.0.0.1:${port} 失败\n${error.message}`
        )
      )
    const onClose = (): void =>
      finish(
        new VirtualMicSessionError(
          'socket',
          `连接 127.0.0.1:${port} 时设备关闭了端口`
        )
      )
    const timer = setTimeout(
      () =>
        finish(
          new VirtualMicSessionError(
            'timeout',
            `连接 127.0.0.1:${port} 超时`
          )
        ),
      timeoutMs
    )
    socket.once('connect', onConnect)
    socket.once('error', onError)
    socket.once('close', onClose)
  })
}

async function waitForExit(
  child: AdbShellProcess,
  timeoutMs: number
): Promise<void> {
  if (child.exitCode !== null) return
  await new Promise<void>((resolve) => {
    const timer = setTimeout(() => {
      child.off('exit', onExit)
      resolve()
    }, timeoutMs)
    const onExit = (): void => {
      clearTimeout(timer)
      resolve()
    }
    child.once('exit', onExit)
  })
}
