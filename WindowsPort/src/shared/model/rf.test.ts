import { describe, expect, it } from 'vitest'
import {
  RF_HEADER_LENGTH,
  decodeRF,
  decryptRF,
  parseRF,
  recordTypeText,
  wavData
} from './rf'

function varint(value: bigint | number): Buffer {
  let remaining = BigInt(value)
  const bytes: number[] = []
  do {
    let byte = Number(remaining & 0x7fn)
    remaining >>= 7n
    if (remaining !== 0n) byte |= 0x80
    bytes.push(byte)
  } while (remaining !== 0n)
  return Buffer.from(bytes)
}

function makeRF(payload: Buffer): Buffer {
  const result = Buffer.from('打开空调', 'utf8')
  const metadata = Buffer.concat([
    Buffer.from([0x08]),
    varint(1_700_000_000_000n),
    Buffer.from([0x18]),
    varint(5),
    Buffer.from([0x20]),
    varint(16_000),
    Buffer.from([0x28]),
    varint(2),
    Buffer.from([0x32]),
    varint(result.length),
    result,
    Buffer.from([0x38]),
    varint(42)
  ])
  const header = Buffer.alloc(RF_HEADER_LENGTH)
  header.write('RF', 0, 'ascii')
  header.writeInt32BE(1, 2)
  header.writeBigInt64BE(0x1122334455667788n, 6)
  header.writeUInt32BE(metadata.length, 22)
  header.writeUInt32BE(RF_HEADER_LENGTH + metadata.length + payload.length, 26)
  return Buffer.concat([header, metadata, payload])
}

describe('RF record codec', () => {
  it('parses the LogicChecks RF header and protobuf fields', () => {
    const record = parseRF(makeRF(Buffer.from([1, 2, 3, 4])))
    expect(record.metadata.version).toBe(1)
    expect(record.metadata.recordType).toBe(5)
    expect(recordTypeText(record.metadata.recordType)).toBe('ASR')
    expect(record.metadata.sampleRate).toBe(16_000)
    expect(record.metadata.uid).toBe(42)
    expect(record.metadata.result.toString('utf8')).toBe('打开空调')
    expect(record.payload.length).toBe(4)
  })

  it('decrypts the DES-CBC PKCS7 LogicChecks vector', () => {
    const source = parseRF(makeRF(Buffer.from([1, 2, 3, 4])))
    const encrypted = {
      ...source,
      payload: Buffer.from([0xe7, 0xdb, 0x49, 0x80, 0xa4, 0x1c, 0x88, 0x82])
    }
    expect([...decryptRF(encrypted)]).toEqual([1, 2, 3, 4])
  })

  it('builds a 16-bit mono WAV and decodes in one call', () => {
    const wav = wavData(Buffer.from([1, 2, 3, 4]), 16_000)
    expect(wav.subarray(0, 4).toString('ascii')).toBe('RIFF')
    expect(wav.readUInt32LE(24)).toBe(16_000)
    expect(wav.readUInt32LE(40)).toBe(4)

    const source = parseRF(makeRF(Buffer.from([1, 2, 3, 4])))
    const encrypted = {
      ...source,
      payload: Buffer.from([0xe7, 0xdb, 0x49, 0x80, 0xa4, 0x1c, 0x88, 0x82])
    }
    const decoded = decodeRF(
      makeRF(encrypted.payload),
      'AHzVgmaqV'
    )
    expect([...decoded.pcm]).toEqual([1, 2, 3, 4])
    expect(decoded.wav.subarray(0, 4).toString('ascii')).toBe('RIFF')
  })
})

