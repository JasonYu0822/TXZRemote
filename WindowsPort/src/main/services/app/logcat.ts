export const LOGCAT_LINE_LIMIT = 200
export const LOGCAT_TEXT_LIMIT = 24_000

export interface LogcatOutput {
  isSuccess: boolean
  exitCode: number
  combined: string
}

export function availableLogcatSerial(input: {
  enabled: boolean
  stopped: boolean
  adbAvailable: boolean
  targetSerial: string | null
}): string | null {
  if (
    !input.enabled ||
    input.stopped ||
    !input.adbAvailable ||
    !input.targetSerial
  ) {
    return null
  }
  return input.targetSerial
}

export function isTargetedAdbArgs(args: string[]): boolean {
  return args[0] === '-s' && args.length >= 3 && !args.includes('logcat')
}

export function targetedLogcatSerial(input: {
  enabled: boolean
  stopped: boolean
  adbAvailable: boolean
  targetSerial: string | null
  args: string[]
}): string | null {
  const serial = availableLogcatSerial(input)
  if (!serial) return null
  if (
    input.args[0] !== '-s' ||
    input.args[1] !== input.targetSerial ||
    input.args.length < 3
  ) {
    return null
  }
  if (input.args.includes('logcat')) return null
  return serial
}

export function logcatArgs(serial: string): string[] {
  return [
    '-s',
    serial,
    'shell',
    'logcat',
    '-d',
    '-t',
    String(LOGCAT_LINE_LIMIT),
    '-v',
    'threadtime'
  ]
}

function truncateLogcat(text: string): string {
  if (text.length <= LOGCAT_TEXT_LIMIT) return text
  return `[较早内容已截断]\n${text.slice(-LOGCAT_TEXT_LIMIT)}`
}

export function formatLogcatSection(output: LogcatOutput): string {
  const heading = `--- logcat 最近 ${LOGCAT_LINE_LIMIT} 行 ---`
  const body = output.combined.trim()
  if (!output.isSuccess) {
    return [
      heading,
      `读取失败（exit ${output.exitCode}）`,
      truncateLogcat(body)
    ]
      .filter(Boolean)
      .join('\n')
  }
  if (!body) return `${heading}\n无输出`
  return `${heading}\n${truncateLogcat(body)}`
}
