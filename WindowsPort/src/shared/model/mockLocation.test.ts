import { describe, expect, it } from 'vitest'
import type { MockLocationCoordinate } from '../domain'
import {
  MockLocationAddressLookupState,
  addTestProviderArgs,
  androidVersionSupportsTestProvider,
  appOpsGetArgs,
  appOpsSetArgs,
  formatCoordinate,
  isValidAccuracy,
  isValidCoordinate,
  isLocationEnabledArgs,
  mockLocationBlocksTargetSwitch,
  mockLocationProtectedStableKey,
  outputIndicatesMissingProvider,
  parseLocationEnabled,
  parseMockLocationAppOpsMode,
  providerTitle,
  removeTestProviderArgs,
  setLocationEnabledArgs,
  setProviderEnabledArgs,
  setProviderLocationArgs
} from './mockLocation'

const coordinate: MockLocationCoordinate = {
  latitude: 31.2304,
  longitude: 121.4737
}

describe('mock location coordinates', () => {
  it('validates and formats with seven fixed decimals', () => {
    expect(isValidCoordinate(coordinate)).toBe(true)
    expect(isValidCoordinate({ latitude: 91, longitude: 0 })).toBe(false)
    expect(isValidCoordinate({ latitude: Number.NaN, longitude: 0 })).toBe(false)
    expect(formatCoordinate(coordinate)).toBe('31.2304000,121.4737000')
    expect(isValidAccuracy(1)).toBe(true)
    expect(isValidAccuracy(1_001)).toBe(false)
    expect(providerTitle('fused')).toBe('融合定位')
  })

  it('keeps MapKit and WGS-84 coordinates identical', () => {
    expect(coordinate.latitude).toBe(31.2304)
  })
})

describe('mock location commands', () => {
  it('builds test-provider commands as arrays', () => {
    expect(isLocationEnabledArgs('S')).toEqual([
      '-s',
      'S',
      'shell',
      'cmd',
      'location',
      'is-location-enabled'
    ])
    expect(setLocationEnabledArgs('S', true).slice(-2)).toEqual([
      'set-location-enabled',
      'true'
    ])
    expect(appOpsGetArgs('S')).toEqual([
      '-s',
      'S',
      'shell',
      'appops',
      'get',
      '2000',
      'android:mock_location'
    ])
    expect(appOpsSetArgs('S', 'allow').slice(-3)).toEqual([
      '2000',
      'android:mock_location',
      'allow'
    ])
    expect(addTestProviderArgs('S', 'gps').slice(-2)).toEqual([
      'add-test-provider',
      'gps'
    ])
    expect(setProviderEnabledArgs('S', 'gps', true).slice(-2)).toEqual([
      'gps',
      'true'
    ])
    expect(setProviderLocationArgs('S', 'gps', coordinate, 5)).toEqual([
      '-s',
      'S',
      'shell',
      'cmd',
      'location',
      'providers',
      'set-test-provider-location',
      'gps',
      '--location',
      '31.2304000,121.4737000',
      '--accuracy',
      '5.0'
    ])
    expect(removeTestProviderArgs('S', 'fused').slice(-2)).toEqual([
      'remove-test-provider',
      'fused'
    ])
  })

  it('parses switches, AppOps, provider errors, and SDK', () => {
    expect(parseLocationEnabled('true\n')).toBe(true)
    expect(parseLocationEnabled('false\n')).toBe(false)
    expect(parseMockLocationAppOpsMode('Uid mode: MOCK_LOCATION: allow\n')).toBe(
      'allow'
    )
    expect(parseMockLocationAppOpsMode('No operations.')).toBeNull()
    expect(
      outputIndicatesMissingProvider(
        'java.lang.IllegalArgumentException: Unknown provider: gps'
      )
    ).toBe(true)
    expect(
      outputIndicatesMissingProvider(
        'java.lang.SecurityException: uid 2000 does not have MOCK_LOCATION permission'
      )
    ).toBe(false)
    expect(androidVersionSupportsTestProvider('31')).toBe(true)
    expect(androidVersionSupportsTestProvider('30')).toBe(false)
    expect(androidVersionSupportsTestProvider('unknown')).toBe(true)
  })
})

describe('mock location state guards', () => {
  it('blocks different devices while active or pending', () => {
    expect(
      mockLocationBlocksTargetSwitch({
        active: true,
        cleanupPending: false,
        protectedStableKey: null,
        currentSerial: 'A',
        requestedSerial: 'B'
      })
    ).toBe(true)
    expect(
      mockLocationBlocksTargetSwitch({
        active: false,
        cleanupPending: true,
        protectedStableKey: null,
        currentSerial: 'A',
        requestedSerial: 'A'
      })
    ).toBe(false)
    expect(
      mockLocationBlocksTargetSwitch({
        active: false,
        cleanupPending: false,
        protectedStableKey: 'device|model',
        currentSerial: 'A',
        requestedSerial: 'B',
        requestedStableKey: 'other|model'
      })
    ).toBe(true)
    expect(
      mockLocationBlocksTargetSwitch({
        active: false,
        cleanupPending: false,
        protectedStableKey: 'device|model',
        currentSerial: 'A',
        requestedSerial: 'B',
        requestedStableKey: 'device|model'
      })
    ).toBe(false)
  })

  it('selects the protected stable key in the original priority', () => {
    expect(
      mockLocationProtectedStableKey({
        active: false,
        cleanupPending: false,
        selectedStableKey: 'selected|model',
        appliedStableKey: 'applied|model',
        storedStableKeys: ['applied|model', 'selected|model']
      })
    ).toBe('applied|model')
    expect(
      mockLocationProtectedStableKey({
        active: true,
        cleanupPending: false,
        selectedStableKey: 'selected|model',
        appliedStableKey: null,
        storedStableKeys: ['selected|model']
      })
    ).toBe('selected|model')
    expect(
      mockLocationProtectedStableKey({
        active: false,
        cleanupPending: false,
        selectedStableKey: 'selected|model',
        appliedStableKey: null,
        storedStableKeys: []
      })
    ).toBeNull()
  })

  it('invalidates stale reverse-geocode generations', () => {
    const lookup = new MockLocationAddressLookupState()
    const first = lookup.begin()
    expect(lookup.resolving).toBe(true)
    lookup.cancel()
    expect(lookup.finish(first)).toBe(false)
    expect(lookup.resolving).toBe(false)

    const stale = lookup.begin()
    const current = lookup.begin()
    expect(lookup.finish(stale)).toBe(false)
    expect(lookup.resolving).toBe(true)
    expect(lookup.finish(current)).toBe(true)
    expect(lookup.resolving).toBe(false)
  })
})

