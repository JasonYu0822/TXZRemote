import type {
  MockLocationCoordinate,
  MockLocationPlace,
  MockLocationProvider
} from '../domain'

export type { MockLocationCoordinate, MockLocationPlace, MockLocationProvider } from '../domain'

export interface StoredMockLocationState {
  provider: MockLocationProvider
  place: MockLocationPlace
  accuracy: number
  serial: string | null
  locationEnabledOriginally: boolean | null
  mockLocationAppOpsOriginally: string | null
  providerRemoved: boolean | null
  updatedAt: Date | string | number
}

export function isValidCoordinate(coordinate: MockLocationCoordinate): boolean {
  return (
    Number.isFinite(coordinate.latitude) &&
    Number.isFinite(coordinate.longitude) &&
    coordinate.latitude >= -90 &&
    coordinate.latitude <= 90 &&
    coordinate.longitude >= -180 &&
    coordinate.longitude <= 180
  )
}

export function formatCoordinate(coordinate: MockLocationCoordinate): string {
  return `${coordinate.latitude.toFixed(7)},${coordinate.longitude.toFixed(7)}`
}

export function formatAccuracy(accuracy: number): string {
  return accuracy.toFixed(1)
}

export function isValidAccuracy(accuracy: number): boolean {
  return Number.isFinite(accuracy) && accuracy >= 1 && accuracy <= 1_000
}

export function placeId(place: MockLocationPlace): string {
  return `${place.name}|${formatCoordinate(place.coordinate)}`
}

export const MOCK_LOCATION_DEFAULT_PROVIDER: MockLocationProvider = 'gps'
export const MOCK_LOCATION_DEFAULT_ACCURACY = 5

export function providerTitle(provider: MockLocationProvider): string {
  return provider === 'gps' ? 'GPS' : '融合定位'
}

export function providerDetail(provider: MockLocationProvider): string {
  return provider === 'gps'
    ? '优先兼容 LocationManager 的 GPS 监听'
    : '部分应用只监听 fused location'
}

export function androidVersionSupportsTestProvider(output: string): boolean {
  const match = /\d+/.exec(output)
  if (!match) return true
  return Number(match[0]) >= 31
}

function shellPrefix(serial: string): string[] | null {
  const value = serial.trim()
  return value ? ['-s', value, 'shell'] : null
}

export function isLocationEnabledArgs(serial: string): string[] {
  const prefix = shellPrefix(serial)
  return prefix ? [...prefix, 'cmd', 'location', 'is-location-enabled'] : []
}

export function setLocationEnabledArgs(serial: string, enabled: boolean): string[] {
  const prefix = shellPrefix(serial)
  return prefix
    ? [...prefix, 'cmd', 'location', 'set-location-enabled', enabled ? 'true' : 'false']
    : []
}

export function appOpsGetArgs(serial: string): string[] {
  const prefix = shellPrefix(serial)
  return prefix ? [...prefix, 'appops', 'get', '2000', 'android:mock_location'] : []
}

export function appOpsSetArgs(serial: string, mode: string): string[] {
  const prefix = shellPrefix(serial)
  const trimmedMode = mode.trim()
  if (!prefix || !trimmedMode || /\s/u.test(trimmedMode)) return []
  return [...prefix, 'appops', 'set', '2000', 'android:mock_location', trimmedMode]
}

function providerCommand(
  serial: string,
  action: string,
  provider: MockLocationProvider,
  trailing: string[] = []
): string[] {
  const prefix = shellPrefix(serial)
  return prefix
    ? [...prefix, 'cmd', 'location', 'providers', action, provider, ...trailing]
    : []
}

export function addTestProviderArgs(
  serial: string,
  provider: MockLocationProvider
): string[] {
  return providerCommand(serial, 'add-test-provider', provider)
}

export function setProviderEnabledArgs(
  serial: string,
  provider: MockLocationProvider,
  enabled: boolean
): string[] {
  return providerCommand(serial, 'set-test-provider-enabled', provider, [
    enabled ? 'true' : 'false'
  ])
}

export function setProviderLocationArgs(
  serial: string,
  provider: MockLocationProvider,
  coordinate: MockLocationCoordinate,
  accuracy: number
): string[] {
  if (!isValidCoordinate(coordinate) || !isValidAccuracy(accuracy)) return []
  return providerCommand(serial, 'set-test-provider-location', provider, [
    '--location',
    formatCoordinate(coordinate),
    '--accuracy',
    formatAccuracy(accuracy)
  ])
}

export function removeTestProviderArgs(
  serial: string,
  provider: MockLocationProvider
): string[] {
  return providerCommand(serial, 'remove-test-provider', provider)
}

export function parseLocationEnabled(output: string): boolean | null {
  const token = output.trim().split(/\s+/)[0]?.toLowerCase()
  if (token === 'true') return true
  if (token === 'false') return false
  return null
}

export function parseMockLocationAppOpsMode(output: string): string | null {
  for (const rawLine of output.split(/\r?\n/)) {
    const line = rawLine.trim()
    const index = line.indexOf('MOCK_LOCATION:')
    if (index < 0) continue
    const rest = line.slice(index + 'MOCK_LOCATION:'.length).trim()
    const mode = rest.split(/[ \t;]+/).filter(Boolean)[0]
    if (mode) return mode.toLowerCase()
  }
  return null
}

export function outputIndicatesMissingProvider(output: string): boolean {
  const lower = output.toLowerCase()
  return [
    'unknown provider',
    'provider not found',
    'no such provider',
    'cannot find provider',
    'provider does not exist'
  ].some((marker) => lower.includes(marker))
}

export function mapKitToWGS84(
  coordinate: MockLocationCoordinate
): MockLocationCoordinate {
  return coordinate
}

export function wgs84ToMapKit(
  coordinate: MockLocationCoordinate
): MockLocationCoordinate {
  return coordinate
}

export class MockLocationAddressLookupState {
  private generationValue = 0
  private resolvingValue = false

  get resolving(): boolean {
    return this.resolvingValue
  }

  begin(): number {
    this.generationValue += 1
    this.resolvingValue = true
    return this.generationValue
  }

  cancel(): void {
    this.generationValue += 1
    this.resolvingValue = false
  }

  finish(requestGeneration: number): boolean {
    if (requestGeneration !== this.generationValue) return false
    this.resolvingValue = false
    return true
  }
}

export function mockLocationBlocksTargetSwitch(input: {
  active: boolean
  cleanupPending: boolean
  protectedStableKey: string | null
  currentSerial: string | null
  requestedSerial: string
  requestedStableKey?: string | null
}): boolean {
  if (
    !input.active &&
    !input.cleanupPending &&
    input.protectedStableKey === null
  ) {
    return false
  }
  if (
    input.protectedStableKey !== null &&
    input.requestedStableKey === input.protectedStableKey
  ) {
    return false
  }
  return input.requestedSerial !== input.currentSerial
}

export function mockLocationProtectedStableKey(input: {
  active: boolean
  cleanupPending: boolean
  selectedStableKey: string | null
  appliedStableKey: string | null
  storedStableKeys: Set<string> | string[]
}): string | null {
  const stored = new Set(input.storedStableKeys)
  if (input.appliedStableKey !== null && stored.has(input.appliedStableKey)) {
    return input.appliedStableKey
  }
  if (input.selectedStableKey !== null && stored.has(input.selectedStableKey)) {
    return input.selectedStableKey
  }
  if (input.active || input.cleanupPending) {
    return input.appliedStableKey ?? input.selectedStableKey
  }
  return stored.size === 1 ? [...stored][0] : null
}

export function makeMockLocationPlace(
  name: string,
  address: string,
  coordinate: MockLocationCoordinate
): MockLocationPlace {
  return { name, address, coordinate }
}

export const MockLocationADB = {
  androidVersionSupportsTestProvider,
  isLocationEnabledArgs,
  setLocationEnabledArgs,
  appOpsGetArgs,
  appOpsSetArgs,
  addTestProviderArgs,
  setProviderEnabledArgs,
  setProviderLocationArgs,
  removeTestProviderArgs,
  parseLocationEnabled,
  parseMockLocationAppOpsMode,
  outputIndicatesMissingProvider
}

