export const TRUSTED_CLIENT_TOKEN = '6A5AA1D4EAFF4E9FB37E23D68491D6F4'
export const EDGE_TTS_CLIENT_VERSION = '2-143.0.3650.75'

const SHA256_INITIAL = [
  0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c,
  0x1f83d9ab, 0x5be0cd19
]

const SHA256_STATE = [
  0xfd9fbea2, 0x91243ce7, 0xbe499094, 0xcd2e1e0a, 0x6c006f49, 0x04bd35ab,
  0xfeb0a7e4, 0x03effbd2
]

const SHA256_SCHEDULE = [
  0xeb24bf9e, 0x1558691f, 0xa0c09ee2, 0x0cfa32ba, 0xa622ee8c, 0xd1dd9491,
  0xc0dd25a0, 0xf9e70ab6, 0xf0c31573, 0x7058ce4e, 0x7188e606, 0x00e5ab33,
  0xd258b060, 0x72766564
]

const SHA256_ROUND_CONSTANTS = [
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1,
  0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
  0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786,
  0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
  0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
  0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
  0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
  0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
  0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a,
  0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
  0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
]

const SHA256_ADJUSTMENT = 0xc9dc06a7
const SHA256_BLOCK_CONSTANTS = [
  ...SHA256_ROUND_CONSTANTS.slice(0, 14),
  SHA256_ADJUSTMENT,
  ...SHA256_ROUND_CONSTANTS.slice(15)
]
const SHA256_SIGMA0_ADJUSTMENT = 0x059c0b80
const SHA256_SIGMA1_ADJUSTMENT = 0x000b92c0

const CS64_COEFFICIENTS: ReadonlyArray<readonly [number, number]> = [
  [0xe82e91b1, 0xb32700d0],
  [0x44de24c6, 0x88dff51d],
  [0x3beb65bc, 0x29514038],
  [0xc89c5933, 0xb328cbdf],
  [0x8d1ec211, 0xd405b4d5],
  [0x314ef5d5, 0x26e55f3c],
  [0xe92491b1, 0x607801c6],
  [0xf0a5b9d5, 0x82b2c1fb],
  [0x06064cf3, 0xfa51a3da],
  [0xda79fa60, 0x207cc464],
  [0xbed20560, 0x3c3c74f3],
  [0x89f9c9f8, 0xd2d14b61],
  [0x35fa38c6, 0xbb04a2c1],
  [0xcb49e3c6, 0xc5626167]
]
const CS64_FACTOR = 0x82893933
const CS64_ADJUSTMENT_0 = 0xf2f90b1a
const CS64_ADJUSTMENT_1 = 0x0b1a0000

function u32(value: number): number {
  return value >>> 0
}

function add32(...values: number[]): number {
  let result = 0
  for (const value of values) result = u32(result + value)
  return result
}

function sub32(left: number, right: number): number {
  return u32(left - right)
}

function mul32(left: number, right: number): number {
  return Math.imul(left, right) >>> 0
}

function rotr(value: number, amount: number): number {
  return u32((value >>> amount) | (value << (32 - amount)))
}

function rol16(value: number): number {
  return u32((value << 16) | (value >>> 16))
}

function sigma0(value: number): number {
  return u32(
    (value >>> 7) ^ (value << 25) ^ (value >>> 18) ^ (value << 14) ^ (value >>> 3)
  )
}

function sigma1(value: number): number {
  return u32(
    (value >>> 17) ^ (value << 15) ^ (value >>> 19) ^ (value << 13) ^ (value >>> 10)
  )
}

function sha256Rounds(
  state: number[],
  words: number[],
  firstRound = 0
): number[] {
  let [a, b, c, d, e, f, g, h] = state.map(u32)
  const constants = firstRound === 14 ? SHA256_BLOCK_CONSTANTS : SHA256_ROUND_CONSTANTS

  for (let index = firstRound; index < 64; index += 1) {
    const s1 = u32(rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25))
    const ch = u32((e & f) ^ (~e & g))
    const temp1 = add32(h, s1, ch, constants[index], words[index])
    const s0 = u32(rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22))
    const maj = u32((a & b) ^ (a & c) ^ (b & c))
    const temp2 = add32(s0, maj)
    h = g
    g = f
    f = e
    e = add32(d, temp1)
    d = c
    c = b
    b = a
    a = add32(temp1, temp2)
  }

  return [a, b, c, d, e, f, g, h].map(u32)
}

function expandSchedule(words: number[], firstWord = 16): void {
  for (let index = firstWord; index < 64; index += 1) {
    const x = words[index - 2]
    const y = words[index - 15]
    const s1 = sigma1(x)
    const s0 = sigma0(y)
    words.push(add32(s1, words[index - 7], s0, words[index - 16]))
  }
}

function bigEndian24(bytes: Uint8Array, offset: number): number {
  return u32((bytes[offset] << 16) | (bytes[offset + 1] << 8) | bytes[offset + 2])
}

function bigEndian32(bytes: Uint8Array, offset: number): number {
  return u32(
    (bytes[offset] << 24) |
      (bytes[offset + 1] << 16) |
      (bytes[offset + 2] << 8) |
      bytes[offset + 3]
  )
}

function littleEndian32(bytes: Uint8Array, offset: number): number {
  return u32(
    bytes[offset] |
      (bytes[offset + 1] << 8) |
      (bytes[offset + 2] << 16) |
      (bytes[offset + 3] << 24)
  )
}

function sha256Init(salt: Uint8Array): number[] {
  const words: number[] = Array(14).fill(0)
  words.push(bigEndian24(salt, 0))
  words.push(bigEndian32(salt, 3))

  for (let index = 16; index < 30; index += 1) {
    let value = SHA256_SCHEDULE[index - 16]
    if (index - 2 >= 14) {
      const s1 = sigma1(words[index - 2])
      value = add32(value, index === 16 ? (s1 ^ SHA256_SIGMA1_ADJUSTMENT) : s1)
    }
    if (index - 7 >= 14) value = add32(value, words[index - 7])
    if (index - 15 >= 14) {
      const s0 = sigma0(words[index - 15])
      value = add32(value, index === 29 ? (s0 ^ SHA256_SIGMA0_ADJUSTMENT) : s0)
    }
    words.push(value)
  }

  words.push(
    sub32(
      add32(sigma1(words[28]), words[23], sigma0(words[15]), words[14], SHA256_ADJUSTMENT),
      SHA256_ROUND_CONSTANTS[14]
    )
  )
  expandSchedule(words, 31)
  const working = sha256Rounds(SHA256_STATE, words, 14)
  return SHA256_INITIAL.map((value, index) => add32(value, working[index]))
}

function positiveModulo(value: number, modulus: number): number {
  const remainder = value % modulus
  return remainder >= 0 ? remainder : remainder + modulus
}

function customSha256Digest(salt: Uint8Array): Uint8Array {
  const length = 57 + salt.length
  const padded: number[] = Array.from(salt.slice(7))
  padded.push(0x80)
  for (let index = 0; index < positiveModulo(55 - length, 64); index += 1) {
    padded.push(0)
  }

  const bitLength = BigInt(length) * 8n
  for (let shift = 56n; shift >= 0n; shift -= 8n) {
    padded.push(Number((bitLength >> shift) & 0xffn))
  }

  let state = sha256Init(salt.slice(0, 7))
  for (let offset = 0; offset < padded.length; offset += 64) {
    const words: number[] = []
    for (let index = 0; index < 16; index += 1) {
      const position = offset + index * 4
      words.push(
        u32(
          (padded[position] << 24) |
            (padded[position + 1] << 16) |
            (padded[position + 2] << 8) |
            padded[position + 3]
        )
      )
    }
    expandSchedule(words)
    const working = sha256Rounds(state, words)
    state = state.map((value, index) => add32(value, working[index]))
  }

  const output = new Uint8Array(32)
  state.forEach((word, index) => {
    output[index * 4] = (word >>> 24) & 0xff
    output[index * 4 + 1] = (word >>> 16) & 0xff
    output[index * 4 + 2] = (word >>> 8) & 0xff
    output[index * 4 + 3] = word & 0xff
  })
  return output
}

function littleEndianWordsEven(salt: Uint8Array): number[] {
  const bytes: number[] = [0, ...salt]
  while (bytes.length % 4 !== 0) bytes.push(0)
  const words: number[] = []
  for (let offset = 0; offset < bytes.length; offset += 4) {
    words.push(
      u32(
        bytes[offset] |
          (bytes[offset + 1] << 8) |
          (bytes[offset + 2] << 16) |
          (bytes[offset + 3] << 24)
      )
    )
  }
  if (words.length % 2 !== 0) words.push(0)
  return words
}

function cs64Digest(salt: Uint8Array, digest: Uint8Array): [number, number] {
  const keyA = u32(littleEndian32(digest, 0) | 1)
  const keyB = u32(littleEndian32(digest, 4) | 1)
  const factors = [mul32(keyA, CS64_FACTOR), mul32(keyB, CS64_FACTOR)]

  const terms = CS64_COEFFICIENTS.map((coefficient, index) =>
    mul32(coefficient[0], factors[index % 2])
  )
  const offsets = CS64_COEFFICIENTS.map((coefficient) => coefficient[1])

  littleEndianWordsEven(salt).forEach((word, index) => {
    let term = mul32(word, index % 2 === 0 ? keyA : keyB)
    let offset = mul32(
      rol16(word),
      index % 2 === 0 ? 0xef0569fb : 0xc31713db
    )
    if (index === 0) {
      term = add32(term, mul32(CS64_ADJUSTMENT_0, factors[0]))
      offset = add32(offset, CS64_ADJUSTMENT_1)
    }
    terms.push(term)
    offsets.push(offset)
  })

  let swapAcc = 0
  let swapLast = 0
  let state = 0
  let acc = 0

  for (let index = 0; index < terms.length; index += 2) {
    const x = terms[index]
    const y = terms[index + 1]

    let t = rol16(add32(offsets[index], x))
    let q = mul32(t, 0x76f50f34)
    swapAcc = add32(swapAcc, mul32(rol16(q), 0xc3efea97), q)

    t = rol16(add32(offsets[index + 1], y))
    q = mul32(t, 0x1881ce3c)
    swapLast = add32(mul32(rol16(q), 0x35bd1ec9), q)
    swapAcc = add32(swapAcc, swapLast)

    state = add32(mul32(state, keyA), x)
    state = mul32(rol16(state), 0xcf98b111)
    state = mul32(rol16(state), 0x87085b9f)
    state = mul32(rol16(state), 0x12ceb96d)
    state = mul32(rol16(state), 0x257e1d83)
    acc = add32(acc, state)

    t = add32(mul32(state, keyB), y)
    t = mul32(rol16(t), 0xa27416f5)
    t = mul32(rol16(t), 0xd38396ff)
    state = mul32(rol16(mul32(rol16(t), 0x7c932b89)), 0xbfa49f69)
    acc = add32(acc, state)
  }

  return [u32(swapLast ^ state), u32(swapAcc ^ acc)]
}

function hex(bytes: Uint8Array): string {
  return [...bytes].map((value) => value.toString(16).toUpperCase().padStart(2, '0')).join('')
}

function hexLE32(a: number, b: number): string {
  const bytes: number[] = []
  for (const word of [a, b]) {
    bytes.push(word & 0xff)
    bytes.push((word >>> 8) & 0xff)
    bytes.push((word >>> 16) & 0xff)
    bytes.push((word >>> 24) & 0xff)
  }
  return hex(Uint8Array.from(bytes))
}

export function saltString(timestampSeconds: number): string {
  const seconds = BigInt(Math.floor(timestampSeconds)) + 11_644_473_600n
  const rounded = seconds - (seconds % 300n)
  return `${rounded * 10_000_000n}${TRUSTED_CLIENT_TOKEN}`
}

export function edgeTokenValue(
  timestampSeconds = Date.now() / 1_000
): string {
  const salt = new TextEncoder().encode(saltString(timestampSeconds))
  const digest = customSha256Digest(salt)
  const [a, b] = cs64Digest(salt, digest)
  return `${hexLE32(a, b)}-${hex(digest)}`
}

export const value = edgeTokenValue

export const EdgeTTSToken = {
  trustedClientToken: TRUSTED_CLIENT_TOKEN,
  clientVersion: EDGE_TTS_CLIENT_VERSION,
  value: edgeTokenValue,
  saltString
}

