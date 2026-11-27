import type { RemoteKeyId } from './commands'

export const SCRCPY_SERVER_VERSION = '5.0.1'
export const SCRCPY_H264_CODEC_ID = 0x68323634
export const serverVersion = SCRCPY_SERVER_VERSION
export const h264CodecID = SCRCPY_H264_CODEC_ID

const PACKET_FLAG_SESSION = 1n << 63n
const PACKET_FLAG_CONFIG = 1n << 62n
const PACKET_FLAG_KEY_FRAME = 1n << 61n
const PACKET_PTS_MASK = PACKET_FLAG_KEY_FRAME - 1n

export interface VideoSize {
  width: number
  height: number
}

export interface ScrcpyPacketHeader {
  isSession: boolean
  isConfig: boolean
  isKeyFrame: boolean
  presentationTime: number
  payloadLength: number
  width: number
  height: number
}

export type TouchAction = 'down' | 'up' | 'move' | 0 | 1 | 2
export type KeyAction = 'down' | 'up' | 0 | 1

export function socketName(scid: number): string {
  return `scrcpy_${(scid >>> 0).toString(16).padStart(8, '0')}`
}

export function remoteJarPath(scid: number): string {
  return `/data/local/tmp/txz-scrcpy-${(scid >>> 0).toString(16).padStart(8, '0')}.jar`
}

export function remotePidPath(scid: number): string {
  return `/data/local/tmp/txz-scrcpy-${(scid >>> 0).toString(16).padStart(8, '0')}.pid`
}

export const remotePIDPath = remotePidPath

export function serverArguments(
  scid: number,
  control: boolean,
  maxSize = 1920,
  maxFPS = 60,
  bitRate = 8_000_000
): string[] {
  const size = Math.max(240, Math.trunc(maxSize))
  const fps = Math.max(1, Math.trunc(maxFPS))
  const rate = Math.max(1, Math.trunc(bitRate))
  return [
    `scid=${(scid >>> 0).toString(16).padStart(8, '0')}`,
    'log_level=warn',
    'tunnel_forward=true',
    'video=true',
    'audio=false',
    `control=${control ? 'true' : 'false'}`,
    'video_codec=h264',
    `max_size=${size}`,
    `max_fps=${fps}`,
    `video_bit_rate=${rate}`,
    'cleanup=true',
    'power_on=false',
    'clipboard_autosync=false'
  ]
}

export function serverArgumentString(
  scid: number,
  control: boolean,
  maxSize = 1920,
  maxFPS = 60,
  bitRate = 8_000_000
): string {
  return serverArguments(scid, control, maxSize, maxFPS, bitRate).join(' ')
}

function asUint8(data: Uint8Array | ArrayBuffer): Uint8Array {
  return data instanceof Uint8Array ? data : new Uint8Array(data)
}

function readUInt32BE(view: DataView, offset: number): number {
  return view.getUint32(offset, false)
}

function readUInt64BE(view: DataView, offset: number): bigint {
  return view.getBigUint64(offset, false)
}

export function parsePacketHeader(
  data: Uint8Array | ArrayBuffer
): ScrcpyPacketHeader | null {
  const bytes = asUint8(data)
  if (bytes.byteLength < 12) return null
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength)

  if ((bytes[0] & 0x80) !== 0) {
    const width = readUInt32BE(view, 4)
    const height = readUInt32BE(view, 8)
    if (width <= 0 || height <= 0) return null
    return {
      isSession: true,
      isConfig: false,
      isKeyFrame: false,
      presentationTime: 0,
      payloadLength: 0,
      width,
      height
    }
  }

  const flagsAndTime = readUInt64BE(view, 0)
  const payloadLength = readUInt32BE(view, 8)
  if (payloadLength <= 0) return null
  return {
    isSession: false,
    isConfig: (flagsAndTime & PACKET_FLAG_CONFIG) !== 0n,
    isKeyFrame: (flagsAndTime & PACKET_FLAG_KEY_FRAME) !== 0n,
    presentationTime: Number(flagsAndTime & PACKET_PTS_MASK),
    payloadLength,
    width: 0,
    height: 0
  }
}

export function nalUnits(data: Uint8Array | ArrayBuffer): Uint8Array[] {
  const bytes = asUint8(data)
  const units: Uint8Array[] = []
  let cursor = 0

  const startCodeLength = (index: number): number => {
    if (index + 3 > bytes.length) return 0
    if (
      index + 4 <= bytes.length &&
      bytes[index] === 0 &&
      bytes[index + 1] === 0 &&
      bytes[index + 2] === 0 &&
      bytes[index + 3] === 1
    ) {
      return 4
    }
    if (bytes[index] === 0 && bytes[index + 1] === 0 && bytes[index + 2] === 1) {
      return 3
    }
    return 0
  }

  while (cursor < bytes.length) {
    let codeLength = 0
    while (cursor < bytes.length && (codeLength = startCodeLength(cursor)) === 0) {
      cursor += 1
    }
    if (cursor >= bytes.length) break
    const start = cursor + codeLength
    let next = start
    while (next < bytes.length && startCodeLength(next) === 0) next += 1
    let end = next
    while (end > start && bytes[end - 1] === 0) end -= 1
    if (end > start) units.push(bytes.slice(start, end))
    cursor = next
  }

  return units
}

export function lengthPrefixed(units: Uint8Array[]): Uint8Array {
  const total = units.reduce((sum, unit) => sum + 4 + unit.byteLength, 0)
  const output = new Uint8Array(total)
  const view = new DataView(output.buffer)
  let offset = 0
  for (const unit of units) {
    view.setUint32(offset, unit.byteLength, false)
    offset += 4
    output.set(unit, offset)
    offset += unit.byteLength
  }
  return output
}

export function h264ParameterSets(
  payload: Uint8Array | ArrayBuffer
): { sps: Uint8Array; pps: Uint8Array } | null {
  let sps: Uint8Array | null = null
  let pps: Uint8Array | null = null
  for (const unit of nalUnits(payload)) {
    const type = (unit[0] ?? 0) & 0x1f
    if (type === 7) sps = unit
    if (type === 8) pps = unit
  }
  return sps && pps ? { sps, pps } : null
}

function clampInt(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, Math.trunc(value)))
}

function writeUInt16BE(view: DataView, offset: number, value: number): void {
  view.setUint16(offset, value & 0xffff, false)
}

function writeInt16BE(view: DataView, offset: number, value: number): void {
  view.setInt16(offset, clampInt(value, -32768, 32767), false)
}

function writeInt32BE(view: DataView, offset: number, value: number): void {
  view.setInt32(offset, clampInt(value, -2147483648, 2147483647), false)
}

function writeUInt32BE(view: DataView, offset: number, value: number): void {
  view.setUint32(offset, value >>> 0, false)
}

export function touchMessage(input: {
  action: TouchAction
  pointerID: bigint | number | string
  x: number
  y: number
  videoWidth: number
  videoHeight: number
}): Uint8Array {
  const action = input.action === 0 || input.action === 'down'
    ? 0
    : input.action === 1 || input.action === 'up'
      ? 1
      : 2
  const data = new Uint8Array(32)
  const view = new DataView(data.buffer)
  view.setUint8(0, 2)
  view.setUint8(1, action)
  view.setBigUint64(2, BigInt(input.pointerID), false)
  writeInt32BE(view, 10, input.x)
  writeInt32BE(view, 14, input.y)
  writeUInt16BE(view, 18, input.videoWidth)
  writeUInt16BE(view, 20, input.videoHeight)
  writeUInt16BE(view, 22, action === 1 ? 0 : 0xffff)
  writeInt32BE(view, 24, 1)
  writeInt32BE(view, 28, action === 1 ? 0 : 1)
  return data
}

function fixedPointScroll(value: number): number {
  const clamped = Math.min(16, Math.max(-16, value))
  return Math.trunc(Math.round(clamped * 2048))
}

export function scrollMessage(input: {
  x: number
  y: number
  videoWidth: number
  videoHeight: number
  horizontal: number
  vertical: number
}): Uint8Array {
  const data = new Uint8Array(21)
  const view = new DataView(data.buffer)
  view.setUint8(0, 3)
  writeInt32BE(view, 1, input.x)
  writeInt32BE(view, 5, input.y)
  writeUInt16BE(view, 9, input.videoWidth)
  writeUInt16BE(view, 11, input.videoHeight)
  writeInt16BE(view, 13, fixedPointScroll(input.horizontal))
  writeInt16BE(view, 15, fixedPointScroll(input.vertical))
  writeInt32BE(view, 17, 0)
  return data
}

export function keycodeMessage(input: {
  action: KeyAction
  keycode: number
  repeatCount?: number
  metaState?: number
}): Uint8Array {
  const action = input.action === 1 || input.action === 'up' ? 1 : 0
  const data = new Uint8Array(14)
  const view = new DataView(data.buffer)
  view.setUint8(0, 0)
  view.setUint8(1, action)
  writeInt32BE(view, 2, input.keycode)
  writeInt32BE(view, 6, input.repeatCount ?? 0)
  writeInt32BE(view, 10, input.metaState ?? 0)
  return data
}

export function textMessage(text: string): Uint8Array {
  const encoder = new TextEncoder()
  let bytes = encoder.encode(text)
  if (bytes.byteLength > 300) {
    bytes = bytes.slice(0, 300)
    while (bytes.byteLength > 0) {
      try {
        new TextDecoder('utf-8', { fatal: true }).decode(bytes)
        break
      } catch {
        bytes = bytes.slice(0, -1)
      }
    }
  }

  const data = new Uint8Array(5 + bytes.byteLength)
  const view = new DataView(data.buffer)
  view.setUint8(0, 1)
  writeUInt32BE(view, 1, bytes.byteLength)
  data.set(bytes, 5)
  return data
}

export function backMessage(action: KeyAction): Uint8Array {
  return new Uint8Array([4, action === 1 || action === 'up' ? 1 : 0])
}

export const touch = touchMessage
export const scroll = scrollMessage
export const keycode = keycodeMessage
export const text = textMessage
export const back = backMessage

export function videoRect(
  viewSize: VideoSize,
  videoSize: VideoSize
): { x: number; y: number; width: number; height: number } | null {
  if (
    viewSize.width <= 0 ||
    viewSize.height <= 0 ||
    videoSize.width <= 0 ||
    videoSize.height <= 0
  ) {
    return null
  }
  const scale = Math.min(
    viewSize.width / videoSize.width,
    viewSize.height / videoSize.height
  )
  const width = videoSize.width * scale
  const height = videoSize.height * scale
  return {
    x: (viewSize.width - width) / 2,
    y: (viewSize.height - height) / 2,
    width,
    height
  }
}

export function devicePoint(input: {
  point: { x: number; y: number }
  viewSize: VideoSize
  videoSize: VideoSize
  clampingToVideo?: boolean
}): { x: number; y: number } | null {
  const rect = videoRect(input.viewSize, input.videoSize)
  if (!rect) return null
  const inside =
    input.point.x >= rect.x &&
    input.point.x <= rect.x + rect.width &&
    input.point.y >= rect.y &&
    input.point.y <= rect.y + rect.height
  if (!inside && !input.clampingToVideo) return null

  const x = Math.min(Math.max(input.point.x, rect.x), rect.x + rect.width)
  const y = Math.min(Math.max(input.point.y, rect.y), rect.y + rect.height)
  return {
    x: Math.min(
      Math.max(((x - rect.x) / rect.width) * input.videoSize.width, 0),
      input.videoSize.width - 1
    ),
    y: Math.min(
      Math.max(((y - rect.y) / rect.height) * input.videoSize.height, 0),
      input.videoSize.height - 1
    )
  }
}

export interface WebKeyboardInput {
  code?: string
  keyCode?: number
  key?: string
}

const WEB_KEYBOARD_CODE_MAP: Record<string, number> = {
  Backspace: 67,
  Tab: 61,
  Enter: 66,
  NumpadEnter: 66,
  Escape: 4,
  Delete: 112,
  ArrowUp: 19,
  ArrowDown: 20,
  ArrowLeft: 21,
  ArrowRight: 22,
  Home: 122,
  End: 123,
  PageUp: 92,
  PageDown: 93,
  Insert: 124,
  ContextMenu: 82,
  BrowserSearch: 84,
  Search: 84,
  AudioVolumeUp: 24,
  AudioVolumeDown: 25,
  MediaPlayPause: 85,
  MediaTrackPrevious: 88,
  MediaTrackNext: 87,
  MediaStop: 86,
  Power: 26,
  F1: 131,
  F2: 132,
  F3: 133,
  F4: 134,
  F5: 135,
  F6: 136,
  F7: 137,
  F8: 138,
  F9: 139,
  F10: 140,
  F11: 141,
  F12: 142
}

const WINDOWS_KEYCODE_MAP: Record<number, number> = {
  8: 67,
  9: 61,
  13: 66,
  27: 4,
  46: 112,
  33: 92,
  34: 93,
  35: 123,
  36: 122,
  45: 124,
  37: 21,
  38: 19,
  39: 22,
  40: 20,
  93: 82,
  112: 131,
  113: 132,
  114: 133,
  115: 134,
  116: 135,
  117: 136,
  118: 137,
  119: 138,
  120: 139,
  121: 140,
  122: 141,
  123: 142,
  174: 25,
  175: 24,
  176: 87,
  177: 88,
  178: 86,
  179: 85,
  170: 84
}

export function webKeyboardToAndroidKeycode(
  event: WebKeyboardInput
): number | null {
  if (event.code && WEB_KEYBOARD_CODE_MAP[event.code] !== undefined) {
    return WEB_KEYBOARD_CODE_MAP[event.code]
  }
  if (event.keyCode !== undefined && WINDOWS_KEYCODE_MAP[event.keyCode] !== undefined) {
    return WINDOWS_KEYCODE_MAP[event.keyCode]
  }
  return null
}

export const webEventToAndroidKeycode = webKeyboardToAndroidKeycode

const REMOTE_CODE_MAP: Record<string, RemoteKeyId> = {
  Escape: 'back',
  Home: 'home',
  Power: 'power',
  AudioVolumeUp: 'volumeUp',
  AudioVolumeDown: 'volumeDown',
  ContextMenu: 'menu',
  BrowserSearch: 'search',
  Search: 'search',
  ArrowUp: 'dpadUp',
  ArrowDown: 'dpadDown',
  ArrowLeft: 'dpadLeft',
  ArrowRight: 'dpadRight',
  Enter: 'dpadCenter',
  NumpadEnter: 'dpadCenter',
  MediaTrackPrevious: 'mediaPrevious',
  MediaPlayPause: 'mediaPlayPause',
  MediaTrackNext: 'mediaNext',
  MediaStop: 'mediaStop'
}

const REMOTE_KEYCODE_MAP: Record<number, RemoteKeyId> = {
  27: 'back',
  36: 'home',
  38: 'dpadUp',
  40: 'dpadDown',
  37: 'dpadLeft',
  39: 'dpadRight',
  13: 'dpadCenter',
  93: 'menu',
  170: 'search',
  174: 'volumeDown',
  175: 'volumeUp',
  176: 'mediaNext',
  177: 'mediaPrevious',
  178: 'mediaStop',
  179: 'mediaPlayPause'
}

export function webKeyboardToRemoteKey(
  event: WebKeyboardInput
): RemoteKeyId | null {
  if (event.code && REMOTE_CODE_MAP[event.code] !== undefined) {
    return REMOTE_CODE_MAP[event.code]
  }
  if (event.keyCode !== undefined && REMOTE_KEYCODE_MAP[event.keyCode] !== undefined) {
    return REMOTE_KEYCODE_MAP[event.keyCode]
  }
  return null
}

export const ScrcpyProtocol = {
  serverVersion: SCRCPY_SERVER_VERSION,
  h264CodecID: SCRCPY_H264_CODEC_ID,
  socketName,
  remoteJarPath,
  remotePIDPath: remotePidPath,
  serverArguments,
  serverArgumentString,
  parsePacketHeader,
  nalUnits,
  lengthPrefixed,
  h264ParameterSets
}

export const ScrcpyControl = {
  touch: touchMessage,
  scroll: scrollMessage,
  keycode: keycodeMessage,
  text: textMessage,
  back: backMessage
}

export const MirrorGeometry = {
  videoRect,
  devicePoint
}

export const MirrorKeyboard = {
  remoteKey: webKeyboardToRemoteKey,
  androidKeycode: webKeyboardToAndroidKeycode
}

