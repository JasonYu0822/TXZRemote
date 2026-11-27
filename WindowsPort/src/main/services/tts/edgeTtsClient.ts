import { randomUUID } from 'node:crypto'
import WebSocket from 'ws'
import {
  EDGE_CHINESE_VOICES,
  edgeVoice
} from '../../../shared/model/ttsCatalog'
import {
  EDGE_TTS_CLIENT_VERSION,
  TRUSTED_CLIENT_TOKEN,
  edgeTokenValue
} from './edgeToken'

const ENDPOINT =
  'wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1'
const OUTPUT_FORMAT = 'audio-24khz-48kbitrate-mono-mp3'
const REQUEST_TIMEOUT_MS = 20_000
const USER_AGENT =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 ' +
  '(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0'

export type EdgeTTSErrorKind =
  | 'emptyText'
  | 'network'
  | 'service'
  | 'emptyAudio'
  | 'decode'
  | 'timeout'

export class EdgeTTSError extends Error {
  constructor(
    readonly kind: EdgeTTSErrorKind,
    message: string
  ) {
    super(message)
    this.name = 'EdgeTTSError'
  }
}

export interface EdgeSynthesisRequest {
  text: string
  voiceId: string
}

function uuidWithoutDashes(): string {
  return randomUUID().replaceAll('-', '').toLowerCase()
}

function fixed2(value: number): string {
  return value.toString().padStart(2, '0')
}

export function edgeTimestamp(date = new Date()): string {
  const weekdays = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
  const months = [
    'Jan',
    'Feb',
    'Mar',
    'Apr',
    'May',
    'Jun',
    'Jul',
    'Aug',
    'Sep',
    'Oct',
    'Nov',
    'Dec'
  ]
  const utcYear = date.getUTCFullYear()
  const utcMonth = months[date.getUTCMonth()]
  const utcDay = fixed2(date.getUTCDate())
  const utcTime = [
    fixed2(date.getUTCHours()),
    fixed2(date.getUTCMinutes()),
    fixed2(date.getUTCSeconds())
  ].join(':')
  return (
    `${weekdays[date.getUTCDay()]} ${utcMonth} ${utcDay} ${utcYear} ` +
    `${utcTime} GMT+0000 (Coordinated Universal Time)`
  )
}

export function escapeSsmlXml(text: string): string {
  let output = ''
  for (const character of text) {
    const codePoint = character.codePointAt(0) ?? 0
    switch (codePoint) {
      case 0x26:
        output += '&amp;'
        break
      case 0x3c:
        output += '&lt;'
        break
      case 0x3e:
        output += '&gt;'
        break
      case 0x27:
        output += '&apos;'
        break
      case 0x22:
        output += '&quot;'
        break
      default:
        if (
          (codePoint >= 0x00 && codePoint <= 0x08) ||
          codePoint === 0x0b ||
          codePoint === 0x0c ||
          (codePoint >= 0x0e && codePoint <= 0x1f)
        ) {
          break
        }
        output += character
        break
    }
  }
  return output
}

export function buildSsml(text: string, voiceId: string): string {
  const voice = edgeVoice(voiceId)
  return (
    "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' " +
    "xml:lang='en-US'>" +
    `<voice name='${escapeSsmlXml(voice.id)}'>` +
    "<prosody pitch='+0Hz' rate='+0%' volume='+0%'>" +
    `${escapeSsmlXml(text.trim())}` +
    '</prosody></voice></speak>'
  )
}

export function buildSpeechConfigFrame(timestamp = edgeTimestamp()): string {
  return (
    `X-Timestamp:${timestamp}\r\n` +
    'Content-Type:application/json; charset=utf-8\r\n' +
    'Path:speech.config\r\n\r\n' +
    '{"context":{"synthesis":{"audio":{"metadataoptions":' +
    '{"sentenceBoundaryEnabled":"false","wordBoundaryEnabled":"false"},' +
    `"outputFormat":"${OUTPUT_FORMAT}"}}}}\r\n`
  )
}

export function buildSsmlFrame(
  text: string,
  voiceId: string,
  requestId = uuidWithoutDashes(),
  timestamp = edgeTimestamp()
): string {
  return (
    `X-RequestId:${requestId}\r\n` +
    'Content-Type:application/ssml+xml\r\n' +
    `X-Timestamp:${timestamp}Z\r\n` +
    'Path:ssml\r\n\r\n' +
    buildSsml(text, voiceId)
  )
}

export function buildEdgeRequestUrl(nowSeconds = Date.now() / 1_000): string {
  const url = new URL(ENDPOINT)
  url.searchParams.set('TrustedClientToken', TRUSTED_CLIENT_TOKEN)
  url.searchParams.set('ConnectionId', uuidWithoutDashes())
  url.searchParams.set('Sec-MS-GEC', edgeTokenValue(nowSeconds))
  url.searchParams.set('Sec-MS-GEC-Version', EDGE_TTS_CLIENT_VERSION)
  return url.toString()
}

export interface EdgeAudioFrame {
  header: string
  payload: Uint8Array
}

export function parseEdgeAudioFrame(data: Uint8Array): EdgeAudioFrame | null {
  if (data.byteLength < 2) return null
  const headerLength = (data[0] << 8) | data[1]
  const headerStart = 2
  const headerEnd = headerStart + headerLength
  if (headerEnd > data.byteLength) return null
  return {
    header: new TextDecoder().decode(data.subarray(headerStart, headerEnd)),
    payload: data.subarray(headerEnd)
  }
}

function serviceMessage(text: string): EdgeTTSError {
  return new EdgeTTSError('service', `语音服务出错\n${text.slice(0, 200)}`)
}

function networkMessage(error: unknown): EdgeTTSError {
  const detail =
    error instanceof Error ? error.message : String(error || '未知网络错误')
  return new EdgeTTSError('network', `无法连接语音服务\n${detail}`)
}

export class EdgeTTSClient {
  readonly voices = EDGE_CHINESE_VOICES

  async synthesize(
    request: EdgeSynthesisRequest | string,
    voiceId?: string
  ): Promise<Uint8Array> {
    const text = typeof request === 'string' ? request : request.text
    const voice =
      typeof request === 'string' ? voiceId ?? '' : request.voiceId
    return await this.synthesizeMP3(text, voice)
  }

  async synthesizeMP3(text: string, voiceId: string): Promise<Uint8Array> {
    const trimmed = text.trim()
    if (!trimmed) {
      throw new EdgeTTSError('emptyText', '请输入语音文本')
    }

    return await new Promise<Uint8Array>((resolve, reject) => {
      const headers: Record<string, string> = {
        Pragma: 'no-cache',
        'Cache-Control': 'no-cache',
        Origin: 'chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold',
        'User-Agent': USER_AGENT,
        'Accept-Language': 'en-US,en;q=0.9',
        Cookie: `muid=${randomUUID().replaceAll('-', '').toUpperCase()};`
      }

      const socket = new WebSocket(buildEdgeRequestUrl(), {
        headers,
        handshakeTimeout: REQUEST_TIMEOUT_MS,
        perMessageDeflate: false
      })
      const chunks: Buffer[] = []
      let settled = false
      let timer: NodeJS.Timeout | null = null

      const clearTimer = (): void => {
        if (timer) clearTimeout(timer)
        timer = null
      }

      const close = (): void => {
        clearTimer()
        if (
          socket.readyState === WebSocket.OPEN ||
          socket.readyState === WebSocket.CONNECTING
        ) {
          try {
            socket.close(1000)
          } catch {
            socket.terminate()
          }
        }
      }

      const succeed = (audio: Uint8Array): void => {
        if (settled) return
        settled = true
        close()
        resolve(audio)
      }

      const fail = (error: EdgeTTSError): void => {
        if (settled) return
        settled = true
        close()
        reject(error)
      }

      timer = setTimeout(() => {
        fail(
          new EdgeTTSError(
            'timeout',
            '无法连接语音服务\n语音服务等待超过 20 秒'
          )
        )
      }, REQUEST_TIMEOUT_MS)

      socket.on('unexpected-response', (_request, response) => {
        response.resume()
        fail(
          new EdgeTTSError(
            'service',
            '语音服务出错\n握手被拒绝；Edge TTS 令牌可能已更新'
          )
        )
      })

      socket.on('error', (error) => {
        fail(networkMessage(error))
      })

      socket.on('close', () => {
        if (!settled) {
          fail(
            new EdgeTTSError(
              'network',
              '无法连接语音服务\nWebSocket 在返回音频前已关闭'
            )
          )
        }
      })

      socket.on('open', () => {
        const timestamp = edgeTimestamp()
        socket.send(buildSpeechConfigFrame(timestamp), (error) => {
          if (error) {
            fail(networkMessage(error))
            return
          }
          socket.send(
            buildSsmlFrame(trimmed, voiceId, uuidWithoutDashes(), timestamp),
            (sendError) => {
              if (sendError) fail(networkMessage(sendError))
            }
          )
        })
      })

      socket.on('message', (data, isBinary) => {
        if (settled) return
        if (!isBinary) {
          const textMessage = Buffer.isBuffer(data)
            ? data.toString('utf8')
            : Array.isArray(data)
              ? Buffer.concat(data).toString('utf8')
              : Buffer.from(data).toString('utf8')

          if (textMessage.includes('Path:turn.end')) {
            if (chunks.length === 0) {
              fail(
                new EdgeTTSError(
                  'emptyAudio',
                  '语音服务未返回音频'
                )
              )
              return
            }
            succeed(new Uint8Array(Buffer.concat(chunks)))
            return
          }
          if (
            textMessage.includes('Path:error') ||
            textMessage.includes('"error"')
          ) {
            fail(serviceMessage(textMessage))
          }
          return
        }

        const packet = Buffer.isBuffer(data)
          ? data
          : Array.isArray(data)
            ? Buffer.concat(data)
            : Buffer.from(data)
        const frame = parseEdgeAudioFrame(packet)
        if (frame?.header.includes('Path:audio')) {
          chunks.push(Buffer.from(frame.payload))
        }
      })
    })
  }
}

export const edgeTTSClient = new EdgeTTSClient()
