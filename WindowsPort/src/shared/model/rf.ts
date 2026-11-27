import { createHash } from 'node:crypto'

export const RF_HEADER_LENGTH = 30
export const RF_DEFAULT_USER_KEY = 'AHzVgmaqV'

export interface RFRecordMetadata {
  version: number
  crc: bigint
  recordDataSize: number
  totalSize: number
  recordTime: bigint
  hasRecordTime: boolean
  recordType: number
  sampleRate: number
  signalType: number
  result: Buffer
  uid: number
  filterNoiseType: number | null
}

export interface RFRecord {
  sourceName: string
  metadata: RFRecordMetadata
  payload: Buffer
}

export class RFRecordError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'RFRecordError'
  }
}

export function recordTypeText(recordType: number): string {
  switch (recordType) {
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

export function signalTypeText(signalType: number): string {
  switch (signalType) {
    case 0:
      return 'ZERO'
    case 1:
      return 'REFER'
    case 2:
      return 'AEC'
    case 3:
      return 'INNER'
    case 5:
      return 'RAW'
    default:
      return '未知'
  }
}

function readVarint(
  data: Buffer,
  cursor: { value: number }
): bigint | null {
  let result = 0n
  let shift = 0n
  while (cursor.value < data.length && shift < 64n) {
    const byte = BigInt(data[cursor.value])
    cursor.value += 1
    result |= (byte & 0x7fn) << shift
    if ((byte & 0x80n) === 0n) return result
    shift += 7n
  }
  return null
}

function parseMetadata(
  data: Buffer,
  version: number,
  crc: bigint,
  recordDataSize: number,
  totalSize: number
): RFRecordMetadata {
  let recordTime = 0n
  let hasRecordTime = false
  let recordType = 0
  let sampleRate = 16_000
  let signalType = 0
  let result: Buffer = Buffer.alloc(0)
  let uid = 0
  let filterNoiseType: number | null = null

  const cursor = { value: 0 }
  while (cursor.value < data.length) {
    const tag = readVarint(data, cursor)
    if (tag === null) throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')

    const fieldBig = tag >> 3n
    if (fieldBig > BigInt(Number.MAX_SAFE_INTEGER)) {
      throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
    }
    const field = Number(fieldBig)
    const wireType = Number(tag & 0x07n)

    switch (wireType) {
      case 0: {
        const value = readVarint(data, cursor)
        if (value === null) throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
        switch (field) {
          case 1:
            recordTime = value
            hasRecordTime = true
            break
          case 2:
            break
          case 3:
            recordType = Number(value)
            break
          case 4:
            sampleRate = Number(value)
            break
          case 5:
            signalType = Number(value)
            break
          case 7:
            uid = Number(value)
            break
          case 8:
            filterNoiseType = Number(value)
            break
          default:
            break
        }
        break
      }
      case 2: {
        const length = readVarint(data, cursor)
        if (
          length === null ||
          length > BigInt(data.length - cursor.value)
        ) {
          throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
        }
        const end = cursor.value + Number(length)
        if (field === 6) result = data.subarray(cursor.value, end)
        cursor.value = end
        break
      }
      case 1:
        if (data.length - cursor.value < 8) {
          throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
        }
        cursor.value += 8
        break
      case 5:
        if (data.length - cursor.value < 4) {
          throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
        }
        cursor.value += 4
        break
      default:
        throw new RFRecordError('RF 元数据不是有效的 protobuf 数据')
    }
  }

  return {
    version,
    crc,
    recordDataSize,
    totalSize,
    recordTime,
    hasRecordTime,
    recordType,
    sampleRate,
    signalType,
    result,
    uid,
    filterNoiseType
  }
}

export function parseRF(data: Buffer, sourceName = ''): RFRecord {
  if (data.length < RF_HEADER_LENGTH) {
    throw new RFRecordError('RF 文件不完整，长度不足 30 字节')
  }
  if (data[0] !== 0x52 || data[1] !== 0x46) {
    throw new RFRecordError('文件头缺少 RF 标记，无法识别录音')
  }

  const version = data.readInt32BE(2)
  const crc = data.readBigInt64BE(6)
  const recordDataSize = data.readUInt32BE(22)
  const totalSize = data.readUInt32BE(26)
  const payloadStart = RF_HEADER_LENGTH + recordDataSize
  if (payloadStart > data.length || totalSize < payloadStart) {
    throw new RFRecordError('RF 文件头中的长度字段无效')
  }

  const recordData = data.subarray(RF_HEADER_LENGTH, payloadStart)
  const metadata = parseMetadata(
    recordData,
    version,
    crc,
    recordDataSize,
    totalSize
  )
  const declaredLength = totalSize - payloadStart
  const payloadLength = Math.min(declaredLength, data.length - payloadStart)
  return {
    sourceName,
    metadata,
    payload: data.subarray(payloadStart, payloadStart + payloadLength)
  }
}

export function rfMd5Hex(value: string): string {
  return createHash('md5').update(value, 'utf8').digest('hex')
}

function u32(value: number): number {
  return value >>> 0
}

const DES_IP = [
  58, 50, 42, 34, 26, 18, 10, 2, 60, 52, 44, 36, 28, 20, 12, 4,
  62, 54, 46, 38, 30, 22, 14, 6, 64, 56, 48, 40, 32, 24, 16, 8,
  57, 49, 41, 33, 25, 17, 9, 1, 59, 51, 43, 35, 27, 19, 11, 3,
  61, 53, 45, 37, 29, 21, 13, 5, 63, 55, 47, 39, 31, 23, 15, 7
]

const DES_FP = [
  40, 8, 48, 16, 56, 24, 64, 32, 39, 7, 47, 15, 55, 23, 63, 31,
  38, 6, 46, 14, 54, 22, 62, 30, 37, 5, 45, 13, 53, 21, 61, 29,
  36, 4, 44, 12, 52, 20, 60, 28, 35, 3, 43, 11, 51, 19, 59, 27,
  34, 2, 42, 10, 50, 18, 58, 26, 33, 1, 41, 9, 49, 17, 57, 25
]

const DES_E = [
  32, 1, 2, 3, 4, 5, 4, 5, 6, 7, 8, 9, 8, 9, 10, 11, 12, 13,
  12, 13, 14, 15, 16, 17, 16, 17, 18, 19, 20, 21, 20, 21, 22, 23,
  24, 25, 24, 25, 26, 27, 28, 29, 28, 29, 30, 31, 32, 1
]

const DES_P = [
  16, 7, 20, 21, 29, 12, 28, 17, 1, 15, 23, 26, 5, 18, 31, 10,
  2, 8, 24, 14, 32, 27, 3, 9, 19, 13, 30, 6, 22, 11, 4, 25
]

const DES_PC1 = [
  57, 49, 41, 33, 25, 17, 9, 1, 58, 50, 42, 34, 26, 18,
  10, 2, 59, 51, 43, 35, 27, 19, 11, 3, 60, 52, 44, 36,
  63, 55, 47, 39, 31, 23, 15, 7, 62, 54, 46, 38, 30, 22,
  14, 6, 61, 53, 45, 37, 29, 21, 13, 5, 28, 20, 12, 4
]

const DES_PC2 = [
  14, 17, 11, 24, 1, 5, 3, 28, 15, 6, 21, 10,
  23, 19, 12, 4, 26, 8, 16, 7, 27, 20, 13, 2,
  41, 52, 31, 37, 47, 55, 30, 40, 51, 45, 33, 48,
  44, 49, 39, 56, 34, 53, 46, 42, 50, 36, 29, 32
]

const DES_SHIFTS = [1, 1, 2, 2, 2, 2, 2, 2, 1, 2, 2, 2, 2, 2, 2, 1]

const DES_SBOXES: number[][][] = [
  [
    [14, 4, 13, 1, 2, 15, 11, 8, 3, 10, 6, 12, 5, 9, 0, 7],
    [0, 15, 7, 4, 14, 2, 13, 1, 10, 6, 12, 11, 9, 5, 3, 8],
    [4, 1, 14, 8, 13, 6, 2, 11, 15, 12, 9, 7, 3, 10, 5, 0],
    [15, 12, 8, 2, 4, 9, 1, 7, 5, 11, 3, 14, 10, 0, 6, 13]
  ],
  [
    [15, 1, 8, 14, 6, 11, 3, 4, 9, 7, 2, 13, 12, 0, 5, 10],
    [3, 13, 4, 7, 15, 2, 8, 14, 12, 0, 1, 10, 6, 9, 11, 5],
    [0, 14, 7, 11, 10, 4, 13, 1, 5, 8, 12, 6, 9, 3, 2, 15],
    [13, 8, 10, 1, 3, 15, 4, 2, 11, 6, 7, 12, 0, 5, 14, 9]
  ],
  [
    [10, 0, 9, 14, 6, 3, 15, 5, 1, 13, 12, 7, 11, 4, 2, 8],
    [13, 7, 0, 9, 3, 4, 6, 10, 2, 8, 5, 14, 12, 11, 15, 1],
    [13, 6, 4, 9, 8, 15, 3, 0, 11, 1, 2, 12, 5, 10, 14, 7],
    [1, 10, 13, 0, 6, 9, 8, 7, 4, 15, 14, 3, 11, 5, 2, 12]
  ],
  [
    [7, 13, 14, 3, 0, 6, 9, 10, 1, 2, 8, 5, 11, 12, 4, 15],
    [13, 8, 11, 5, 6, 15, 0, 3, 4, 7, 2, 12, 1, 10, 14, 9],
    [10, 6, 9, 0, 12, 11, 7, 13, 15, 1, 3, 14, 5, 2, 8, 4],
    [3, 15, 0, 6, 10, 1, 13, 8, 9, 4, 5, 11, 12, 7, 2, 14]
  ],
  [
    [2, 12, 4, 1, 7, 10, 11, 6, 8, 5, 3, 15, 13, 0, 14, 9],
    [14, 11, 2, 12, 4, 7, 13, 1, 5, 0, 15, 10, 3, 9, 8, 6],
    [4, 2, 1, 11, 10, 13, 7, 8, 15, 9, 12, 5, 6, 3, 0, 14],
    [11, 8, 12, 7, 1, 14, 2, 13, 6, 15, 0, 9, 10, 4, 5, 3]
  ],
  [
    [12, 1, 10, 15, 9, 2, 6, 8, 0, 13, 3, 4, 14, 7, 5, 11],
    [10, 15, 4, 2, 7, 12, 9, 5, 6, 1, 13, 14, 0, 11, 3, 8],
    [9, 14, 15, 5, 2, 8, 12, 3, 7, 0, 4, 10, 1, 13, 11, 6],
    [4, 3, 2, 12, 9, 5, 15, 10, 11, 14, 1, 7, 6, 0, 8, 13]
  ],
  [
    [4, 11, 2, 14, 15, 0, 8, 13, 3, 12, 9, 7, 5, 10, 6, 1],
    [13, 0, 11, 7, 4, 9, 1, 10, 14, 3, 5, 12, 2, 15, 8, 6],
    [1, 4, 11, 13, 12, 3, 7, 14, 10, 15, 6, 8, 0, 5, 9, 2],
    [6, 11, 13, 8, 1, 4, 10, 7, 9, 5, 0, 15, 14, 2, 3, 12]
  ],
  [
    [13, 2, 8, 4, 6, 15, 11, 1, 10, 9, 3, 14, 5, 0, 12, 7],
    [1, 15, 13, 8, 10, 3, 7, 4, 12, 5, 6, 11, 0, 14, 9, 2],
    [7, 11, 4, 1, 9, 12, 14, 2, 0, 6, 10, 13, 15, 3, 5, 8],
    [2, 1, 14, 7, 4, 10, 8, 13, 15, 12, 9, 0, 3, 5, 6, 11]
  ]
]

function bufferToBigInt(buffer: Buffer): bigint {
  let result = 0n
  for (const byte of buffer) result = (result << 8n) | BigInt(byte)
  return result
}

function bigIntToBuffer(value: bigint, length = 8): Buffer {
  const bytes = Buffer.alloc(length)
  let remaining = value
  for (let index = length - 1; index >= 0; index -= 1) {
    bytes[index] = Number(remaining & 0xffn)
    remaining >>= 8n
  }
  return bytes
}

function permute(value: bigint, inputBits: number, table: number[]): bigint {
  let result = 0n
  for (const position of table) {
    const bit = (value >> BigInt(inputBits - position)) & 1n
    result = (result << 1n) | bit
  }
  return result
}

function rotate28(value: bigint, amount: number): bigint {
  return ((value << BigInt(amount)) | (value >> BigInt(28 - amount))) & 0x0fffffffn
}

function desSubkeys(key: Buffer): bigint[] {
  const permuted = permute(bufferToBigInt(key), 64, DES_PC1)
  let c = permuted >> 28n
  let d = permuted & 0x0fffffffn
  const keys: bigint[] = []
  for (const shift of DES_SHIFTS) {
    c = rotate28(c, shift)
    d = rotate28(d, shift)
    keys.push(permute((c << 28n) | d, 56, DES_PC2))
  }
  return keys
}

function desF(right: bigint, subkey: bigint): bigint {
  const expanded = permute(right, 32, DES_E) ^ subkey
  let output = 0n
  for (let index = 0; index < 8; index += 1) {
    const chunk = Number((expanded >> BigInt(42 - index * 6)) & 0x3fn)
    const row = ((chunk & 0x20) >> 4) | (chunk & 1)
    const column = (chunk >> 1) & 0x0f
    output = (output << 4n) | BigInt(DES_SBOXES[index][row][column])
  }
  return permute(output, 32, DES_P)
}

function desDecryptBlock(block: Buffer, subkeys: bigint[]): Buffer {
  let value = permute(bufferToBigInt(block), 64, DES_IP)
  let left = value >> 32n
  let right = value & 0xffffffffn
  for (let index = 15; index >= 0; index -= 1) {
    const next = left ^ desF(right, subkeys[index])
    left = right
    right = next
  }
  const preoutput = (right << 32n) | left
  return bigIntToBuffer(permute(preoutput, 64, DES_FP))
}

export function desCbcDecryptPkcs7(
  ciphertext: Buffer,
  key: Buffer,
  iv: Buffer
): Buffer {
  if (ciphertext.length === 0 || ciphertext.length % 8 !== 0) {
    throw new RFRecordError('RF 音频数据长度不是 DES 块大小的整数倍')
  }
  if (key.length !== 8 || iv.length !== 8) {
    throw new RFRecordError('RF 音频解密参数无效')
  }

  const subkeys = desSubkeys(key)
  let previous = iv
  const output: Buffer[] = []
  for (let offset = 0; offset < ciphertext.length; offset += 8) {
    const block = ciphertext.subarray(offset, offset + 8)
    const decrypted = desDecryptBlock(block, subkeys)
    const plain = Buffer.alloc(8)
    for (let index = 0; index < 8; index += 1) {
      plain[index] = decrypted[index] ^ previous[index]
    }
    output.push(plain)
    previous = block
  }

  const joined = Buffer.concat(output)
  const padding = joined[joined.length - 1]
  if (padding < 1 || padding > 8 || padding > joined.length) {
    throw new RFRecordError('RF 音频解密失败（PKCS7 填充无效）')
  }
  for (let index = joined.length - padding; index < joined.length; index += 1) {
    if (joined[index] !== padding) {
      throw new RFRecordError('RF 音频解密失败（PKCS7 填充无效）')
    }
  }
  return joined.subarray(0, joined.length - padding)
}

export function decryptRF(
  record: RFRecord,
  userKey = RF_DEFAULT_USER_KEY
): Buffer {
  const keyMaterial = `${record.metadata.uid}${record.metadata.crc.toString()}${userKey}`
  const md5Hex = rfMd5Hex(keyMaterial)
  const key = Buffer.from(md5Hex.slice(0, 8), 'ascii')
  const iv = Buffer.from('12345678', 'ascii')
  return desCbcDecryptPkcs7(record.payload, key, iv)
}

export function wavData(pcm: Buffer, sampleRate: number): Buffer {
  const rate = Math.max(1, Math.trunc(sampleRate))
  const channels = 1
  const bitsPerSample = 16
  const bytesPerSample = bitsPerSample / 8
  const byteRate = rate * channels * bytesPerSample
  const blockAlign = channels * (bitsPerSample / 8)
  const header = Buffer.alloc(44)
  header.write('RIFF', 0, 'ascii')
  header.writeUInt32LE(36 + pcm.length, 4)
  header.write('WAVE', 8, 'ascii')
  header.write('fmt ', 12, 'ascii')
  header.writeUInt32LE(16, 16)
  header.writeUInt16LE(1, 20)
  header.writeUInt16LE(channels, 22)
  header.writeUInt32LE(rate, 24)
  header.writeUInt32LE(byteRate, 28)
  header.writeUInt16LE(blockAlign, 32)
  header.writeUInt16LE(bitsPerSample, 34)
  header.write('data', 36, 'ascii')
  header.writeUInt32LE(pcm.length, 40)
  return Buffer.concat([header, pcm])
}

export function decodeRF(
  data: Buffer,
  userKey = RF_DEFAULT_USER_KEY,
  sourceName = ''
): { record: RFRecord; pcm: Buffer; wav: Buffer } {
  const record = parseRF(data, sourceName)
  const pcm = decryptRF(record, userKey)
  return { record, pcm, wav: wavData(pcm, record.metadata.sampleRate) }
}

export function recordTimeText(metadata: RFRecordMetadata): string {
  if (!metadata.hasRecordTime || metadata.recordTime <= 0n) return '未记录'
  const date = new Date(Number(metadata.recordTime) / 1_000)
  const pad = (value: number, length = 2): string =>
    String(value).padStart(length, '0')
  return (
    `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ` +
    `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.` +
    pad(date.getMilliseconds(), 3)
  )
}

export const RFRecordCodec = {
  defaultUserKey: RF_DEFAULT_USER_KEY,
  headerLength: RF_HEADER_LENGTH,
  parse: parseRF,
  decrypt: decryptRF,
  wavData,
  decode: decodeRF
}

