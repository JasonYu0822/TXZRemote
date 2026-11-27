export function adbOutputIndicatesFailure(output: string): boolean {
  const lower = output.toLowerCase()
  if (!lower) return false
  return [
    'error:',
    'exception',
    'failed',
    'failure',
    'cannot connect',
    'unable to connect',
    'protocol fault',
    'no devices/emulators found'
  ].some((marker) => lower.includes(marker))
}

