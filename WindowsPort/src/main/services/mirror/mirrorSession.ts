import {
  spawn,
  type ChildProcessByStdio
} from 'node:child_process'
import { randomInt } from 'node:crypto'
import { existsSync, statSync } from 'node:fs'
import { createConnection, type Socket } from 'node:net'
import { join } from 'node:path'
import type { Readable } from 'node:stream'
import type {
  MirrorCache,
  VideoSize
} from '../../../shared/domain'
import {
  parsePacketHeader,
  remoteJarPath,
  remotePidPath,
  SCRCPY_SERVER_VERSION,
  serverArguments,
  socketName
} from '../../../shared/model/scrcpy'
import { adbOutputIndicatesFailure } from '../adb/adbFailure'
import type { AdbRunner } from '../adb/adbRunner'

const VIDEO_CONNECT_DEADLINE_MS = 12_000
const VIDEO_CONNECT_RETRY_MS = 120
const CONTROL_CONNECT_DEADLINE_MS = 5_000
const CONTROL_CONNECT_RETRY_MS = 80
const MAX_PACKET_BYTES = 16 * 1024 * 1024
const CLEANUP_TIMEOUT_MS = 5_000

type AdbShellProcess = ChildProcessByStdio<null, Readable, Readable>

export type MirrorVideoPacketHandler = (
  payload: Uint8Array,
  isConfig: boolean,
  isKeyFrame: boolean,
  presentationTime: number
) => void

export interface MirrorSessionOptions {
  serial: string
  control: boolean
  adb: AdbRunner
  serverPath?: string
  maxSize?: number
  maxFPS?: number
  bitRate?: number
  onVideoPacket?: MirrorVideoPacketHandler
  onSessionSize?: (size: VideoSize) => void
  onState?: (message: string) => void
  onLog?: (line: string) => void
  onTerminated?: (message: string) => void
}

export class MirrorSessionError extends Error {
  constructor(
    readonly kind:
      | 'serverMissing'
      | 'commandFailed'
      | 'invalidForwardPort'
      | 'invalidHandshake'
      | 'unsupportedCodec'
      | 'socket'
      | 'timeout',
    message: string
  ) {
    super(message)
    this.name = 'MirrorSessionError'
  }
}

function isReadableFile(path: string | null | undefined): path is string {
  if (!path) return false
  try {
    return existsSync(path) && statSync(path).isFile()
  } catch {
    return false
  }
}

export function resolveScrcpyServerPath(explicit?: string): string | null {
  const resourcesPath = (
    process as NodeJS.Process & { resourcesPath?: string }
  ).resourcesPath
  const candidates = [
    explicit,
    process.env.SCRCPY_SERVER_PATH,
    resourcesPath
      ? join(resourcesPath, 'resources', 'scrcpy-server')
      : null,
    resourcesPath ? join(resourcesPath, 'scrcpy-server') : null,
    join(process.cwd(), 'resources', 'scrcpy-server'),
    join(process.cwd(), 'WindowsPort', 'resources', 'scrcpy-server'),
    join(
      process.cwd(),
      'Sources',
      'TXZRemote',
      'Resources',
      'scrcpy-server'
    )
  ]
  return candidates.find(isReadableFile) ?? null
}

function delay(milliseconds: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function attachLineReader(
  stream: NodeJS.ReadableStream,
  onLine: (line: string) => void
): void {
  let pending = ''
  stream.on('data', (chunk: Buffer | string) => {
    pending += Buffer.isBuffer(chunk) ? chunk.toString('utf8') : chunk
    for (;;) {
      const newline = pending.indexOf('\n')
      if (newline < 0) break
      const line = pending.slice(0, newline).replace(/\r$/, '').trim()
      pending = pending.slice(newline + 1)
      if (line) onLine(line)
    }
  })
  stream.on('end', () => {
    const line = pending.replace(/\r$/, '').trim()
    pending = ''
    if (line) onLine(line)
  })
}

class SocketReader {
  private buffered: Buffer = Buffer.alloc(0)
  private failure: Error | null = null
  private waiter: {
    count: number
    resolve: (data: Buffer) => void
    reject: (error: Error) => void
    timer: NodeJS.Timeout | null
  } | null = null
  private disposed = false

  private readonly onData = (chunk: Buffer): void => {
    if (this.disposed) return
    this.buffered =
      this.buffered.length === 0
        ? chunk
        : Buffer.concat([this.buffered, chunk])
    this.satisfyWaiter()
  }

  private readonly onError = (error: Error): void => {
    this.abort(new MirrorSessionError('socket', error.message))
  }

  private readonly onClose = (): void => {
    this.abort(
      new MirrorSessionError('socket', '设备已关闭视频连接')
    )
  }

  constructor(private readonly socket: Socket) {
    socket.on('data', this.onData)
    socket.on('error', this.onError)
    socket.on('close', this.onClose)
  }

  async readExactly(count: number, timeoutMs?: number): Promise<Buffer> {
    if (count === 0) return Buffer.alloc(0)
    if (this.failure) throw this.failure
    if (this.waiter) {
      throw new MirrorSessionError('socket', '视频流读取重入')
    }
    if (this.buffered.length >= count) {
      return this.consume(count)
    }

    return await new Promise<Buffer>((resolve, reject) => {
      const timer =
        timeoutMs === undefined
          ? null
          : setTimeout(() => {
              if (this.waiter?.timer !== timer) return
              this.waiter = null
              reject(
                new MirrorSessionError('timeout', '读取视频流超时')
              )
            }, timeoutMs)
      this.waiter = { count, resolve, reject, timer }
      this.satisfyWaiter()
    })
  }

  abort(error: Error): void {
    if (this.disposed) return
    this.failure = error
    const waiter = this.waiter
    this.waiter = null
    if (waiter?.timer) clearTimeout(waiter.timer)
    waiter?.reject(error)
    this.dispose()
  }

  dispose(): void {
    if (this.disposed) return
    this.disposed = true
    this.socket.off('data', this.onData)
    this.socket.off('error', this.onError)
    this.socket.off('close', this.onClose)
  }

  private satisfyWaiter(): void {
    const waiter = this.waiter
    if (!waiter || this.buffered.length < waiter.count) return
    this.waiter = null
    if (waiter.timer) clearTimeout(waiter.timer)
    waiter.resolve(this.consume(waiter.count))
  }

  private consume(count: number): Buffer {
    const data = this.buffered.subarray(0, count)
    this.buffered =
      this.buffered.length === count
        ? Buffer.alloc(0)
        : Buffer.from(this.buffered.subarray(count))
    return data
  }
}

interface ConnectedSocket {
  socket: Socket
  reader: SocketReader
}

export class MirrorSession {
  readonly serial: string
  readonly controlEnabled: boolean
  readonly scid: number

  private readonly adb: AdbRunner
  private readonly serverPath: string | null
  private readonly maxSize: number
  private readonly maxFPS: number
  private readonly bitRate: number
  private readonly onVideoPacket?: MirrorVideoPacketHandler
  private readonly onSessionSize?: (size: VideoSize) => void
  private readonly onState?: (message: string) => void
  private readonly onLog?: (line: string) => void
  private readonly onTerminated?: (message: string) => void

  private serverProcess: AdbShellProcess | null = null
  private videoSocket: Socket | null = null
  private videoReader: SocketReader | null = null
  private controlSocket: Socket | null = null
  private forwardedPort: number | null = null
  private remotePID: number | null = null
  private configPayload: Uint8Array | null = null
  private videoSize: VideoSize | null = null
  private controlTail: Promise<void> = Promise.resolve()
  private readLoop: Promise<void> | null = null
  private cleanupPromise: Promise<void> | null = null
  private started = false
  private stopped = false
  private terminatedNotified = false

  private get jarPath(): string {
    return remoteJarPath(this.scid)
  }

  private get pidPath(): string {
    return remotePidPath(this.scid)
  }

  private get abstractSocket(): string {
    return socketName(this.scid)
  }

  constructor(options: MirrorSessionOptions) {
    this.serial = options.serial
    this.controlEnabled = options.control
    this.adb = options.adb
    this.serverPath = resolveScrcpyServerPath(options.serverPath)
    this.maxSize = options.maxSize ?? 1920
    this.maxFPS = options.maxFPS ?? 60
    this.bitRate = options.bitRate ?? 8_000_000
    this.onVideoPacket = options.onVideoPacket
    this.onSessionSize = options.onSessionSize
    this.onState = options.onState
    this.onLog = options.onLog
    this.onTerminated = options.onTerminated
    this.scid = randomInt(1, 0x80000000)
  }

  getCache(): MirrorCache {
    return {
      videoSize: this.videoSize,
      configPayload: this.configPayload,
      gopPackets: [],
      controlEnabled: this.controlEnabled,
      serial: this.serial
    }
  }

  async start(): Promise<void> {
    if (this.started) {
      throw new MirrorSessionError('socket', '投屏会话已经开始')
    }
    this.started = true
    if (!this.serverPath) {
      throw new MirrorSessionError(
        'serverMissing',
        '应用内缺少 scrcpy-server。请重新构建应用。'
      )
    }

    let video: ConnectedSocket | null = null
    let control: Socket | null = null
    try {
      await this.runAdb(
        ['push', this.serverPath, this.jarPath],
        30_000
      )
      if (this.stopped) throw new Error('投屏会话已停止')

      const forward = await this.runAdb(
        [
          'forward',
          'tcp:0',
          `localabstract:${this.abstractSocket}`
        ],
        10_000
      )
      if (this.stopped) throw new Error('投屏会话已停止')
      const portText = forward.trim()
      const port = Number(portText)
      if (!Number.isInteger(port) || port < 1 || port > 65_535) {
        throw new MirrorSessionError(
          'invalidForwardPort',
          `转发端口无效\n${portText}`
        )
      }
      this.forwardedPort = port

      await this.launchServer()
      video = await this.connectVideo(port)
      control = this.controlEnabled
        ? await this.connectControl(port)
        : null
      const size = await this.readHandshake(video.reader)
      if (this.stopped) throw new Error('投屏会话已停止')

      this.videoSocket = video.socket
      this.videoReader = video.reader
      this.controlSocket = control
      video = null
      control = null

      if (this.controlSocket) {
        this.controlSocket.on('error', (error) => {
          if (!this.stopped) {
            this.onLog?.(`控制通道\n${error.message}`)
          }
        })
      }
      this.installVideoSize(size)
      this.readLoop = this.runReadLoop()
      void this.readLoop
    } catch (error) {
      video?.reader.abort(new Error('投屏会话启动失败'))
      video?.socket.destroy()
      control?.destroy()
      await this.stop()
      throw error
    }
  }

  sendControl(data: Uint8Array): boolean {
    const socket = this.controlSocket
    if (
      !this.controlEnabled ||
      this.stopped ||
      !socket ||
      socket.destroyed ||
      !socket.writable
    ) {
      return false
    }

    const copy = Uint8Array.from(data)
    this.controlTail = this.controlTail
      .then(async () => {
        if (this.stopped || socket.destroyed || !socket.writable) {
          throw new Error('控制通道已关闭')
        }
        await writeAll(socket, Buffer.from(copy))
      })
      .catch((error) => {
        if (!this.stopped) {
          this.onLog?.(`控制写入失败\n${errorText(error)}`)
        }
      })
    return true
  }

  async stop(): Promise<void> {
    if (this.cleanupPromise) return await this.cleanupPromise
    this.cleanupPromise = this.cleanup()
    return await this.cleanupPromise
  }

  private async cleanup(): Promise<void> {
    this.stopped = true

    const videoReader = this.videoReader
    const videoSocket = this.videoSocket
    const controlSocket = this.controlSocket
    this.videoReader = null
    this.videoSocket = null
    this.controlSocket = null

    videoReader?.abort(
      new MirrorSessionError('socket', '投屏会话已停止')
    )
    videoSocket?.destroy()
    controlSocket?.destroy()

    if (this.readLoop) {
      await Promise.race([
        this.readLoop.catch(() => undefined),
        delay(500)
      ])
    }

    const child = this.serverProcess
    this.serverProcess = null
    if (child && child.exitCode === null && !child.killed) {
      child.kill()
      await waitForExit(child, 1_500)
      if (child.exitCode === null) child.kill('SIGKILL')
    }

    const pid = this.remotePID
    const port = this.forwardedPort
    this.remotePID = null
    this.forwardedPort = null

    const operations: Array<Promise<unknown>> = []
    if (pid !== null) {
      operations.push(
        this.runAdb(['shell', 'kill', String(pid)], CLEANUP_TIMEOUT_MS)
      )
    }
    if (port !== null) {
      operations.push(
        this.adb.run(
          ['forward', '--remove', `tcp:${port}`],
          CLEANUP_TIMEOUT_MS
        )
      )
    }
    operations.push(
      this.runAdb(
        ['shell', 'rm', '-f', this.jarPath, this.pidPath],
        CLEANUP_TIMEOUT_MS
      )
    )
    await Promise.allSettled(operations)
  }

  private async launchServer(): Promise<void> {
    const binary = this.adb.binaryPath
    if (!binary) {
      throw new MirrorSessionError(
        'commandFailed',
        '未找到 ADB，无法启动投屏'
      )
    }

    const args = serverArguments(
      this.scid,
      this.controlEnabled,
      this.maxSize,
      this.maxFPS,
      this.bitRate
    )
    const shellCommand = [
      `echo $$ > ${this.pidPath};`,
      'echo TXZ_SCRCPY_PID=$$;',
      `CLASSPATH=${this.jarPath} exec app_process /`,
      'com.genymobile.scrcpy.Server',
      SCRCPY_SERVER_VERSION,
      args.join(' ')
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

    attachLineReader(child.stdout, (line) => {
      const pidPrefix = 'TXZ_SCRCPY_PID='
      if (line.startsWith(pidPrefix)) {
        const pid = Number(line.slice(pidPrefix.length).trim())
        if (Number.isInteger(pid) && pid > 0) this.remotePID = pid
        return
      }
      this.onLog?.(line)
    })
    attachLineReader(child.stderr, (line) => {
      this.onLog?.(line)
    })
    child.on('error', (error) => {
      if (!this.stopped) {
        this.notifyTerminated(`设备端投屏服务启动失败\n${error.message}`)
      }
    })
    child.on('exit', (code) => {
      if (this.stopped || this.terminatedNotified) return
      this.notifyTerminated(
        code === 0
          ? '设备端投屏服务已结束'
          : `设备端投屏服务退出（${code ?? '未知'}）`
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

  private async connectVideo(port: number): Promise<ConnectedSocket> {
    const deadline = Date.now() + VIDEO_CONNECT_DEADLINE_MS
    let lastDetail = '没有收到设备端响应'

    while (Date.now() < deadline) {
      if (this.stopped) throw new Error('投屏会话已停止')
      let connected: ConnectedSocket | null = null
      try {
        connected = await connectTcp(port, 1_500)
        const dummy = await connected.reader.readExactly(1, 1_200)
        if (dummy[0] !== 0) {
          throw new MirrorSessionError('socket', '设备端握手字节无效')
        }
        return connected
      } catch (error) {
        lastDetail = errorText(error)
        connected?.reader.abort(new Error('视频连接重试'))
        connected?.socket.destroy()
        await delay(VIDEO_CONNECT_RETRY_MS)
      }
    }
    throw new MirrorSessionError(
      'timeout',
      `等待设备端视频连接；${lastDetail}`
    )
  }

  private async connectControl(port: number): Promise<Socket> {
    const deadline = Date.now() + CONTROL_CONNECT_DEADLINE_MS
    while (Date.now() < deadline) {
      if (this.stopped) throw new Error('投屏会话已停止')
      try {
        const connected = await connectTcp(port, 1_200)
        connected.socket.setNoDelay(true)
        return connected.socket
      } catch {
        await delay(CONTROL_CONNECT_RETRY_MS)
      }
    }
    throw new MirrorSessionError('timeout', '等待设备端控制通道')
  }

  private async readHandshake(reader: SocketReader): Promise<VideoSize> {
    const deviceNameBytes = await reader.readExactly(64, 5_000)
    const deviceName = deviceNameBytes
      .toString('utf8')
      .replace(/\0+$/g, '')
      .trim()
    if (deviceName) {
      this.onState?.(`正在连接 ${deviceName}…`)
    }

    const codecBytes = await reader.readExactly(4, 5_000)
    const codec = codecBytes.readUInt32BE(0)
    if (codec !== 0x68323634) {
      throw new MirrorSessionError(
        'unsupportedCodec',
        `设备返回了不支持的视频编码 0x${codec.toString(16).padStart(8, '0')}`
      )
    }

    const headerBytes = await reader.readExactly(12, 10_000)
    const header = parsePacketHeader(headerBytes)
    if (!header?.isSession || header.width <= 0 || header.height <= 0) {
      throw new MirrorSessionError(
        'invalidHandshake',
        '没有收到视频尺寸'
      )
    }
    return { width: header.width, height: header.height }
  }

  private installVideoSize(size: VideoSize): void {
    this.videoSize = size
    this.onSessionSize?.(size)
  }

  private async runReadLoop(): Promise<void> {
    const reader = this.videoReader
    if (!reader) return

    try {
      while (!this.stopped) {
        const headerBytes = await reader.readExactly(12)
        const header = parsePacketHeader(headerBytes)
        if (!header) {
          throw new MirrorSessionError(
            'invalidHandshake',
            '视频包头无效'
          )
        }

        if (header.isSession) {
          if (header.width <= 0 || header.height <= 0) {
            throw new MirrorSessionError(
              'invalidHandshake',
              '视频尺寸无效'
            )
          }
          this.installVideoSize({
            width: header.width,
            height: header.height
          })
          continue
        }

        if (
          header.payloadLength <= 0 ||
          header.payloadLength > MAX_PACKET_BYTES
        ) {
          throw new MirrorSessionError(
            'invalidHandshake',
            header.payloadLength > MAX_PACKET_BYTES
              ? '视频包过大'
              : '视频包长度无效'
          )
        }

        const payload = await reader.readExactly(
          header.payloadLength,
          30_000
        )
        if (header.isConfig) {
          this.configPayload = Uint8Array.from(payload)
        }
        try {
          this.onVideoPacket?.(
            Uint8Array.from(payload),
            header.isConfig,
            header.isKeyFrame,
            header.presentationTime
          )
        } catch (error) {
          this.onLog?.(`视频包回调失败\n${errorText(error)}`)
        }
      }
    } catch (error) {
      if (!this.stopped) {
        this.notifyTerminated(errorText(error))
      }
    }
  }

  private notifyTerminated(message: string): void {
    if (this.terminatedNotified || this.stopped) return
    this.terminatedNotified = true
    this.onTerminated?.(message)
  }

  private async runAdb(
    args: string[],
    timeoutMs: number
  ): Promise<string> {
    const fullArgs = ['-s', this.serial, ...args]
    const output = await this.adb.run(fullArgs, timeoutMs)
    if (!output.isSuccess || adbOutputIndicatesFailure(output.combined)) {
      throw new MirrorSessionError(
        'commandFailed',
        `投屏命令执行失败\n${this.adb.display(fullArgs)}\n${
          output.combined || `adb exit ${output.exitCode}`
        }`
      )
    }
    return output.stdoutText
  }
}

async function connectTcp(
  port: number,
  timeoutMs: number
): Promise<ConnectedSocket> {
  return await new Promise<ConnectedSocket>((resolve, reject) => {
    const socket = createConnection({
      host: '127.0.0.1',
      port
    })
    const reader = new SocketReader(socket)
    let settled = false

    const finish = (
      error: Error | null,
      value?: ConnectedSocket
    ): void => {
      if (settled) return
      settled = true
      clearTimeout(timer)
      socket.off('connect', onConnect)
      socket.off('error', onError)
      socket.off('close', onClose)
      if (error) {
        reader.abort(error)
        socket.destroy()
        reject(error)
      } else if (value) {
        resolve(value)
      }
    }

    const onConnect = (): void => {
      socket.setNoDelay(true)
      finish(null, { socket, reader })
    }
    const onError = (error: Error): void => {
      finish(
        new MirrorSessionError(
          'socket',
          `连接 127.0.0.1:${port} 失败\n${error.message}`
        )
      )
    }
    const onClose = (): void => {
      finish(
        new MirrorSessionError(
          'socket',
          `连接 127.0.0.1:${port} 时设备关闭了端口`
        )
      )
    }
    const timer = setTimeout(() => {
      finish(
        new MirrorSessionError(
          'timeout',
          `连接 127.0.0.1:${port} 超时`
        )
      )
    }, timeoutMs)
    socket.once('connect', onConnect)
    socket.once('error', onError)
    socket.once('close', onClose)
  })
}

async function writeAll(socket: Socket, data: Buffer): Promise<void> {
  await new Promise<void>((resolve, reject) => {
    socket.write(data, (error) => {
      if (error) reject(error)
      else resolve()
    })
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
