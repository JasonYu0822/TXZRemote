import {
  createWriteStream,
  existsSync,
  mkdirSync,
  readFileSync
} from 'node:fs'
import { createRequire } from 'node:module'
import { basename, extname, join } from 'node:path'
import {
  app,
  BrowserWindow,
  dialog,
  type OpenDialogOptions,
  type SaveDialogOptions
} from 'electron'

const require = createRequire(__filename)
const archiver = require('archiver') as (
  format: string,
  options?: { zlib?: { level?: number } }
) => {
  pipe: (stream: NodeJS.WritableStream) => void
  directory: (path: string, destination: string | false) => void
  finalize: () => Promise<void>
  on: (event: string, listener: (error: Error) => void) => void
}

function parentWindow(window: BrowserWindow | null): BrowserWindow | undefined {
  return window && !window.isDestroyed() ? window : undefined
}

function openDialog(
  window: BrowserWindow | null,
  options: OpenDialogOptions
): ReturnType<typeof dialog.showOpenDialog> {
  const parent = parentWindow(window)
  return parent
    ? dialog.showOpenDialog(parent, options)
    : dialog.showOpenDialog(options)
}

function saveDialog(
  window: BrowserWindow | null,
  options: SaveDialogOptions
): ReturnType<typeof dialog.showSaveDialog> {
  const parent = parentWindow(window)
  return parent
    ? dialog.showSaveDialog(parent, options)
    : dialog.showSaveDialog(options)
}

export function timestamp(date = new Date()): string {
  const pad = (value: number): string => String(value).padStart(2, '0')
  return (
    `${date.getFullYear()}${pad(date.getMonth() + 1)}${pad(date.getDate())}` +
    `_${pad(date.getHours())}${pad(date.getMinutes())}${pad(date.getSeconds())}`
  )
}

export async function chooseAdbExecutable(
  window: BrowserWindow | null
): Promise<string | null> {
  const result = await openDialog(window, {
    title: '选择 ADB 可执行文件',
    buttonLabel: '选用此文件',
    properties: ['openFile'],
    filters: [{ name: 'ADB', extensions: ['exe'] }]
  })
  return result.canceled ? null : result.filePaths[0] ?? null
}

export async function chooseScreenshotPath(
  window: BrowserWindow | null
): Promise<string | null> {
  const result = await saveDialog(window, {
    title: '保存设备截图',
    defaultPath: `txz_screenshot_${timestamp()}.png`,
    filters: [{ name: 'PNG 图片', extensions: ['png'] }]
  })
  return result.canceled ? null : result.filePath ?? null
}

export async function chooseExportDirectory(
  window: BrowserWindow | null,
  title: string
): Promise<string | null> {
  const result = await openDialog(window, {
    title,
    buttonLabel: '保存到此处',
    properties: ['openDirectory', 'createDirectory']
  })
  return result.canceled ? null : result.filePaths[0] ?? null
}

export async function chooseApk(
  window: BrowserWindow | null
): Promise<string | null> {
  const result = await openDialog(window, {
    title: '选择安装到当前设备的 APK',
    properties: ['openFile'],
    filters: [{ name: 'Android 安装包', extensions: ['apk'] }]
  })
  return result.canceled ? null : result.filePaths[0] ?? null
}

export async function chooseRfFile(
  window: BrowserWindow | null
): Promise<string | null> {
  const result = await openDialog(window, {
    title: '选择待转换的 RF 录音',
    properties: ['openFile'],
    filters: [{ name: 'RF 录音', extensions: ['rf'] }]
  })
  return result.canceled ? null : result.filePaths[0] ?? null
}

export async function chooseWavPath(
  window: BrowserWindow | null,
  sourcePath: string
): Promise<string | null> {
  const result = await saveDialog(window, {
    title: '保存 WAV 音频',
    defaultPath: `${basename(sourcePath, extname(sourcePath))}.wav`,
    filters: [{ name: 'WAV 音频', extensions: ['wav'] }]
  })
  return result.canceled ? null : result.filePath ?? null
}

export async function chooseLogPath(
  window: BrowserWindow | null
): Promise<string | null> {
  const result = await saveDialog(window, {
    title: '导出操作记录',
    defaultPath: 'adb-log.txt',
    filters: [{ name: '文本文件', extensions: ['txt'] }]
  })
  return result.canceled ? null : result.filePath ?? null
}

export function readFileBytes(path: string): Uint8Array {
  return new Uint8Array(readFileSync(path))
}

export function stagingRoot(): string {
  const root = join(app.getPath('temp'), `TXZRemote-${crypto.randomUUID()}`)
  mkdirSync(root, { recursive: true })
  return root
}

export function uniqueArchivePath(
  directory: string,
  prefix: string
): string {
  const base = `${prefix}_${timestamp()}`
  let candidate = join(directory, `${base}.zip`)
  let index = 2
  while (existsSync(candidate)) {
    candidate = join(directory, `${base}_${index}.zip`)
    index += 1
  }
  return candidate
}

export async function zipDirectory(
  sourceDirectory: string,
  archivePath: string,
  keepParent = true
): Promise<void> {
  await new Promise<void>((resolve, reject) => {
    const output = createWriteStream(archivePath)
    const archive = archiver('zip', { zlib: { level: 9 } })
    output.on('close', () => resolve())
    output.on('error', reject)
    archive.on('error', reject)
    archive.pipe(output)
    archive.directory(
      sourceDirectory,
      keepParent ? basename(sourceDirectory) : false
    )
    void archive.finalize()
  })
}

