import { describe, expect, it } from 'vitest'
import {
  LOGCAT_TEXT_LIMIT,
  availableLogcatSerial,
  formatLogcatSection,
  isTargetedAdbArgs,
  logcatArgs,
  targetedLogcatSerial
} from './logcat'

const base = {
  enabled: true,
  stopped: false,
  adbAvailable: true,
  targetSerial: 'device-1',
  args: ['-s', 'device-1', 'shell', 'echo', 'ok']
}

describe('logcat capture selection', () => {
  it('exposes a serial only when capture is allowed', () => {
    expect(
      availableLogcatSerial({
        enabled: true,
        stopped: false,
        adbAvailable: true,
        targetSerial: 'device-1'
      })
    ).toBe('device-1')
    expect(
      availableLogcatSerial({
        enabled: false,
        stopped: false,
        adbAvailable: true,
        targetSerial: 'device-1'
      })
    ).toBeNull()
  })

  it('recognizes targeted commands but not global or nested logcat commands', () => {
    expect(isTargetedAdbArgs(['-s', 'device-1', 'shell', 'echo', 'ok'])).toBe(true)
    expect(isTargetedAdbArgs(['devices', '-l'])).toBe(false)
    expect(
      isTargetedAdbArgs(['-s', 'device-1', 'shell', 'logcat', '-d'])
    ).toBe(false)
  })

  it('never captures when the option is disabled', () => {
    expect(targetedLogcatSerial({ ...base, enabled: false })).toBeNull()
  })

  it('only captures targeted operations on the selected device', () => {
    expect(targetedLogcatSerial(base)).toBe('device-1')
    expect(
      targetedLogcatSerial({
        ...base,
        args: ['devices', '-l']
      })
    ).toBeNull()
    expect(
      targetedLogcatSerial({
        ...base,
        args: ['-s', 'other-device', 'shell', 'echo', 'ok']
      })
    ).toBeNull()
  })

  it('avoids a second logcat while running a logcat command', () => {
    expect(
      targetedLogcatSerial({
        ...base,
        args: ['-s', 'device-1', 'shell', 'logcat', '-d', '-t', '20']
      })
    ).toBeNull()
  })
})

describe('logcat section', () => {
  it('builds a bounded logcat command', () => {
    expect(logcatArgs('device-1')).toEqual([
      '-s',
      'device-1',
      'shell',
      'logcat',
      '-d',
      '-t',
      '200',
      '-v',
      'threadtime'
    ])
  })

  it('formats successful and failed output', () => {
    expect(
      formatLogcatSection({
        isSuccess: true,
        exitCode: 0,
        combined: 'line one\nline two\n'
      })
    ).toContain('line one\nline two')
    expect(
      formatLogcatSection({
        isSuccess: false,
        exitCode: 1,
        combined: 'permission denied'
      })
    ).toContain('读取失败')
  })

  it('keeps the most recent text when truncating', () => {
    const output = formatLogcatSection({
      isSuccess: true,
      exitCode: 0,
      combined: `${'old'.repeat(LOGCAT_TEXT_LIMIT / 3)}latest-tail`
    })
    expect(output).toContain('较早内容已截断')
    expect(output.endsWith('latest-tail')).toBe(true)
    expect(output.length).toBeLessThan(LOGCAT_TEXT_LIMIT + 100)
  })
})
