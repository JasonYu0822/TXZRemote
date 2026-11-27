import type {
  VirtualMicCapabilities,
  VirtualMicRoutingState
} from '../domain'

export type {
  VirtualMicCapabilities,
  VirtualMicRoutingState
} from '../domain'

export interface VirtualMicRecord {
  session: number
  device: string
  state: string
}

export function parseVirtualMicSDK(output: string): number | null {
  const match = /\d+/.exec(output)
  return match ? Number(match[0]) : null
}

export const parseSDK = parseVirtualMicSDK

export function parseShellUid(output: string): number | null {
  const index = output.indexOf('uid=')
  if (index < 0) return null
  const match = /^\d+/.exec(output.slice(index + 'uid='.length))
  return match ? Number(match[0]) : null
}

export function shellHasModifyAudioRouting(dump: string): boolean {
  const lower = dump.toLowerCase()
  for (const line of lower.split('\n')) {
    if (!line.includes('modify_audio_routing')) continue
    if (line.includes('granted=true')) return true
    if (line.includes('granted=false')) continue
  }

  let searchStart = 0
  while (true) {
    const index = lower.indexOf('modify_audio_routing', searchStart)
    if (index < 0) break
    const start = index + 'modify_audio_routing'.length
    const window = lower.slice(start, start + 240)
    const next = window.indexOf('android.permission.')
    const beforeNext = next >= 0 ? window.slice(0, next) : window
    if (beforeNext.includes('granted=true')) return true
    searchStart = index + 'modify_audio_routing'.length
  }
  return false
}

export function hasRemoteSubmix(dump: string): boolean {
  const lower = dump.toLowerCase()
  return [
    'r_submix',
    'remote_submix',
    'remote submix',
    'audio_device_in_remote_submix'
  ].some((marker) => lower.includes(marker))
}

export function parseTargetUid(dump: string): number | null {
  const lower = dump.toLowerCase()
  const index = lower.indexOf('userid=')
  if (index < 0) return null
  const match = /^[ \t]*(\d+)/.exec(lower.slice(index + 'userid='.length))
  return match ? Number(match[1]) : null
}

export function targetIsInstalled(dump: string): boolean {
  const lower = dump.toLowerCase()
  if (
    lower.includes('unable to find package') ||
    lower.includes('unknown package') ||
    lower.includes('package not found')
  ) {
    return false
  }
  return lower.includes('package [') || lower.includes('versionname=')
}

export function canInject(capabilities: VirtualMicCapabilities): boolean {
  return (
    capabilities.sdkInt >= 33 &&
    capabilities.shellHasRouting &&
    capabilities.hasRemoteSubmix &&
    capabilities.targetInstalled &&
    (capabilities.targetUid ?? 0) > 0
  )
}

export function capabilityFailureReason(
  capabilities: VirtualMicCapabilities
): string | null {
  if (capabilities.sdkInt < 33) {
    return `目标设备是 Android ${capabilities.release}（SDK ${capabilities.sdkInt}）；AudioPolicy 注入需要 Android 13+`
  }
  if (!capabilities.shellHasRouting) {
    return 'adb shell 没有 MODIFY_AUDIO_ROUTING；该 ROM 可能裁剪了 com.android.shell 的权限'
  }
  if (!capabilities.hasRemoteSubmix) {
    return '设备没有 r_submix / remote submix 音频模块，AudioPolicy 无法建立虚拟输入'
  }
  if (!capabilities.targetInstalled) {
    return '目标包未安装，或 dumpsys package 读不到它'
  }
  if ((capabilities.targetUid ?? 0) <= 0) {
    return '读不到目标应用 UID'
  }
  return null
}

export function isRemoteSubmix(record: VirtualMicRecord): boolean {
  return record.device.includes('AUDIO_DEVICE_IN_REMOTE_SUBMIX')
}

export function isActiveRecord(record: VirtualMicRecord): boolean {
  return record.state === 'Active'
}

export function recordDeviceName(record: VirtualMicRecord): string {
  return record.device.split(',', 1)[0] ?? ''
}

export function routingShortDevice(device: string): string {
  return device.split(',', 1)[0] ?? ''
}

export function parseRoutingRecords(
  dump: string,
  uid: number
): VirtualMicRecord[] {
  const inputsIndex = dump.indexOf('Inputs (')
  if (inputsIndex < 0) return []
  const afterInputs = dump.slice(inputsIndex + 'Inputs ('.length)
  const totalEffectsIndex = afterInputs.indexOf('Total Effects')
  const section =
    totalEffectsIndex >= 0 ? afterInputs.slice(0, totalEffectsIndex) : afterInputs

  let device = 'UNKNOWN'
  const records: VirtualMicRecord[] = []
  for (const rawLine of section.split('\n')) {
    const line = rawLine.trim()
    if (line.includes('Port ID:') && line.includes('; 0x')) {
      device = 'UNKNOWN'
    }

    const devicesIndex = line.indexOf('Devices: ')
    if (devicesIndex >= 0) {
      device = line.slice(devicesIndex + 'Devices: '.length).trim()
      continue
    }

    const sessionMarker = 'Session ID: '
    const uidMarker = '; uid '
    const stateMarker = '; State: '
    const sessionIndex = line.indexOf(sessionMarker)
    const uidIndex = line.indexOf(uidMarker)
    const stateIndex = line.indexOf(stateMarker)
    if (sessionIndex < 0 || uidIndex < 0 || stateIndex < 0 || uidIndex < sessionIndex) {
      continue
    }

    const parsedUid = Number(
      line.slice(uidIndex + uidMarker.length, stateIndex).trim()
    )
    if (parsedUid !== uid) continue

    const sessionText = line
      .slice(sessionIndex + sessionMarker.length, uidIndex)
      .replace(/^[ ;]+|[ ;]+$/g, '')
    const session = Number(sessionText)
    if (!Number.isInteger(session)) continue

    const state = line.slice(stateIndex + stateMarker.length).trim()
    records.push({ session, device, state })
  }
  return records
}

export function routingStateFromRecords(
  records: VirtualMicRecord[]
): VirtualMicRoutingState {
  const activeSubmix = records.find(
    (record) => isRemoteSubmix(record) && isActiveRecord(record)
  )
  if (activeSubmix) {
    return { kind: 'submix', device: activeSubmix.device, active: true }
  }

  const active = records.find(isActiveRecord)
  if (active) {
    return { kind: 'physical', device: active.device }
  }

  const submix = records.find(isRemoteSubmix)
  if (submix) {
    return { kind: 'submix', device: submix.device, active: false }
  }

  if (records.length > 0) {
    return { kind: 'physical', device: records[0].device }
  }
  return { kind: 'noRecord' }
}

export const stateFromRecords = routingStateFromRecords
export const recordsFromPolicyDump = parseRoutingRecords

export function routingText(state: VirtualMicRoutingState): string {
  switch (state.kind) {
    case 'unknown':
      return '等待检查录音来源'
    case 'noRecord':
      return '等待目标应用录音'
    case 'physical':
      return `物理麦克风  ${routingShortDevice(state.device)}`
    case 'submix':
      return state.active
        ? '虚拟输入正在录音'
        : `虚拟输入已就绪，等待录音（${routingShortDevice(state.device)}）`
  }
}

export function sensorPrivacyArgs(serial: string, enabled: boolean): string[] {
  const value = serial.trim()
  if (!value) return []
  return [
    '-s',
    value,
    'shell',
    'cmd',
    'sensor_privacy',
    enabled ? 'enable' : 'disable',
    '0',
    'microphone'
  ]
}

export function virtualMicCapabilityCommands(
  serial: string,
  targetPackage: string
): {
  sdk: string[]
  release: string[]
  shellPackage: string[]
  audioPolicy: string[]
  targetPackage: string[]
  id: string[]
  submixLib32: string[]
  submixLib64: string[]
  permissionCheck: string[]
} {
  const prefix = ['-s', serial, 'shell']
  return {
    sdk: [...prefix, 'getprop', 'ro.build.version.sdk'],
    release: [...prefix, 'getprop', 'ro.build.version.release'],
    shellPackage: [...prefix, 'dumpsys', 'package', 'com.android.shell'],
    audioPolicy: [...prefix, 'dumpsys', 'media.audio_policy'],
    targetPackage: [...prefix, 'dumpsys', 'package', targetPackage],
    id: [...prefix, 'id'],
    submixLib32: [...prefix, 'ls', '/vendor/lib/hw/audio.r_submix.default.so'],
    submixLib64: [...prefix, 'ls', '/vendor/lib64/hw/audio.r_submix.default.so'],
    permissionCheck: [
      ...prefix,
      'pm',
      'check-permission',
      'android.permission.MODIFY_AUDIO_ROUTING',
      'com.android.shell'
    ]
  }
}

export const VirtualMicCapabilityParser = {
  parseSDK: parseVirtualMicSDK,
  parseShellUid,
  shellHasModifyAudioRouting,
  hasRemoteSubmix,
  parseTargetUid,
  targetIsInstalled
}

export const VirtualMicRoutingParser = {
  records: parseRoutingRecords,
  state: routingStateFromRecords
}

