import type {
  LogLevel,
  MicMuteMode,
  ProcessInfo,
  VoiceHistoryEntry
} from '../domain'

export type AdbMode = 'bundled' | 'custom'
export type AndroidProcess = ProcessInfo
export type CallEvent =
  | 'incoming'
  | 'makeCall'
  | 'offhook'
  | 'idle'
  | 'txz.call.notifyIncoming'
  | 'txz.call.notifyMakeCall'
  | 'txz.call.notifyOffhook'
  | 'txz.call.notifyIdle'
export type QuickActionId =
  | 'enterReverse'
  | 'quitReverse'
  | 'openDebugPage'
  | 'enableTXZLog'
  | 'enableSaveVoice'
  | 'enableYZSLog'
  | 'clearVoice'
export type RemoteKeyId =
  | 'back'
  | 'home'
  | 'power'
  | 'volumeUp'
  | 'volumeDown'
  | 'menu'
  | 'search'
  | 'dpadUp'
  | 'dpadDown'
  | 'dpadLeft'
  | 'dpadRight'
  | 'dpadCenter'
  | 'mediaPrevious'
  | 'mediaPlayPause'
  | 'mediaNext'
  | 'mediaStop'

export interface DeviceToolState {
  adbMissing: boolean
  busy: boolean
  selectedSerial: string | null
  targetSerial: string | null
}

export interface BroadcastBlockingState extends DeviceToolState {
  voiceText: string
  broadcastAction: string
  uriTemplate: string
}

export interface MicMuteBlockingState extends DeviceToolState {
  enabling: boolean
  virtualMicActive: boolean
  active: boolean
  mode: MicMuteMode
  packageName: string
  appliedStableKey: string | null
  currentStableKey: string | null
}

export const DEFAULT_MIC_MUTE_PACKAGE = 'com.txzing.voiceassistant'

export const LOG_LEVEL_SYMBOL: Record<LogLevel, string> = {
  info: '›',
  success: '✓',
  warning: '!',
  error: '✕'
}

function integerToken(value: string): number | null {
  return /^\+?\d+$/.test(value) ? Number(value) : null
}

export function makeAddress(host: string, port: string): string | null {
  const h = host.trim()
  const p = port.trim()
  const portNumber = integerToken(p)
  if (h === '' || portNumber === null || portNumber < 1 || portNumber > 65_535) {
    return null
  }

  if (h.startsWith('[')) {
    return h.includes(']:') ? h : `${h}:${p}`
  }

  const colonCount = [...h].filter((character) => character === ':').length
  if (colonCount === 1) {
    const embedded = h.slice(h.lastIndexOf(':') + 1)
    const embeddedPort = integerToken(embedded)
    return embeddedPort !== null && embeddedPort >= 1 && embeddedPort <= 65_535
      ? h
      : null
  }
  if (colonCount > 1) return `[${h}]:${p}`
  return `${h}:${p}`
}

export function parseEndpoint(address: string): { host: string; port: number } | null {
  if (address.startsWith('[')) {
    const close = address.indexOf(']')
    if (close < 0) return null
    const host = address.slice(1, close)
    const rest = address.slice(close + 1)
    if (!rest.startsWith(':')) return null
    const port = integerToken(rest.slice(1))
    return port !== null && port >= 1 && port <= 65_535 ? { host, port } : null
  }

  const colon = address.lastIndexOf(':')
  if (colon < 0) return null
  const host = address.slice(0, colon)
  const port = integerToken(address.slice(colon + 1))
  if (!host || port === null || port < 1 || port > 65_535) return null
  return { host, port }
}

export function hostPart(address: string): string | null {
  return parseEndpoint(address)?.host ?? null
}

export function adbOutputIndicatesFailure(output: string): boolean {
  const lower = output.toLowerCase()
  if (!lower) return false
  return [
    'error:',
    'exception',
    'failed',
    'failure',
    'cannot connect',
    'unable to connect',
    'protocol fault',
    'no devices/emulators found'
  ].some((marker) => lower.includes(marker))
}

export function pairBlockingReason(input: {
  adbMissing: boolean
  busy: boolean
  pairHost: string
  pairPort: string
  pairCode: string
}): string {
  if (input.adbMissing) return 'ADB 不可用，请检查连接环境'
  if (input.busy) return '等待当前操作完成'
  if (input.pairHost.trim() === '') return '请填写设备弹窗里的 IP 地址'
  if (makeAddress(input.pairHost, input.pairPort) === null) {
    return '配对端口应为 1–65535 之间的数字'
  }
  const code = input.pairCode.trim()
  if (code === '') return '请填写设备弹窗里的 6 位配对码'
  if (!/^\d{6}$/.test(code)) return '配对码应为 6 位数字'
  return ''
}

export function connectBlockingReason(input: {
  adbMissing: boolean
  busy: boolean
  connectHost: string
  connectPort: string
}): string {
  if (input.adbMissing) return 'ADB 不可用，请检查连接环境'
  if (input.busy) return '等待当前操作完成'
  if (input.connectHost.trim() === '') return '请填写「无线调试」主界面的 IP 地址'
  if (makeAddress(input.connectHost, input.connectPort) === null) {
    return '连接端口应为 1–65535 之间的数字'
  }
  return ''
}

export function percentEncode(text: string): string {
  let output = ''
  for (const byte of new TextEncoder().encode(text)) {
    const character = String.fromCharCode(byte)
    if (/^[A-Za-z0-9._~-]$/.test(character)) {
      output += character
    } else {
      output += `%${byte.toString(16).toUpperCase().padStart(2, '0')}`
    }
  }
  return output
}

export function makeDataUri(
  template: string,
  voice: string,
  encodeAsPercent: boolean
): string {
  const trimmedTemplate = template.trim()
  const payload = encodeAsPercent ? percentEncode(voice) : voice

  let base = trimmedTemplate
  let fragment = ''
  const hashIndex = base.indexOf('#')
  if (hashIndex >= 0) {
    fragment = base.slice(hashIndex)
    base = base.slice(0, hashIndex)
  }

  const separator = base.includes('?')
    ? base.endsWith('?') || base.endsWith('&')
      ? ''
      : '&'
    : '?'
  return `${base}${separator}${payload}${fragment}`
}

export function commandTokens(command: string): string[] {
  return command.split(/[ \t\n]+/).filter(Boolean)
}

export const GLOBAL_ADB_COMMANDS = new Set([
  'devices',
  'connect',
  'disconnect',
  'pair',
  'kill-server',
  'start-server',
  'version',
  'mdns',
  'host-features',
  'server-status'
])

export function commandArgsFor(
  command: string,
  targetSerial: string | null
): string[] {
  const tokens = commandTokens(command)
  if (tokens.length === 0) return []
  if (GLOBAL_ADB_COMMANDS.has(tokens[0])) return tokens
  return targetSerial !== null ? ['-s', targetSerial, ...tokens] : tokens
}

export const commandArgs = commandArgsFor

export function broadcastArgs(
  action: string,
  uri: string,
  extra: string,
  targetSerial: string | null
): string[] {
  let args = [
    'shell',
    'am',
    'broadcast',
    '-a',
    action.trim(),
    '-d',
    uri,
    ...commandTokens(extra)
  ]
  if (targetSerial !== null) args = ['-s', targetSerial, ...args]
  return args
}

export const QUICK_ACTIONS: ReadonlyArray<{
  id: QuickActionId
  title: string
  destructive: boolean
  confirmation: string | null
}> = [
  {
    id: 'enterReverse',
    title: '开始倒车',
    destructive: false,
    confirmation: '会向 TXZ 应用广播进入倒车事件。'
  },
  {
    id: 'quitReverse',
    title: '结束倒车',
    destructive: false,
    confirmation: '会向 TXZ 应用广播退出倒车事件。'
  },
  { id: 'openDebugPage', title: '进入调试页', destructive: false, confirmation: null },
  { id: 'enableTXZLog', title: '启用语音日志', destructive: false, confirmation: null },
  { id: 'enableSaveVoice', title: '启用录音保存', destructive: false, confirmation: null },
  { id: 'enableYZSLog', title: '启用云知声日志', destructive: false, confirmation: null },
  {
    id: 'clearVoice',
    title: '删除设备录音',
    destructive: true,
    confirmation: '将删除设备上的 /sdcard/txz/voice 目录，且无法恢复。'
  }
]

export function quickActionArgs(
  action: QuickActionId,
  targetSerial: string | null
): string[] {
  const serial = targetSerial?.trim()
  if (!serial) return []

  let command: string[]
  switch (action) {
    case 'enterReverse':
      command = [
        'am',
        'broadcast',
        '-a',
        'com.txznet.txz.invoke',
        '-d',
        'txznet://com.txznet.txz/comm.power.ENTER_REVERSE'
      ]
      break
    case 'quitReverse':
      command = [
        'am',
        'broadcast',
        '-a',
        'com.txznet.txz.invoke',
        '-d',
        'txznet://com.txznet.txz/comm.power.QUIT_REVERSE'
      ]
      break
    case 'openDebugPage':
      command = ['am', 'start', '-n', 'com.txznet.txz/.module.ui.TestActivity']
      break
    case 'enableTXZLog':
      command = ['touch', '/sdcard/txz/log_enable_file']
      break
    case 'enableSaveVoice':
      command = ['touch', '/sdcard/txz/save_voice.debug']
      break
    case 'enableYZSLog':
      command = ['touch', '/sdcard/txz/yzs_log.debug']
      break
    case 'clearVoice':
      command = ['rm', '-rf', '/sdcard/txz/voice']
      break
  }

  return ['-s', serial, 'shell', ...command]
}

export interface RemoteKeyDefinition {
  id: RemoteKeyId
  title: string
  group: 'system' | 'dpad' | 'media'
  keyCode: number
}

export const REMOTE_KEYS: ReadonlyArray<RemoteKeyDefinition> = [
  { id: 'back', title: '返回', group: 'system', keyCode: 4 },
  { id: 'home', title: '主屏幕', group: 'system', keyCode: 3 },
  { id: 'power', title: '电源', group: 'system', keyCode: 26 },
  { id: 'volumeUp', title: '增大音量', group: 'system', keyCode: 24 },
  { id: 'volumeDown', title: '减小音量', group: 'system', keyCode: 25 },
  { id: 'menu', title: '菜单', group: 'system', keyCode: 82 },
  { id: 'search', title: '搜索', group: 'system', keyCode: 84 },
  { id: 'dpadUp', title: '上', group: 'dpad', keyCode: 19 },
  { id: 'dpadDown', title: '下', group: 'dpad', keyCode: 20 },
  { id: 'dpadLeft', title: '左', group: 'dpad', keyCode: 21 },
  { id: 'dpadRight', title: '右', group: 'dpad', keyCode: 22 },
  { id: 'dpadCenter', title: '确认', group: 'dpad', keyCode: 23 },
  { id: 'mediaPrevious', title: '上一首', group: 'media', keyCode: 88 },
  { id: 'mediaPlayPause', title: '播放 / 暂停', group: 'media', keyCode: 85 },
  { id: 'mediaNext', title: '下一首', group: 'media', keyCode: 87 },
  { id: 'mediaStop', title: '停止', group: 'media', keyCode: 86 }
]

const REMOTE_KEY_BY_ID = new Map(REMOTE_KEYS.map((definition) => [definition.id, definition]))

export function remoteKeyArgs(
  key: RemoteKeyId,
  targetSerial: string | null
): string[] {
  const serial = targetSerial?.trim()
  if (!serial) return []
  const definition = REMOTE_KEY_BY_ID.get(key)
  return definition
    ? ['-s', serial, 'shell', 'input', 'keyevent', String(definition.keyCode)]
    : []
}

const CALL_EVENT_RAW: Record<CallEvent, string> = {
  incoming: 'txz.call.notifyIncoming',
  makeCall: 'txz.call.notifyMakeCall',
  offhook: 'txz.call.notifyOffhook',
  idle: 'txz.call.notifyIdle',
  'txz.call.notifyIncoming': 'txz.call.notifyIncoming',
  'txz.call.notifyMakeCall': 'txz.call.notifyMakeCall',
  'txz.call.notifyOffhook': 'txz.call.notifyOffhook',
  'txz.call.notifyIdle': 'txz.call.notifyIdle'
}

const CALL_EVENT_REQUIRES_NUMBER: Record<CallEvent, boolean> = {
  incoming: true,
  makeCall: true,
  offhook: false,
  idle: false,
  'txz.call.notifyIncoming': true,
  'txz.call.notifyMakeCall': true,
  'txz.call.notifyOffhook': false,
  'txz.call.notifyIdle': false
}

function jsonString(value: string): string {
  let result = '"'
  for (const character of value) {
    const code = character.codePointAt(0)!
    switch (code) {
      case 0x22:
        result += '\\"'
        break
      case 0x5c:
        result += '\\\\'
        break
      case 0x08:
        result += '\\b'
        break
      case 0x0c:
        result += '\\f'
        break
      case 0x0a:
        result += '\\n'
        break
      case 0x0d:
        result += '\\r'
        break
      case 0x09:
        result += '\\t'
        break
      default:
        if (code >= 0 && code <= 0x1f) {
          result += `\\u${code.toString(16).padStart(4, '0')}`
        } else {
          result += character
        }
    }
  }
  return `${result}"`
}

export function callEventArgs(
  event: CallEvent,
  name: string,
  number: string,
  targetSerial: string | null
): string[] {
  const serial = targetSerial?.trim()
  if (!serial) return []
  const normalizedEvent: CallEvent =
    event === 'txz.call.notifyIncoming'
      ? 'incoming'
      : event === 'txz.call.notifyMakeCall'
        ? 'makeCall'
        : event === 'txz.call.notifyOffhook'
          ? 'offhook'
          : event === 'txz.call.notifyIdle'
            ? 'idle'
            : event
  const normalizedNumber = number.trim()
  if (CALL_EVENT_REQUIRES_NUMBER[normalizedEvent] && normalizedNumber === '') {
    return []
  }

  let params = ''
  switch (normalizedEvent) {
    case 'incoming':
      params =
        `{"asr":true,"name":${jsonString(name.trim())},` +
        `"num":${jsonString(normalizedNumber)},"tts":true}`
      break
    case 'makeCall':
      params = `{"num":${jsonString(normalizedNumber)}}`
      break
    case 'offhook':
    case 'idle':
      break
  }

  const suffix = params ? `?${percentEncode(params)}` : ''
  return [
    '-s',
    serial,
    'shell',
    'am',
    'broadcast',
    '-a',
    'com.txznet.txz.invoke',
    '-d',
    `txznet://com.txznet.txz/${CALL_EVENT_RAW[normalizedEvent]}${suffix}`
  ]
}

export function parsePS(output: string): ProcessInfo[] {
  const result: ProcessInfo[] = []

  for (const rawLine of output.split(/\r?\n/)) {
    const line = rawLine.trim()
    if (!line) continue
    const fields = line.split(/\s+/)
    if (fields.length < 2) continue
    if (fields[0].toUpperCase() === 'USER' || fields[0].toUpperCase() === 'PID') {
      continue
    }

    if (fields.length === 2 && /^\d+$/.test(fields[0])) {
      result.push({
        user: '',
        pid: fields[0],
        ppid: '',
        virtualSize: '',
        residentSize: '',
        name: fields[1]
      })
      continue
    }

    if (fields.length >= 6 && /^\d+$/.test(fields[1])) {
      result.push({
        user: fields[0],
        pid: fields[1],
        ppid: fields[2],
        virtualSize: fields[3],
        residentSize: fields[4],
        name: fields[fields.length - 1]
      })
    }
  }

  const pidValue = (pid: string): number => {
    const value = Number(pid)
    return Number.isInteger(value) ? value : Number.MAX_SAFE_INTEGER
  }

  return result.sort((left, right) => {
    if (left.name === right.name) {
      return pidValue(left.pid) - pidValue(right.pid)
    }
    return left.name.localeCompare(right.name, undefined, {
      numeric: true,
      sensitivity: 'base'
    })
  })
}

export const parsePSOutput = parsePS

export function applicationPackage(name: string): string {
  return name.split(':', 1)[0] ?? name
}

export function isApplicationProcess(process: ProcessInfo): boolean {
  return process.name.includes('.') && !process.name.startsWith('[')
}

export type DateTimeLike = Date | string | number

export interface VoiceHistoryLike {
  text: string
  useCount: number
  lastUsed: DateTimeLike
  isFavorite: boolean
}

function timeValue(value: DateTimeLike): number {
  if (value instanceof Date) return value.getTime()
  if (typeof value === 'number') return value
  return Date.parse(value)
}

export function updateVoiceHistory<T extends VoiceHistoryLike>(
  entries: T[],
  text: string,
  now: DateTimeLike = new Date(),
  limit = 50
): T[] {
  const value = text.trim()
  if (!value) return entries

  const updated = [...entries]
  const index = updated.findIndex((entry) => entry.text === value)
  if (index >= 0) {
    updated[index] = {
      ...updated[index],
      useCount: updated[index].useCount + 1,
      lastUsed: now
    }
  } else {
    updated.push({
      text: value,
      useCount: 1,
      lastUsed: now,
      isFavorite: false
    } as T)
  }

  const sorted = updated.sort((left, right) => {
    if (left.isFavorite !== right.isFavorite) return left.isFavorite ? -1 : 1
    return timeValue(right.lastUsed) - timeValue(left.lastUsed)
  })
  const favorites = sorted.filter((entry) => entry.isFavorite)
  const others = sorted.filter((entry) => !entry.isFavorite)
  return [...favorites, ...others.slice(0, Math.max(0, limit - favorites.length))]
}

export function toggleVoiceFavorite<T extends VoiceHistoryLike>(
  entries: T[],
  text: string,
  now: DateTimeLike = new Date()
): T[] {
  const value = text.trim()
  if (!value) return entries

  const updated = [...entries]
  const index = updated.findIndex((entry) => entry.text === value)
  if (index >= 0) {
    updated[index] = {
      ...updated[index],
      isFavorite: !updated[index].isFavorite
    }
  } else {
    updated.push({
      text: value,
      useCount: 0,
      lastUsed: now,
      isFavorite: true
    } as T)
  }

  return updated.sort((left, right) => {
    if (left.isFavorite !== right.isFavorite) return left.isFavorite ? -1 : 1
    return timeValue(right.lastUsed) - timeValue(left.lastUsed)
  })
}

export function micMuteAppModeArgs(
  packageName: string,
  targetSerial: string | null,
  appOpsMode: string
): string[] {
  if (!targetSerial) return []
  const packageValue = packageName.trim()
  if (!packageValue || /\s/u.test(packageValue)) return []
  return [
    '-s',
    targetSerial,
    'shell',
    'cmd',
    'appops',
    'set',
    '--user',
    '0',
    '--uid',
    packageValue,
    'RECORD_AUDIO',
    appOpsMode
  ]
}

export function micMuteArgs(
  mode: MicMuteMode,
  packageName: string,
  targetSerial: string | null,
  enabled: boolean
): string[] {
  if (!targetSerial) return []
  if (mode === 'app') {
    return micMuteAppModeArgs(
      packageName,
      targetSerial,
      enabled ? 'ignore' : 'default'
    )
  }
  return [
    '-s',
    targetSerial,
    'shell',
    'cmd',
    'sensor_privacy',
    enabled ? 'enable' : 'disable',
    '0',
    'microphone'
  ]
}

export function micMuteQueryArgs(
  mode: MicMuteMode,
  packageName: string,
  targetSerial: string | null
): string[] {
  if (mode !== 'app' || !targetSerial) return []
  const packageValue = packageName.trim()
  if (!packageValue || /\s/u.test(packageValue)) return []
  return [
    '-s',
    targetSerial,
    'shell',
    'cmd',
    'appops',
    'get',
    '--user',
    '0',
    '--uid',
    packageValue,
    'RECORD_AUDIO'
  ]
}

export function parseAppOpsRecordAudioMode(output: string): string | null {
  for (const rawLine of output.split(/\r?\n/)) {
    const line = rawLine.trim()
    const index = line.indexOf('RECORD_AUDIO:')
    if (index < 0) continue
    const rest = line.slice(index + 'RECORD_AUDIO:'.length).trim()
    const mode = rest.split(/[ \t;]+/).filter(Boolean)[0]
    if (mode) return mode.toLowerCase()
  }
  return null
}

export function micMuteModeBlocksMic(mode: string | null): boolean {
  if (mode === null) return false
  return mode === 'ignore' || mode === 'deny'
}

export function parsePackageList(output: string): string[] {
  const packages = new Set<string>()
  for (const rawLine of output.split(/\r?\n/)) {
    const line = rawLine.trim()
    if (!line.startsWith('package:')) continue
    const packageName = line.slice('package:'.length)
    if (packageName) packages.add(packageName)
  }
  return [...packages].sort()
}

export function micMuteRecordMatchesDevice(
  appliedStableKey: string | null,
  currentStableKey: string | null
): boolean {
  if (appliedStableKey === null) return true
  if (currentStableKey === null) return false
  return appliedStableKey === currentStableKey
}

export function micMuteCovers(
  active: boolean,
  appliedMode: MicMuteMode | null,
  appliedPackage: string | null,
  packageName: string
): boolean {
  if (!active) return false
  const target = packageName.trim()
  if (appliedMode === 'device') return true
  if (appliedMode === 'app') {
    return appliedPackage === null || appliedPackage.trim() === target
  }
  return true
}

export function deviceToolBlockingReason(state: DeviceToolState): string {
  if (state.adbMissing) return 'ADB 不可用，请检查连接环境'
  if (state.busy) return '等待当前操作完成'
  if (state.targetSerial === null) {
    return state.selectedSerial === null
      ? '请先连接设备'
      : '设备已离线，连接后自动选择可用设备'
  }
  return ''
}

export function broadcastBlockingReason(state: BroadcastBlockingState): string {
  const toolReason = deviceToolBlockingReason(state)
  if (toolReason) return toolReason
  if (state.voiceText.trim() === '') return '请输入指令内容'
  if (state.broadcastAction.trim() === '') return 'Action 不能为空'
  if (state.uriTemplate.trim() === '') return 'URI 模板不能为空'
  return ''
}

export function micMuteBlockingReason(state: MicMuteBlockingState): string {
  if (state.adbMissing) return 'ADB 不可用，请检查连接环境'
  if (state.busy) return '等待当前操作完成'
  if (state.enabling && state.virtualMicActive) {
    return '虚拟麦克风运行中，请先停止虚拟麦克风再开启麦克风静音'
  }
  if (!state.targetSerial) {
    return state.selectedSerial === null
      ? '需要先在左侧选中一台在线设备'
      : '设备已离线，请重新连接或选择其他设备'
  }
  if (
    !state.enabling &&
    state.active &&
    state.appliedStableKey !== null &&
    !micMuteRecordMatchesDevice(state.appliedStableKey, state.currentStableKey)
  ) {
    return `静音记录属于另一台设备（${state.appliedStableKey}），请先切回该设备`
  }
  if (state.enabling && state.mode === 'app') {
    const packageName = state.packageName.trim()
    if (!packageName) return '单应用静音需要填写应用包名'
    if (/\s/u.test(packageName)) return '应用包名不能包含空白字符'
  }
  return ''
}

export function isVoiceFavorite(
  entries: VoiceHistoryEntry[],
  text: string
): boolean {
  const value = text.trim()
  return entries.some((entry) => entry.text === value && entry.isFavorite)
}

export const AndroidProcess = {
  parsePS,
  applicationPackage,
  isApplication: isApplicationProcess
}

export const TXZQuickAction = {
  args: quickActionArgs,
  all: QUICK_ACTIONS
}

export const RemoteKey = {
  args: remoteKeyArgs,
  all: REMOTE_KEYS
}

export const TXZCallCommand = {
  args: callEventArgs
}

export const VoiceHistory = {
  updated: updateVoiceHistory
}

