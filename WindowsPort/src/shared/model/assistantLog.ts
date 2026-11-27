export type AssistantLogSource = 'broadcast' | 'virtualMic'

export type AssistantLogEvent =
  | { kind: 'kws'; text: string }
  | { kind: 'assistantStart' }
  | { kind: 'assistantEnd' }
  | { kind: 'connectID'; id: string }
  | { kind: 'cancel' }
  | { kind: 'tts'; type: number; text: string }
  | { kind: 'semantic'; domain: string; intent: string; answer: string }
  | { kind: 'recognition'; text: string; isFinal: boolean }
  | { kind: 'commandEcho'; text: string }
  | { kind: 'protocolCommand'; command: string }

const displayRegex =
  /^\d{2}-\d{2} (\d{2}:\d{2}:\d{2}\.\d{3})\s+\d+\s+\d+\s+([VDIWEF])\s+(.*)$/
const kwsRegex = /on kws result: (.*?)(?:, isLast = (?:true|false))?$/
const recognitionRegex =
  /onRecognitionResultChange isLastResult=(true|false), text=(.*)$/
const onlineFinalRegex = /OnlineResultDTO\(code=200,.*?content=(.*?), contentType=/
const semanticRegex =
  /final semantic\[[^\]]*\]: .*?semantic=TxzSemantic\(domain=([^,]*), intent=([^,]*), style=[^,]*, answer=(.*?), confidence=/
const ttsRegex = /speak Synthesis\(type=(\d+), state=[^,]+, text=(.*?), extras=/
const echoRegex = /ConsoleInvokeReceiver: receive uri invoke cmd=[^,]+, query=(.*)$/
const emitRegex = /SourceIntentTransform: emit: [^,]+, text = (.*)$/
const connectRegex =
  /(?:generateConnectId->create connect_id = |sendStartCommandToServer->start-up connect_id = )([0-9A-Fa-f]+)/
const protocolRegex = /"command":"([A-Z_]+)"/

function groups(regex: RegExp, text: string): string[] | null {
  const match = regex.exec(text)
  if (!match) return null
  return match.map((value) => value ?? '')
}

export function displayLine(raw: string): string {
  const match = displayRegex.exec(raw)
  if (!match) return raw
  return `${match[1]} ${match[2]}/${match[3]}`
}

export function eventFromLine(raw: string): AssistantLogEvent | null {
  if (raw.includes('TXZ#ASSISTANT#START')) return { kind: 'assistantStart' }
  if (raw.includes('TXZ#ASSISTANT#END')) return { kind: 'assistantEnd' }

  let match = groups(connectRegex, raw)
  if (match) return { kind: 'connectID', id: match[1] }

  if (raw.includes('recognizeCancel->') && raw.includes('send cancel cmd')) {
    return { kind: 'cancel' }
  }

  match = groups(kwsRegex, raw)
  if (match) {
    const text = match[1].trim()
    if (text) return { kind: 'kws', text }
  }

  match = groups(ttsRegex, raw)
  if (match && Number.isInteger(Number(match[1]))) {
    return { kind: 'tts', type: Number(match[1]), text: match[2] }
  }

  match = groups(semanticRegex, raw)
  if (match) {
    return { kind: 'semantic', domain: match[1], intent: match[2], answer: match[3] }
  }

  match = groups(recognitionRegex, raw)
  if (match) {
    return {
      kind: 'recognition',
      text: match[2],
      isFinal: match[1] === 'true'
    }
  }

  match = groups(onlineFinalRegex, raw)
  if (match) return { kind: 'recognition', text: match[1], isFinal: true }

  match = groups(echoRegex, raw)
  if (match) return { kind: 'commandEcho', text: match[1] }

  match = groups(emitRegex, raw)
  if (match) return { kind: 'commandEcho', text: match[1] }

  match = groups(protocolRegex, raw)
  if (match) return { kind: 'protocolCommand', command: match[1] }

  return null
}

export const event = eventFromLine

export function isRelevant(raw: string): boolean {
  const markers = [
    'asr_online',
    'AsrOnline',
    'kws',
    'Mds',
    'VoiceAssistantWin',
    'DefaultSemanticAnalysisStrategy',
    'speak Synthesis',
    'tts_online',
    'TxzGuiManager',
    'TxzIntentManager',
    'TxzSessionManager',
    'PositionSession',
    'ConsoleInvokeReceiver',
    'SourceIntentTransform',
    'OnlineResultDTO',
    'KeywordsResultMerger',
    'TxzKeywordsManager',
    'TxzCommand',
    'TxzTask',
    'MdsLLMRequester'
  ]
  return markers.some((marker) => raw.includes(marker))
}

export function isAnswerActivity(raw: string): boolean {
  const markers = [
    'speak Synthesis',
    'final semantic',
    'MdsLLMRequester',
    'TxzGuiManager',
    'tts_online',
    'TtsControllerSingleImpl'
  ]
  return markers.some((marker) => raw.includes(marker))
}

export const ASSISTANT_LOG_HISTORY_KEY = 'assistantLogHistory.v1'
export const ASSISTANT_LOG_HISTORY_LIMIT = 20
export const ASSISTANT_LOG_MAX_STORED_LINES = 4_000
export const ASSISTANT_LOG_MAX_VISIBLE_LINES = 1_200

export const AssistantLogParser = {
  displayLine,
  event: eventFromLine,
  isRelevant,
  isAnswerActivity
}

