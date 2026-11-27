import { describe, expect, it } from 'vitest'
import type { AdbDevice } from '../domain'
import {
  autoSelectedSerial,
  displayName,
  isOnline,
  isWireless,
  parseAdbDevices,
  parseDeviceScreenState,
  reconciledSelection,
  resolveTargetSerial,
  secondaryName,
  stableKey
} from './device'

function device(serial: string, state: string): AdbDevice {
  return {
    serial,
    state,
    product: 'product',
    model: 'model',
    device: 'device',
    transportId: '1'
  }
}

describe('AdbDevice model', () => {
  it('preserves mDNS serial spaces and long fields', () => {
    const parsed = parseAdbDevices(
      [
        'List of devices attached',
        'adb-e984fe62-IFaVzt (2)._adb-tls-connect._tcp device product:sheng model:24018RPACC device:sheng transport_id:1',
        ''
      ].join('\n')
    )
    expect(parsed).toEqual([
      {
        serial: 'adb-e984fe62-IFaVzt (2)._adb-tls-connect._tcp',
        state: 'device',
        product: 'sheng',
        model: '24018RPACC',
        device: 'sheng',
        transportId: '1'
      }
    ])
    expect(parsed[0] && isOnline(parsed[0])).toBe(true)
    expect(parsed[0] && isWireless(parsed[0])).toBe(true)
    expect(displayName(parsed[0])).toBe('24018RPACC')
    expect(stableKey(parsed[0])).toBe('sheng|24018RPACC')
    expect(secondaryName(parsed[0])).toBe('sheng，t1')
  })

  it('does not treat a TCP serial as a long field', () => {
    const parsed = parseAdbDevices(
      'List of devices attached\n192.168.41.131:42455 device product:sheng model:24018RPACC device:sheng transport_id:3\n'
    )
    expect(parsed[0]).toMatchObject({
      serial: '192.168.41.131:42455',
      state: 'device',
      transportId: '3'
    })
  })

  it('parses serials without long fields', () => {
    const parsed = parseAdbDevices(
      'List of devices attached\nemulator-5554\toffline\n'
    )
    expect(parsed[0]).toMatchObject({
      serial: 'emulator-5554',
      state: 'offline',
      product: null,
      model: null,
      device: null,
      transportId: null
    })
    expect(parseAdbDevices('List of devices attached\n\n')).toEqual([])
  })

  it('keeps stable identity when the wireless channel changes', () => {
    const oldDevice = {
      ...device('adb-abc._adb-tls-connect._tcp', 'device'),
      product: 'sheng',
      model: '24018RPACC',
      device: 'sheng',
      transportId: '1'
    }
    const newDevice = {
      ...oldDevice,
      serial: 'adb-abc (2)._adb-tls-connect._tcp'
    }
    expect(stableKey(oldDevice)).toBe(stableKey(newDevice))
    expect(reconciledSelection([newDevice], oldDevice.serial, stableKey(oldDevice))).toBe(
      newDevice.serial
    )
    expect(reconciledSelection([oldDevice, newDevice], oldDevice.serial, stableKey(oldDevice))).toBe(
      oldDevice.serial
    )
    expect(
      reconciledSelection(
        [newDevice, { ...newDevice, serial: 'twin', transportId: '2' }],
        oldDevice.serial,
        stableKey(oldDevice)
      )
    ).toBe(oldDevice.serial)
  })

  it('resolves and auto-selects targets with offline protection', () => {
    const phone = device('phone', 'device')
    const pad = device('pad', 'device')
    const offlinePhone = device('phone', 'offline')

    expect(resolveTargetSerial([phone, pad], null)).toBe('phone')
    expect(resolveTargetSerial([phone, pad], 'pad')).toBe('pad')
    expect(resolveTargetSerial([offlinePhone, pad], 'phone')).toBeNull()
    expect(resolveTargetSerial([pad], 'phone')).toBeNull()
    expect(autoSelectedSerial([offlinePhone, pad], 'phone')).toBe('pad')
    expect(autoSelectedSerial([offlinePhone], 'phone')).toBeNull()
    expect(autoSelectedSerial([phone, pad], null, stableKey(phone))).toBe('phone')
    const differentDevice = {
      ...pad,
      serial: 'other',
      product: 'other',
      model: 'other_model',
      device: 'other'
    }
    expect(
      autoSelectedSerial([differentDevice], phone.serial, stableKey(phone))
    ).toBe(phone.serial)
  })

  it('parses locked, unlocked, and screen-off dumpsys data', () => {
    const locked = `
      KeyguardServiceDelegate
        showing=true
      mDreamingLockscreen=true
      isKeyguardShowing=true
    `
    const unlocked = `
      KeyguardServiceDelegate
        showing=false
      KeyguardStateMonitor
        mIsShowing=false
      mDreamingLockscreen=false
      isKeyguardShowing=false
    `
    const screenOff = `
      KeyguardServiceDelegate
        showing=false
      screenState=SCREEN_STATE_OFF
      KeyguardStateMonitor
        mIsShowing=false
      mDreamingLockscreen=false
      isKeyguardShowing=false
    `
    expect(parseDeviceScreenState(locked)).toBe('locked')
    expect(parseDeviceScreenState(unlocked)).toBe('unlocked')
    expect(parseDeviceScreenState(screenOff)).toBe('screenOff')
    expect(parseDeviceScreenState('mWakefulness=Asleep')).toBe('screenOff')
  })
})

