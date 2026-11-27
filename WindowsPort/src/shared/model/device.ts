import type { AdbDevice, DeviceScreenState } from '../domain'

export type { AdbDevice, DeviceScreenState } from '../domain'

export function isOnline(device: AdbDevice): boolean {
  return device.state === 'device'
}

export function isWireless(device: AdbDevice): boolean {
  return device.serial.includes(':') || device.serial.endsWith('_adb-tls-connect._tcp')
}

export function displayName(device: AdbDevice): string {
  const raw = device.model ?? device.device ?? device.product ?? device.serial
  return raw.replaceAll('_', ' ')
}

export function secondaryName(device: AdbDevice): string {
  const parts: string[] = []
  if (device.product) parts.push(device.product)
  if (device.device && device.device !== device.product) parts.push(device.device)
  if (device.transportId) parts.push(`t${device.transportId}`)
  return parts.length > 0 ? parts.join('，') : device.serial
}

export function stableKey(device: AdbDevice): string {
  const modelName = device.model ?? device.product ?? ''
  const codename = device.device ?? ''
  if (modelName === '' && codename === '') return `serial:${device.serial}`
  return `${codename}|${modelName}`
}

function longField(token: string): { key: string; value: string } | null {
  const match = /^(\p{L}[\p{L}\p{N}_]*):(.*)$/u.exec(token)
  if (!match) return null
  return { key: match[1], value: match[2] }
}

export function parseAdbDevices(output: string): AdbDevice[] {
  const result: AdbDevice[] = []

  for (const rawLine of output.split(/\r?\n/)) {
    if (rawLine === '' || rawLine.startsWith('List of devices')) continue
    const tokens = rawLine.split(/[ \t]+/).filter(Boolean)
    if (tokens.length < 2) continue

    const info = new Map<string, string>()
    let end = tokens.length
    while (end > 0) {
      const field = longField(tokens[end - 1])
      if (!field) break
      info.set(field.key, field.value)
      end -= 1
    }

    if (end < 2) continue
    const state = tokens[end - 1]
    const serial = tokens.slice(0, end - 1).join(' ')
    if (!serial) continue

    result.push({
      serial,
      state,
      product: info.get('product') ?? null,
      model: info.get('model') ?? null,
      device: info.get('device') ?? null,
      transportId: info.get('transport_id') ?? null
    })
  }

  return result
}

export function resolveTargetSerial(
  devices: AdbDevice[],
  selectedSerial: string | null
): string | null {
  if (selectedSerial !== null) {
    const selected = devices.find((device) => device.serial === selectedSerial)
    return selected && isOnline(selected) ? selected.serial : null
  }
  return devices.find(isOnline)?.serial ?? null
}

export function autoSelectedSerial(
  devices: AdbDevice[],
  selectedSerial: string | null,
  preservingStableKey: string | null = null
): string | null {
  if (preservingStableKey !== null) {
    const matching = devices.find(
      (device) => stableKey(device) === preservingStableKey && isOnline(device)
    )
    return matching ? matching.serial : selectedSerial
  }

  if (selectedSerial !== null) {
    const selected = devices.find((device) => device.serial === selectedSerial)
    if (selected && isOnline(selected)) return selectedSerial
  }
  return devices.find(isOnline)?.serial ?? null
}

export function reconciledSelection(
  devices: AdbDevice[],
  selectedSerial: string | null,
  selectedStableKey: string | null
): string | null {
  if (selectedSerial === null) return null
  if (devices.some((device) => device.serial === selectedSerial)) return selectedSerial
  if (selectedStableKey === null) return selectedSerial

  const matches = devices.filter((device) => stableKey(device) === selectedStableKey)
  return matches.length === 1 ? matches[0].serial : selectedSerial
}

function boolValueNamedInLine(line: string, key: string): boolean | null {
  const index = line.indexOf(key)
  if (index < 0) return null

  let cursor = index + key.length
  while (line[cursor] === ' ' || line[cursor] === '\t') cursor += 1
  if (line[cursor] !== '=') return null
  cursor += 1
  while (line[cursor] === ' ' || line[cursor] === '\t') cursor += 1

  const tail = line.slice(cursor)
  if (tail.startsWith('true')) return true
  if (tail.startsWith('false')) return false
  return null
}

function boolValueNamed(text: string, key: string): boolean | null {
  for (const line of text.split(/\r?\n/)) {
    const value = boolValueNamedInLine(line, key)
    if (value !== null) return value
  }
  return null
}

function boolValueAfterMarker(
  text: string,
  key: string,
  marker: string
): boolean | null {
  const markerIndex = text.indexOf(marker)
  if (markerIndex < 0) return null

  const tail = text.slice(markerIndex + marker.length)
  for (const line of tail.split(/\r?\n/).slice(0, 40)) {
    const value = boolValueNamedInLine(line, key)
    if (value !== null) return value
  }
  return null
}

function stringValueNamed(text: string, key: string): string | null {
  for (const line of text.split(/\r?\n/)) {
    const index = line.indexOf(key)
    if (index < 0) continue

    let cursor = index + key.length
    while (line[cursor] === ' ' || line[cursor] === '\t') cursor += 1
    if (line[cursor] !== '=') continue
    cursor += 1
    while (line[cursor] === ' ' || line[cursor] === '\t') cursor += 1

    const match = /^\S+/.exec(line.slice(cursor))
    if (match) return match[0].toLowerCase()
  }
  return null
}

export function parseDeviceScreenState(dump: string): DeviceScreenState {
  const lockedSignals = [
    boolValueNamed(dump, 'mDreamingLockscreen'),
    boolValueNamed(dump, 'isKeyguardShowing'),
    boolValueAfterMarker(dump, 'showing', 'KeyguardServiceDelegate'),
    boolValueAfterMarker(dump, 'mIsShowing', 'KeyguardStateMonitor')
  ]
  if (lockedSignals.includes(true)) return 'locked'

  const screenOff =
    boolValueNamed(dump, 'mIsScreenOn') === false ||
    stringValueNamed(dump, 'screenState') === 'screen_state_off' ||
    dump.includes('mWakefulness=Asleep') ||
    dump.includes('mWakefulness=Dozing')

  return screenOff ? 'screenOff' : 'unlocked'
}

export const deviceDisplayName = displayName
export const deviceStableKey = stableKey
export const deviceSecondary = secondaryName
export const parseDevices = parseAdbDevices
export const AdbDeviceModel = {
  parse: parseAdbDevices,
  displayName,
  stableKey,
  isOnline,
  isWireless
}

