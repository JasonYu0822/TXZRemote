import { spawn } from 'node:child_process'
import { existsSync, statSync } from 'node:fs'
import { basename, delimiter, join } from 'node:path'
import { app } from 'electron'
import type { AdbMode } from '../../../shared/domain'

export type AdbSourceName =
  | '指定文件'
  | '环境变量 ADB_PATH'
  | '随应用提供'
  | '系统中的 ADB'
  | '系统 PATH'

export interface ResolvedAdb {
  path: string
  source: AdbSourceName
}

export interface AdbOutput {
  command: string
  exitCode: number
  stdout: Buffer
  stderr: Buffer
  stdoutText: string
  stderrText: string
  combined: string
  isSuccess: boolean
}

export class AdbError extends Error {
  constructor(
    message: string,
    readonly kind: 'notFound' | 'failed' | 'timedOut'
  ) {
    super(message)
    this.name = 'AdbError'
  }
}

function isFile(path: string | null | undefined): path is string {
  if (!path) return false
  try {
    return existsSync(path) && statSync(path).isFile()
  } catch {
    return false
  }
}

function splitPath(value: string | undefined): string[] {
  if (!value) return []
  return value
    .split(value.includes(';') ? ';' : delimiter)
    .map((entry) => entry.trim())
    .filter(Boolean)
}

export class AdbRunner {
  private mode: AdbMode = 'bundled'
  private customPath = ''
  private bundledOverride: string | null = null
  private cached: ResolvedAdb | null = null
  private cachedProblem: string | null = null

  configure(mode: AdbMode, customPath: string): void {
    this.mode = mode
    this.customPath = customPath
    this.invalidate()
  }

  configureBundledPath(path: string | null): void {
    this.bundledOverride = path
    this.invalidate()
  }

  invalidate(): void {
    this.cached = null
    this.cachedProblem = null
  }

  get resolved(): ResolvedAdb | null {
    if (this.cached) return this.cached

    if (this.mode === 'custom') {
      const path = this.customPath.trim()
      if (isFile(path)) {
        this.cached = { path, source: '指定文件' }
        this.cachedProblem = null
        return this.cached
      }
      this.cachedProblem = this.customProblem(path)
    }

    const envPath = process.env.ADB_PATH?.trim()
    if (isFile(envPath)) {
      this.cached = { path: envPath, source: '环境变量 ADB_PATH' }
      return this.cached
    }

    const bundled = this.bundledPath()
    if (isFile(bundled)) {
      this.cached = { path: bundled, source: '随应用提供' }
      return this.cached
    }

    for (const candidate of this.commonPaths()) {
      if (isFile(candidate)) {
        this.cached = { path: candidate, source: '系统中的 ADB' }
        return this.cached
      }
    }

    for (const directory of splitPath(process.env.PATH)) {
      const candidate = join(directory, 'adb.exe')
      if (isFile(candidate)) {
        this.cached = { path: candidate, source: '系统 PATH' }
        return this.cached
      }
    }

    return null
  }

  get binaryPath(): string | null {
    return this.resolved?.path ?? null
  }

  get sourceName(): string {
    return this.resolved?.source ?? ''
  }

  get overrideProblem(): string | null {
    if (!this.cached) void this.resolved
    return this.mode === 'custom' ? this.cachedProblem : null
  }

  display(args: string[]): string {
    const name = this.binaryPath ? basename(this.binaryPath) : 'adb'
    return [name, ...args].map((token) => this.quote(token)).join(' ')
  }

  async run(
    args: string[],
    timeoutMs = 15_000
  ): Promise<AdbOutput> {
    const binary = this.binaryPath
    if (!binary) {
      throw new AdbError(
        `未找到 ADB。请在连接管理中指定文件，或安装 Android Platform Tools。\n已检查 ${this.foundPathDescription()}`,
        'notFound'
      )
    }

    const command = this.display(args)
    return await new Promise<AdbOutput>((resolve, reject) => {
      const child = spawn(binary, args, {
        windowsHide: true,
        stdio: ['ignore', 'pipe', 'pipe']
      })
      const stdout: Buffer[] = []
      const stderr: Buffer[] = []
      let timedOut = false
      let settled = false
      let killTimer: NodeJS.Timeout | null = null

      const timeoutTimer = setTimeout(() => {
        timedOut = true
        child.kill()
        killTimer = setTimeout(() => {
          if (child.pid) {
            const killer = spawn(
              'taskkill.exe',
              ['/PID', String(child.pid), '/T', '/F'],
              { windowsHide: true, stdio: 'ignore' }
            )
            killer.unref()
          }
        }, 1_000)
      }, timeoutMs)

      child.stdout?.on('data', (chunk: Buffer) => stdout.push(chunk))
      child.stderr?.on('data', (chunk: Buffer) => stderr.push(chunk))
      child.on('error', (error) => {
        if (settled) return
        settled = true
        clearTimeout(timeoutTimer)
        if (killTimer) clearTimeout(killTimer)
        reject(
          new AdbError(
            `无法运行 ${binary}\n${error.message}`,
            'failed'
          )
        )
      })
      child.on('close', (code) => {
        if (settled) return
        settled = true
        clearTimeout(timeoutTimer)
        if (killTimer) clearTimeout(killTimer)
        if (timedOut) {
          reject(
            new AdbError(
              `ADB 等待超过 ${Math.round(timeoutMs / 1000)} 秒\n${command}`,
              'timedOut'
            )
          )
          return
        }
        const out = Buffer.concat(stdout)
        const err = Buffer.concat(stderr)
        const stdoutText = out.toString('utf8')
        const stderrText = err.toString('utf8')
        const combined = [stdoutText, stderrText]
          .map((text) => text.trim())
          .filter(Boolean)
          .join('\n')
        resolve({
          command,
          exitCode: code ?? -1,
          stdout: out,
          stderr: err,
          stdoutText,
          stderrText,
          combined,
          isSuccess: code === 0
        })
      })
    })
  }

  async readVersion(): Promise<string | null> {
    try {
      const output = await this.run(['version'], 5_000)
      if (!output.isSuccess) return null
      const line = output.stdoutText
        .split(/\r?\n/)
        .find((entry) => entry.includes('Version'))
      return line?.trim() ?? (output.stdoutText.trim() || null)
    } catch {
      return null
    }
  }

  foundPathDescription(): string {
    const candidates = [
      `指定文件  ${this.customPath || '未指定'}`,
      `应用内置  ${this.bundledPath()}`,
      ...this.commonPaths()
    ]
    return candidates.join('\n  ')
  }

  private bundledPath(): string {
    if (this.bundledOverride) return this.bundledOverride
    return app.isPackaged
      ? join(process.resourcesPath, 'resources', 'platform-tools', 'adb.exe')
      : join(app.getAppPath(), 'resources', 'platform-tools', 'adb.exe')
  }

  private commonPaths(): string[] {
    const home = process.env.USERPROFILE ?? ''
    const localAppData = process.env.LOCALAPPDATA ?? ''
    const programFiles = process.env.ProgramFiles ?? 'C:\\Program Files'
    return [
      join(localAppData, 'Android', 'Sdk', 'platform-tools', 'adb.exe'),
      join(home, 'AppData', 'Local', 'Android', 'Sdk', 'platform-tools', 'adb.exe'),
      join(home, 'scoop', 'apps', 'adb', 'current', 'adb.exe'),
      'C:\\platform-tools\\adb.exe',
      'C:\\Android\\platform-tools\\adb.exe',
      join(programFiles, 'Android', 'platform-tools', 'adb.exe')
    ].filter(Boolean)
  }

  private customProblem(path: string): string | null {
    if (!path) return null
    if (!existsSync(path)) return '该路径不存在'
    if (!isFile(path)) return '该路径不是文件'
    if (!path.toLowerCase().endsWith('.exe')) {
      return '请选择 adb.exe'
    }
    return null
  }

  private quote(token: string): string {
    if (!token) return '""'
    if (/^[A-Za-z0-9\-_./:=,@+%\\]+$/.test(token)) return token
    return `"${token.replaceAll('"', '\\"')}"`
  }
}

export const adbRunner = new AdbRunner()

