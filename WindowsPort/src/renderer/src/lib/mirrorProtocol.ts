import type { VideoSize } from '../../../shared/domain'

const textEncoder = new TextEncoder()

function writeU16(view: DataView, offset: number, value: number): void {
  view.setUint16(offset, value & 0xffff, false)
}

function writeI16(view: DataView, offset: number, value: number): void {
  view.setInt16(offset, value, false)
}

function writeI32(view: DataView, offset: number, value: number): void {
  view.setInt32(offset, value | 0, false)
}

function writeU32(view: DataView, offset: number, value: number): void {
  view.setUint32(offset, value >>> 0, false)
}

function writeU64(view: DataView, offset: number, value: bigint): void {
  view.setBigUint64(offset, value, false)
}

export function buildTouchMessage(
  action: 'down' | 'up' | 'move',
  x: number,
  y: number,
  size: VideoSize
): Uint8Array {
  const data = new Uint8Array(32)
  const view = new DataView(data.buffer)
  data[0] = 2
  data[1] = action === 'down' ? 0 : action === 'up' ? 1 : 2
  writeU64(view, 2, 1n)
  writeI32(view, 10, Math.round(x))
  writeI32(view, 14, Math.round(y))
  writeU16(view, 18, Math.round(size.width))
  writeU16(view, 20, Math.round(size.height))
  writeU16(view, 22, action === 'up' ? 0 : 0xffff)
  writeI32(view, 24, 1)
  writeI32(view, 28, action === 'up' ? 0 : 1)
  return data
}

export function buildScrollMessage(
  x: number,
  y: number,
  size: VideoSize,
  horizontal: number,
  vertical: number
): Uint8Array {
  const data = new Uint8Array(21)
  const view = new DataView(data.buffer)
  data[0] = 3
  writeI32(view, 1, Math.round(x))
  writeI32(view, 5, Math.round(y))
  writeU16(view, 9, Math.round(size.width))
  writeU16(view, 11, Math.round(size.height))
  const fixed = (value: number): number =>
    Math.round(Math.max(-16, Math.min(16, value)) * 2048)
  writeI16(view, 13, fixed(horizontal))
  writeI16(view, 15, fixed(vertical))
  writeI32(view, 17, 0)
  return data
}

export function buildKeycodeMessage(
  action: 'down' | 'up',
  keycode: number
): Uint8Array {
  const data = new Uint8Array(14)
  const view = new DataView(data.buffer)
  data[0] = 0
  data[1] = action === 'down' ? 0 : 1
  writeI32(view, 2, keycode)
  writeI32(view, 6, 0)
  writeI32(view, 10, 0)
  return data
}

export function buildBackMessage(action: 'down' | 'up'): Uint8Array {
  return new Uint8Array([4, action === 'down' ? 0 : 1])
}

export function buildTextMessages(text: string): Uint8Array[] {
  const bytes = textEncoder.encode(text)
  const messages: Uint8Array[] = []
  let offset = 0

  while (offset < bytes.length) {
    let end = Math.min(offset + 300, bytes.length)
    while (end > offset) {
      try {
        new TextDecoder('utf-8', { fatal: true }).decode(bytes.subarray(offset, end))
        break
      } catch {
        end -= 1
      }
    }
    if (end <= offset) break
    const chunk = bytes.subarray(offset, end)
    const data = new Uint8Array(5 + chunk.length)
    const view = new DataView(data.buffer)
    data[0] = 1
    writeU32(view, 1, chunk.length)
    data.set(chunk, 5)
    messages.push(data)
    offset = end
  }

  return messages
}

export function videoRect(
  viewSize: { width: number; height: number },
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

export function devicePoint(
  point: { x: number; y: number },
  viewSize: { width: number; height: number },
  videoSize: VideoSize,
  clamp = false
): { x: number; y: number } | null {
  const rect = videoRect(viewSize, videoSize)
  if (!rect) return null
  const inside =
    point.x >= rect.x &&
    point.x <= rect.x + rect.width &&
    point.y >= rect.y &&
    point.y <= rect.y + rect.height
  if (!inside && !clamp) return null
  const x = Math.max(rect.x, Math.min(point.x, rect.x + rect.width))
  const y = Math.max(rect.y, Math.min(point.y, rect.y + rect.height))
  return {
    x: Math.min(videoSize.width - 1, ((x - rect.x) / rect.width) * videoSize.width),
    y: Math.min(videoSize.height - 1, ((y - rect.y) / rect.height) * videoSize.height)
  }
}

export const windowsKeycodes: Record<string, number> = {
  Tab: 61,
  Enter: 66,
  NumpadEnter: 66,
  Backspace: 67,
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

export interface AvcConfig {
  codec: string
  description: Uint8Array
}

function annexBStart(bytes: Uint8Array, index: number): number {
  if (
    index + 3 < bytes.length &&
    bytes[index] === 0 &&
    bytes[index + 1] === 0 &&
    bytes[index + 2] === 0 &&
    bytes[index + 3] === 1
  ) {
    return 4
  }
  if (
    index + 2 < bytes.length &&
    bytes[index] === 0 &&
    bytes[index + 1] === 0 &&
    bytes[index + 2] === 1
  ) {
    return 3
  }
  return 0
}

function splitAnnexB(bytes: Uint8Array): Uint8Array[] {
  const starts: Array<{ offset: number; length: number }> = []
  for (let index = 0; index < bytes.length; index += 1) {
    const length = annexBStart(bytes, index)
    if (!length) continue
    starts.push({ offset: index, length })
    index += length - 1
  }
  if (starts.length === 0) return []

  const nals: Uint8Array[] = []
  for (let index = 0; index < starts.length; index += 1) {
    const start = starts[index].offset + starts[index].length
    const end =
      index + 1 < starts.length ? starts[index + 1].offset : bytes.length
    if (end > start) nals.push(bytes.subarray(start, end))
  }
  return nals.filter((nal) => nal.length > 0)
}

function splitLengthPrefixed(bytes: Uint8Array): Uint8Array[] {
  if (bytes.length < 4) return []
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength)
  const nals: Uint8Array[] = []
  let offset = 0
  while (offset + 4 <= bytes.length) {
    const length = view.getUint32(offset, false)
    offset += 4
    if (length <= 0 || offset + length > bytes.length) return []
    nals.push(bytes.subarray(offset, offset + length))
    offset += length
  }
  return offset === bytes.length ? nals : []
}

function splitNals(bytes: Uint8Array): Uint8Array[] {
  const annexB = splitAnnexB(bytes)
  if (annexB.length > 0) return annexB
  const lengthPrefixed = splitLengthPrefixed(bytes)
  if (lengthPrefixed.length > 0) return lengthPrefixed
  return bytes.length > 0 ? [bytes] : []
}

function codecFromSps(sps: Uint8Array): string {
  if (sps.length >= 4) {
    const profile = sps[1].toString(16).padStart(2, '0')
    const compatibility = sps[2].toString(16).padStart(2, '0')
    const level = sps[3].toString(16).padStart(2, '0')
    return `avc1.${profile}${compatibility}${level}`
  }
  return 'avc1.42E01E'
}

export function makeAvcConfig(payload: Uint8Array): AvcConfig | null {
  if (
    payload.length >= 8 &&
    payload[0] === 1 &&
    (payload[5] & 0x1f) === 1
  ) {
    const view = new DataView(payload.buffer, payload.byteOffset, payload.byteLength)
    const spsLength = view.getUint16(6, false)
    if (spsLength >= 4 && 8 + spsLength <= payload.length) {
      const sps = payload.subarray(8, 8 + spsLength)
      return {
        description: payload.slice(),
        codec: codecFromSps(sps)
      }
    }
  }

  const nals = splitNals(payload)
  const sps = nals.find((nal) => (nal[0] & 0x1f) === 7)
  const pps = nals.find((nal) => (nal[0] & 0x1f) === 8)
  if (!sps || !pps || sps.length < 4 || pps.length < 2) return null

  const description = new Uint8Array(11 + sps.length + pps.length)
  let offset = 0
  description[offset++] = 1
  description[offset++] = sps[1]
  description[offset++] = sps[2]
  description[offset++] = sps[3]
  description[offset++] = 0xff
  description[offset++] = 0xe1
  description[offset++] = (sps.length >> 8) & 0xff
  description[offset++] = sps.length & 0xff
  description.set(sps, offset)
  offset += sps.length
  description[offset++] = 1
  description[offset++] = (pps.length >> 8) & 0xff
  description[offset++] = pps.length & 0xff
  description.set(pps, offset)

  return {
    description,
    codec: codecFromSps(sps)
  }
}

export function annexBToAvcc(payload: Uint8Array): Uint8Array {
  const nals = splitAnnexB(payload)
  if (nals.length === 0) {
    const lengthPrefixed = splitLengthPrefixed(payload)
    if (lengthPrefixed.length > 0) return payload
    if (payload.length === 0) return payload
    const fallback = new Uint8Array(4 + payload.length)
    new DataView(fallback.buffer).setUint32(0, payload.length, false)
    fallback.set(payload, 4)
    return fallback
  }

  const total = nals.reduce((sum, nal) => sum + 4 + nal.length, 0)
  const output = new Uint8Array(total)
  const view = new DataView(output.buffer)
  let offset = 0
  for (const nal of nals) {
    view.setUint32(offset, nal.length, false)
    offset += 4
    output.set(nal, offset)
    offset += nal.length
  }
  return output
}

