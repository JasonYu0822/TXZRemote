import { describe, expect, it } from 'vitest'
import {
  backMessage,
  devicePoint,
  h264ParameterSets,
  keycodeMessage,
  lengthPrefixed,
  nalUnits,
  parsePacketHeader,
  remoteJarPath,
  serverArguments,
  socketName,
  textMessage,
  touchMessage,
  scrollMessage,
  webKeyboardToAndroidKeycode,
  webKeyboardToRemoteKey
} from './scrcpy'

describe('scrcpy protocol vectors', () => {
  it('parses media and session headers', () => {
    const media = parsePacketHeader(
      Buffer.from([0x20, 0, 0, 0, 0, 0, 0, 0x64, 0, 0, 0, 0x2a])
    )
    expect(media).toMatchObject({
      isSession: false,
      isKeyFrame: true,
      payloadLength: 42
    })

    const session = parsePacketHeader(
      Buffer.from([0x80, 0, 0, 0, 0, 0, 4, 0x38, 0, 0, 7, 0x80])
    )
    expect(session).toMatchObject({
      isSession: true,
      width: 1080,
      height: 1920
    })
  })

  it('splits Annex-B and converts to AVCC length prefixes', () => {
    const units = nalUnits(Buffer.from([0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 4]))
    expect(units).toHaveLength(2)
    expect([...units[0]]).toEqual([0x67, 1, 2])
    expect([...units[1]]).toEqual([0x68, 3, 4])
    expect([
      ...lengthPrefixed([Buffer.from([0x65, 1]), Buffer.from([0x41, 2, 3])])
    ]).toEqual([0, 0, 0, 2, 0x65, 1, 0, 0, 0, 3, 0x41, 2, 3])
    expect(h264ParameterSets(Buffer.from([0, 0, 0, 1, 0x67, 1, 0, 0, 1, 0x68, 2])))
      .toMatchObject({ sps: Buffer.from([0x67, 1]), pps: Buffer.from([0x68, 2]) })
  })

  it('builds the server command and SCID paths', () => {
    expect(socketName(0x1234abcd)).toBe('scrcpy_1234abcd')
    expect(remoteJarPath(0x1234abcd)).toBe(
      '/data/local/tmp/txz-scrcpy-1234abcd.jar'
    )
    const args = serverArguments(0x1234abcd, false)
    expect(args).toContain('audio=false')
    expect(args).toContain('control=false')
    expect(args).toContain('tunnel_forward=true')
    expect(args).toContain('cleanup=true')
    expect(args).toContain('power_on=false')
    expect(args).toContain('clipboard_autosync=false')
    expect(serverArguments(1, true, 1280, 30, 4_000_000)).toEqual(
      expect.arrayContaining(['control=true', 'max_size=1280', 'max_fps=30'])
    )
  })

  it('matches touch, scroll, keycode, text, and back vectors', () => {
    const touch = touchMessage({
      action: 'down',
      pointerID: 0xffffffffffffffffn,
      x: 100,
      y: 200,
      videoWidth: 1080,
      videoHeight: 1920
    })
    expect(touch).toHaveLength(32)
    expect(touch[0]).toBe(2)
    expect(Buffer.from(touch).subarray(1, 18).toString('hex')).toBe(
      '00ffffffffffffffff00000064000000c8'
    )

    const scroll = scrollMessage({
      x: 260,
      y: 1026,
      videoWidth: 1080,
      videoHeight: 1920,
      horizontal: 0,
      vertical: -16
    })
    expect(scroll).toHaveLength(21)
    expect(Buffer.from(scroll).subarray(13, 17).toString('hex')).toBe('00008000')

    expect(
      Buffer.from(
        keycodeMessage({ action: 'up', keycode: 66, repeatCount: 5, metaState: 0x41 })
      ).toString('hex')
    ).toBe('0001000000420000000500000041')
    expect(Buffer.from(textMessage('打开')).toString('hex')).toBe(
      '0100000006e68993e5bc80'
    )
    expect([...backMessage('up')]).toEqual([4, 1])
  })

  it('maps coordinates and web keyboard events', () => {
    const mapped = devicePoint({
      point: { x: 500, y: 300 },
      viewSize: { width: 1000, height: 600 },
      videoSize: { width: 1080, height: 1920 }
    })
    expect(mapped && [Math.round(mapped.x), Math.round(mapped.y)]).toEqual([540, 960])
    expect(
      devicePoint({
        point: { x: 50, y: 300 },
        viewSize: { width: 1000, height: 600 },
        videoSize: { width: 1080, height: 1920 }
      })
    ).toBeNull()
    expect(
      devicePoint({
        point: { x: 1200, y: 700 },
        viewSize: { width: 1000, height: 600 },
        videoSize: { width: 1080, height: 1920 },
        clampingToVideo: true
      })
    ).toEqual({ x: 1079, y: 1919 })

    expect(webKeyboardToAndroidKeycode({ code: 'Escape' })).toBe(4)
    expect(webKeyboardToAndroidKeycode({ code: 'Backspace' })).toBe(67)
    expect(webKeyboardToAndroidKeycode({ code: 'ArrowUp' })).toBe(19)
    expect(webKeyboardToAndroidKeycode({ code: 'F12' })).toBe(142)
    expect(webKeyboardToAndroidKeycode({ keyCode: 116 })).toBe(135)
    expect(webKeyboardToAndroidKeycode({ code: 'KeyA' })).toBeNull()
    expect(webKeyboardToRemoteKey({ code: 'Home' })).toBe('home')
    expect(webKeyboardToRemoteKey({ code: 'MediaPlayPause' })).toBe('mediaPlayPause')
  })
})

