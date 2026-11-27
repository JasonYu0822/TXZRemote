import { describe, expect, it } from 'vitest'
import {
  canInject,
  capabilityFailureReason,
  hasRemoteSubmix,
  parseRoutingRecords,
  parseShellUid,
  parseTargetUid,
  parseVirtualMicSDK,
  routingStateFromRecords,
  routingText,
  sensorPrivacyArgs,
  shellHasModifyAudioRouting,
  targetIsInstalled,
  virtualMicCapabilityCommands
} from './virtualMic'

describe('virtual mic capability parsing', () => {
  it('parses SDK, shell UID, routing permission, submix, UID, and install state', () => {
    expect(parseVirtualMicSDK('33\n')).toBe(33)
    expect(parseShellUid('uid=2000(shell) gid=2000(shell)')).toBe(2000)
    expect(
      shellHasModifyAudioRouting(
        'android.permission.MODIFY_AUDIO_ROUTING: granted=true, flags=0x0'
      )
    ).toBe(true)
    expect(
      shellHasModifyAudioRouting(
        'android.permission.MODIFY_AUDIO_ROUTING: granted=false, flags=0x0'
      )
    ).toBe(false)
    expect(hasRemoteSubmix('Module r_submix\naudio.r_submix.default')).toBe(true)
    expect(parseTargetUid('userId=10123\n')).toBe(10123)
    expect(
      targetIsInstalled('Package [com.txzing.voiceassistant] (abc):\n  userId=10123')
    ).toBe(true)
    expect(targetIsInstalled('Unable to find package: com.foo')).toBe(false)
  })

  it('requires Android 13, routing, r_submix, install, and positive UID', () => {
    const capabilities = {
      sdkInt: 33,
      release: '13',
      shellHasRouting: true,
      hasRemoteSubmix: true,
      targetInstalled: true,
      targetUid: 10126,
      shellUid: 2000
    }
    expect(canInject(capabilities)).toBe(true)
    expect(capabilityFailureReason(capabilities)).toBeNull()
    expect(
      capabilityFailureReason({ ...capabilities, sdkInt: 32 })
    ).toContain('Android 13+')
    expect(
      capabilityFailureReason({ ...capabilities, shellHasRouting: false })
    ).toContain('MODIFY_AUDIO_ROUTING')
    expect(
      capabilityFailureReason({ ...capabilities, hasRemoteSubmix: false })
    ).toContain('r_submix')
  })

  it('builds the same bounded capability command set', () => {
    const commands = virtualMicCapabilityCommands('S', 'com.example')
    expect(commands.sdk).toEqual([
      '-s',
      'S',
      'shell',
      'getprop',
      'ro.build.version.sdk'
    ])
    expect(commands.permissionCheck).toContain(
      'android.permission.MODIFY_AUDIO_ROUTING'
    )
    expect(sensorPrivacyArgs('S', true)).toEqual([
      '-s',
      'S',
      'shell',
      'cmd',
      'sensor_privacy',
      'enable',
      '0',
      'microphone'
    ])
  })
})

describe('virtual mic routing parser', () => {
  const dump = `
Inputs (2):
  1. Port ID: 61; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 118
     AUDIO_FORMAT_PCM_16_BIT; 16000; Channel mask: 0xc
     Devices: AUDIO_DEVICE_IN_BUILTIN_MIC, @:bottom
   - Effects (1):
    1. Effect ID: 35; Attached to I/O handle: 118; Session: 161;
       Music Effect? no; "Acoustic Echo Canceler"; Enabled; Active
     AudioRecord Clients (1):
      1. Port ID: 62; Session ID: 161; uid 10126; State: Active
  2. Port ID: 63; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 120
     AUDIO_FORMAT_PCM_16_BIT; 48000; Channel mask: 0x1
     Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0
     AudioRecord Clients (2):
      1. Port ID: 64; Session ID: 170; uid 10126; State: Inactive
      2. Port ID: 65; Session ID: 171; uid 2000; State: Active
Total Effects CPU: 0.000000
`

  it('associates devices, filters UID, and prioritizes physical active', () => {
    const records = parseRoutingRecords(dump, 10126)
    expect(records).toHaveLength(2)
    expect(records[0].device).toContain('BUILTIN_MIC')
    expect(records[1].session).toBe(170)
    expect(records.some((record) => record.session === 171)).toBe(false)
    expect(routingStateFromRecords(records)).toEqual({
      kind: 'physical',
      device: 'AUDIO_DEVICE_IN_BUILTIN_MIC, @:bottom'
    })
  })

  it('uses active submix and inactive submix priorities', () => {
    const submix = `
Inputs (1):
  1. Port ID: 63; 0x0000 (AUDIO_INPUT_FLAG_NONE); I/O handle: 120
     Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0
     AudioRecord Clients (1):
      1. Port ID: 64; Session ID: 170; uid 10126; State: Active
Total Effects CPU: 0.000000
`
    expect(routingStateFromRecords(parseRoutingRecords(submix, 10126))).toEqual({
      kind: 'submix',
      device: 'AUDIO_DEVICE_IN_REMOTE_SUBMIX, @:2036:ap:6mixr:0',
      active: true
    })
    expect(routingText({ kind: 'noRecord' })).toBe('等待目标应用录音')
    expect(routingText({ kind: 'physical', device: 'MIC, @:bottom' })).toContain(
      'MIC'
    )
  })
})

