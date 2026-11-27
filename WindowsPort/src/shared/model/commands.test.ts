import { describe, expect, it } from 'vitest'
import {
  applicationPackage,
  adbOutputIndicatesFailure,
  broadcastArgs,
  callEventArgs,
  commandArgsFor,
  deviceToolBlockingReason,
  makeAddress,
  parseEndpoint,
  hostPart,
  makeDataUri,
  micMuteAppModeArgs,
  micMuteArgs,
  micMuteCovers,
  micMuteModeBlocksMic,
  micMuteQueryArgs,
  parseAppOpsRecordAudioMode,
  parsePackageList,
  parsePS,
  percentEncode,
  quickActionArgs,
  remoteKeyArgs,
  REMOTE_KEYS,
  updateVoiceHistory,
  type VoiceHistoryLike
} from './commands'

describe('address and URI helpers', () => {
  it('normalizes IPv4, pasted endpoints, invalid ports, and IPv6', () => {
    expect(makeAddress('192.168.41.131', '42455')).toBe('192.168.41.131:42455')
    expect(makeAddress('192.168.41.131:42455', '42455')).toBe(
      '192.168.41.131:42455'
    )
    expect(makeAddress('192.168.41.131', '0')).toBeNull()
    expect(makeAddress('192.168.41.131', '65536')).toBeNull()
    expect(makeAddress('192.168.41.131', 'abc')).toBeNull()
    expect(makeAddress('fe80::1', '42455')).toBe('[fe80::1]:42455')
    expect(parseEndpoint('192.168.41.131:42455')).toEqual({
      host: '192.168.41.131',
      port: 42455
    })
    expect(parseEndpoint('[fe80::1]:42455')).toEqual({
      host: 'fe80::1',
      port: 42455
    })
    expect(hostPart('192.168.41.131:42455')).toBe('192.168.41.131')
    expect(adbOutputIndicatesFailure('ERROR: failed to connect')).toBe(true)
    expect(adbOutputIndicatesFailure('all good')).toBe(false)
  })

  it('composes data URIs without duplicating query separators', () => {
    const base = 'txznet://com.txznet.txz/comm.asr.startWithRawText'
    expect(makeDataUri(base, '打开空调', false)).toBe(`${base}?打开空调`)
    expect(makeDataUri('txznet://host/path?a=1', '打开空调', false)).toBe(
      'txznet://host/path?a=1&打开空调'
    )
    expect(makeDataUri('txznet://host/path?', '打开空调', false)).toBe(
      'txznet://host/path?打开空调'
    )
    expect(makeDataUri('txznet://host/path#frag', '打开空调', false)).toBe(
      'txznet://host/path?打开空调#frag'
    )
    expect(makeDataUri('txznet://host/path?a=1#frag', '打开空调', false)).toBe(
      'txznet://host/path?a=1&打开空调#frag'
    )
    expect(percentEncode('打开空调')).toBe(
      '%E6%89%93%E5%BC%80%E7%A9%BA%E8%B0%83'
    )
  })
})

describe('command construction', () => {
  it('builds broadcast and target-prefixed arguments', () => {
    const action = 'com.txznet.txz.invoke'
    const uri = 'txznet://host?打开空调'
    expect(broadcastArgs(action, uri, '', 'S')).toEqual([
      '-s',
      'S',
      'shell',
      'am',
      'broadcast',
      '-a',
      action,
      '-d',
      uri
    ])
    expect(broadcastArgs(action, uri, '--user 0', null).slice(-2)).toEqual([
      '--user',
      '0'
    ])
    expect(commandArgsFor('devices', 'S')).toEqual(['devices'])
    expect(commandArgsFor('reboot', 'S')).toEqual(['-s', 'S', 'reboot'])
    expect(commandArgsFor('shell getprop', null)).toEqual(['shell', 'getprop'])
    expect(commandArgsFor('   ', null)).toEqual([])
  })

  it('builds quick action and remote key commands', () => {
    expect(quickActionArgs('enterReverse', 'S')).toEqual([
      '-s',
      'S',
      'shell',
      'am',
      'broadcast',
      '-a',
      'com.txznet.txz.invoke',
      '-d',
      'txznet://com.txznet.txz/comm.power.ENTER_REVERSE'
    ])
    expect(quickActionArgs('enableTXZLog', 'S')).toEqual([
      '-s',
      'S',
      'shell',
      'touch',
      '/sdcard/txz/log_enable_file'
    ])
    expect(quickActionArgs('clearVoice', null)).toEqual([])
    expect(REMOTE_KEYS).toHaveLength(16)
    expect(remoteKeyArgs('home', 'S')).toEqual([
      '-s',
      'S',
      'shell',
      'input',
      'keyevent',
      '3'
    ])
    expect(remoteKeyArgs('mediaPlayPause', 'S').at(-1)).toBe('85')
    expect(remoteKeyArgs('back', null)).toEqual([])
  })

  it('encodes call JSON in the original field order', () => {
    const args = callEventArgs('incoming', '中国移动', '10086', 'S')
    expect(args.join(' ')).toContain('txz.call.notifyIncoming?')
    expect(args.join(' ')).toContain(
      '%7B%22asr%22%3Atrue%2C%22name%22%3A%22%E4%B8%AD%E5%9B%BD%E7%A7%BB%E5%8A%A8%22'
    )
    expect(callEventArgs('makeCall', '', ' ', 'S')).toEqual([])
    expect(callEventArgs('offhook', '', '', 'S').join(' ')).toContain(
      'txz.call.notifyOffhook'
    )
    expect(callEventArgs('idle', '', ' ', 'S').join(' ')).toContain(
      'txz.call.notifyIdle'
    )
  })

  it('adds actionable device-tool blocking messages', () => {
    expect(
      deviceToolBlockingReason({
        adbMissing: true,
        busy: false,
        selectedSerial: null,
        targetSerial: null
      })
    ).toBe('ADB 不可用，请检查连接环境')
    expect(
      deviceToolBlockingReason({
        adbMissing: false,
        busy: false,
        selectedSerial: 'phone',
        targetSerial: null
      })
    ).toBe('设备已离线，连接后自动选择可用设备')
    expect(
      deviceToolBlockingReason({
        adbMissing: false,
        busy: false,
        selectedSerial: null,
        targetSerial: null
      })
    ).toBe('请先连接设备')
  })
})

describe('process and voice history helpers', () => {
  it('parses ps output and strips application subprocess suffixes', () => {
    const processes = parsePS(
      'USER PID PPID VSZ RSS NAME\nroot 1 0 100 20 init\nu0_a1 200 1 300 40 com.txznet.txz\n'
    )
    expect(processes.map((process) => process.name)).toEqual([
      'com.txznet.txz',
      'init'
    ])
    expect(processes[0].pid).toBe('200')
    expect(applicationPackage('com.txznet.txz:remote')).toBe('com.txznet.txz')
  })

  it('updates voice history, counts, favorites, and limits', () => {
    const start = new Date(1_000_000)
    let history: VoiceHistoryLike[] = updateVoiceHistory([], '打开空调', start)
    history = updateVoiceHistory(history, '打开空调', new Date(1_001_000))
    expect(history).toHaveLength(1)
    expect(history[0].useCount).toBe(2)

    const favorite: VoiceHistoryLike = {
      text: '收藏命令',
      useCount: 1,
      lastUsed: start,
      isFavorite: true
    }
    const limited = updateVoiceHistory([favorite], '新命令', new Date(1_002_000), 1)
    expect(limited[0].text).toBe('收藏命令')
    expect(limited).toHaveLength(1)
  })
})

describe('microphone mute helpers', () => {
  it('builds AppOps and sensor_privacy commands', () => {
    expect(
      micMuteArgs('app', ' com.txzing.voiceassistant ', 'S', true)
    ).toEqual([
      '-s',
      'S',
      'shell',
      'cmd',
      'appops',
      'set',
      '--user',
      '0',
      '--uid',
      'com.txzing.voiceassistant',
      'RECORD_AUDIO',
      'ignore'
    ])
    expect(micMuteArgs('device', '', 'S', true).slice(-4)).toEqual([
      'sensor_privacy',
      'enable',
      '0',
      'microphone'
    ])
    expect(micMuteAppModeArgs('com.bad name', 'S', 'default')).toEqual([])
    expect(micMuteQueryArgs('app', 'com.example', 'S')).toContain('RECORD_AUDIO')
  })

  it('parses AppOps, package lists, and mute coverage', () => {
    expect(
      parseAppOpsRecordAudioMode('Uid mode: RECORD_AUDIO: ignore\n')
    ).toBe('ignore')
    expect(parseAppOpsRecordAudioMode('No operations.')).toBeNull()
    expect(parsePackageList('package:com.z\npackage:com.a\npackage:com.a\n'))
      .toEqual(['com.a', 'com.z'])
    expect(micMuteModeBlocksMic('ignore')).toBe(true)
    expect(micMuteModeBlocksMic('foreground')).toBe(false)
    expect(micMuteModeBlocksMic(null)).toBe(false)
    expect(micMuteCovers(true, 'device', null, 'com.example')).toBe(true)
    expect(micMuteCovers(true, 'app', 'com.example', 'com.example')).toBe(true)
    expect(micMuteCovers(true, 'app', 'com.example', 'com.other')).toBe(false)
  })
})

