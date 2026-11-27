import type { Socket } from 'node:net'

export const PCM_SAMPLE_RATE = 48_000
export const PCM_CHANNELS = 1
export const PCM_FRAME_SAMPLES = 960
export const PCM_FRAME_BYTES = PCM_FRAME_SAMPLES * 2
export const PCM_FRAME_INTERVAL_MS = 20
export const PCM_MAX_QUEUED_SAMPLES = PCM_SAMPLE_RATE * 20

export interface PcmStreamerOptions {
  onFailure?: (detail: string) => void
  onFrames?: (totalFrames: number) => void
}

export class PcmStreamer {
  onFailure?: (detail: string) => void

  private readonly socket: Socket
  private readonly onFrames?: (totalFrames: number) => void
  private timer: NodeJS.Timeout | null = null
  private pending = new Int16Array(0)
  private readIndex = 0
  private started = false
  private stopped = false
  private failed = false
  private totalFrames = 0

  private readonly handleSocketError = (error: Error): void => {
    this.fail(
      `向设备写入 PCM 失败（adb forward 可能已断开）\n${error.message}`
    )
  }

  private readonly handleSocketClose = (): void => {
    this.fail('向设备写入 PCM 失败（adb forward 已关闭）')
  }

  constructor(socket: Socket, options: PcmStreamerOptions = {}) {
    this.socket = socket
    this.onFailure = options.onFailure
    this.onFrames = options.onFrames
    socket.on('error', this.handleSocketError)
    socket.on('close', this.handleSocketClose)
  }

  start(): void {
    if (this.started || this.stopped || this.failed) return
    this.started = true
    this.tick()
    if (!this.stopped && !this.failed) {
      this.timer = setInterval(
        () => this.tick(),
        PCM_FRAME_INTERVAL_MS
      )
    }
  }

  enqueue(samples: Int16Array | readonly number[]): void {
    if (samples.length === 0 || this.stopped) return
    let incoming =
      samples instanceof Int16Array
        ? samples
        : Int16Array.from(samples)
    let existing = this.pending.subarray(this.readIndex)
    let total = existing.length + incoming.length
    if (total > PCM_MAX_QUEUED_SAMPLES) {
      const drop = total - PCM_MAX_QUEUED_SAMPLES
      if (drop < existing.length) {
        existing = existing.subarray(drop)
      } else {
        incoming = incoming.subarray(drop - existing.length)
        existing = new Int16Array(0)
      }
      total = existing.length + incoming.length
    }

    const merged = new Int16Array(total)
    merged.set(existing, 0)
    merged.set(incoming, existing.length)
    this.pending = merged
    this.readIndex = 0
  }

  clear(): void {
    this.pending = new Int16Array(0)
    this.readIndex = 0
  }

  stop(): void {
    if (this.stopped) return
    this.stopped = true
    this.clearTimer()
    this.socket.off('error', this.handleSocketError)
    this.socket.off('close', this.handleSocketClose)
  }

  private tick(): void {
    if (this.stopped || this.failed) return
    if (
      this.socket.destroyed ||
      !this.socket.writable
    ) {
      this.fail('向设备写入 PCM 失败（socket 已关闭）')
      return
    }

    const frame = Buffer.alloc(PCM_FRAME_BYTES)
    const available = Math.max(
      0,
      this.pending.length - this.readIndex
    )
    const take = Math.min(PCM_FRAME_SAMPLES, available)
    let offset = 0
    for (let index = 0; index < take; index += 1) {
      frame.writeInt16LE(
        this.pending[this.readIndex + index],
        offset
      )
      offset += 2
    }
    this.readIndex += take

    if (
      this.readIndex > 96_000 &&
      this.readIndex > this.pending.length / 2
    ) {
      this.pending = this.pending.slice(this.readIndex)
      this.readIndex = 0
    }

    try {
      this.socket.write(frame, (error) => {
        if (error) {
          this.fail(
            `向设备写入 PCM 失败（adb forward 可能已断开）\n${error.message}`
          )
        }
      })
    } catch (error) {
      this.fail(
        `向设备写入 PCM 失败（adb forward 可能已断开）\n${errorText(
          error
        )}`
      )
      return
    }

    this.totalFrames += 1
    if (this.totalFrames % 50 === 0) {
      this.onFrames?.(this.totalFrames)
    }
  }

  private fail(detail: string): void {
    if (this.stopped || this.failed) return
    this.stopped = true
    this.failed = true
    this.clearTimer()
    this.socket.off('error', this.handleSocketError)
    this.socket.off('close', this.handleSocketClose)
    const callback = this.onFailure
    this.onFailure = undefined
    callback?.(detail)
  }

  private clearTimer(): void {
    if (!this.timer) return
    clearInterval(this.timer)
    this.timer = null
  }
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
