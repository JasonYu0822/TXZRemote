import {
  copyFileSync,
  existsSync,
  mkdirSync,
  statSync
} from 'node:fs'
import { join } from 'node:path'
import { app } from 'electron'

const PLATFORM_TOOL_FILES = [
  'adb.exe',
  'AdbWinApi.dll',
  'AdbWinUsbApi.dll',
  'NOTICE.txt',
  'source.properties'
]

/**
 * A portable build extracts the app into a new temporary directory on every
 * launch. Windows Firewall rules are keyed by executable path, so launching
 * adb.exe from that temp directory would prompt the user again each time.
 *
 * Keep a stable per-user copy under userData and run that copy instead. The
 * first firewall approval then survives portable restarts.
 */
export function prepareStableAdbRuntime(): string | null {
  const sourceDirectory = app.isPackaged
    ? join(process.resourcesPath, 'resources', 'platform-tools')
    : join(app.getAppPath(), 'resources', 'platform-tools')
  const sourceAdb = join(sourceDirectory, 'adb.exe')
  if (!existsSync(sourceAdb)) return null

  const targetDirectory = join(
    app.getPath('userData'),
    'runtime',
    'platform-tools'
  )
  mkdirSync(targetDirectory, { recursive: true })

  for (const name of PLATFORM_TOOL_FILES) {
    const source = join(sourceDirectory, name)
    if (!existsSync(source)) continue
    const target = join(targetDirectory, name)
    const needsCopy =
      !existsSync(target) ||
      statSync(source).size !== statSync(target).size
    if (needsCopy) copyFileSync(source, target)
  }

  const targetAdb = join(targetDirectory, 'adb.exe')
  return existsSync(targetAdb) ? targetAdb : null
}

