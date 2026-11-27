import type {
  AdbDevice,
  LogLevel,
  MicMuteMode,
  MicMuteSnapshot
} from '../../../shared/domain'
import {
  DEFAULT_MIC_MUTE_PACKAGE,
  micMuteAppModeArgs,
  micMuteArgs,
  micMuteBlockingReason,
  micMuteCovers,
  micMuteModeBlocksMic,
  micMuteQueryArgs,
  micMuteRecordMatchesDevice,
  parseAppOpsRecordAudioMode,
  parsePackageList
} from '../../../shared/model/commands'
import { stableKey } from '../../../shared/model/device'
import type { AdbRunner } from '../adb/adbRunner'
import type {
  SettingsStore,
  StoredMicMuteState
} from '../settings/settingsStore'

export interface MicMuteHost {
  readonly adb: AdbRunner
  readonly settings: SettingsStore
  readonly targetSerial: string | null
  readonly targetDevice: AdbDevice | null
  readonly selectedSerial: string | null
  readonly busy: boolean
  readonly adbMissing: boolean
  readonly virtualMicActive: boolean
  acquireBusy(): boolean
  releaseBusy(): void
  log(level: LogLevel, text: string, detail?: string | null): void
  changed(): void
}

export class MicMuteService {
  mode: MicMuteMode = 'app'
  packageName = DEFAULT_MIC_MUTE_PACKAGE
  private packages = [DEFAULT_MIC_MUTE_PACKAGE]
  private packagesLoading = false
  private active = false
  private appliedMode: MicMuteMode | null = null
  private appliedPackage: string | null = null
  private appliedSerial: string | null = null
  private appliedStableKeyValue: string | null = null
  private checking = false
  private note: string | null = null
  private errorValue: string | null = null
  private packagesSerial: string | null = null
  private stateCheckedSerial: string | null = null
  private states: Record<string, StoredMicMuteState>

  constructor(private readonly host: MicMuteHost) {
    this.states = host.settings.current.micMuteStates
  }

  get error(): string | null {
    return this.errorValue
  }

  get activeState(): boolean {
    return this.active
  }

  get appliedPackageState(): string | null {
    return this.appliedPackage
  }

  get appliedModeState(): MicMuteMode | null {
    return this.appliedMode
  }

  get appliedStableKey(): string | null {
    return this.appliedStableKeyValue
  }

  get selectionLocked(): boolean {
    return this.active || this.host.busy
  }

  covers(packageName: string): boolean {
    return micMuteCovers(
      this.active,
      this.appliedMode,
      this.appliedPackage,
      packageName
    )
  }

  async setMode(mode: MicMuteMode): Promise<void> {
    if (this.mode === mode) return
    this.mode = mode
    this.errorValue = null
    this.note = null
    this.host.changed()
    if (mode === 'app') {
      await this.refresh(true)
      await this.loadPackagesIfNeeded()
    }
  }

  setPackageName(packageName: string): void {
    if (this.packageName === packageName) return
    this.packageName = packageName
    this.errorValue = null
    this.note = null
    this.host.changed()
  }

  clearError(): void {
    this.errorValue = null
    this.host.changed()
  }

  restoreForTarget(forceRefresh = false): void {
    const device = this.host.targetDevice
    if (!device) {
      this.clearAppliedState(null)
      this.stateCheckedSerial = null
      this.note = null
      this.host.changed()
      return
    }

    const stored = this.states[stableKey(device)]
    if (stored) {
      this.active = true
      this.appliedMode = stored.mode
      this.appliedPackage = stored.mode === 'app' ? stored.packageName : null
      this.appliedSerial = device.serial
      this.appliedStableKeyValue = stableKey(device)
      this.note =
        stored.mode === 'device'
          ? '整机状态来自本机记录，可使用强制恢复收音。'
          : null
      this.host.changed()
      if (stored.mode === 'app') {
        void this.refresh(forceRefresh)
      }
      return
    }

    this.clearAppliedState(null)
    this.note = null
    this.host.changed()
    if (this.mode === 'app') void this.refresh(forceRefresh)
  }

  async refresh(force = false): Promise<void> {
    if (this.checking || this.host.busy) return
    if (this.host.adbMissing) {
      if (force) this.setError('ADB 不可用，请检查连接环境')
      return
    }
    const device = this.host.targetDevice
    if (!device) {
      if (force) this.note = '选中在线设备后才能刷新静音状态'
      this.host.changed()
      return
    }
    if (!force && this.stateCheckedSerial === device.serial) return

    const key = stableKey(device)
    const stored = this.states[key]
    const shouldQueryApp =
      stored?.mode === 'app' || (!stored && this.mode === 'app')
    if (!shouldQueryApp) {
      this.stateCheckedSerial = device.serial
      if (stored?.mode === 'device') {
        this.note = '设备不提供整机状态查询，当前使用本机记录。'
      } else if (force) {
        this.note = '如需解除整机静音，请使用强制恢复收音。'
      }
      this.host.changed()
      return
    }

    const packageName =
      stored?.mode === 'app'
        ? stored.packageName ?? this.packageName.trim()
        : this.packageName.trim()
    const args = micMuteQueryArgs('app', packageName, device.serial)
    if (args.length === 0) {
      if (force) this.setError('单应用静音需要有效的应用包名')
      return
    }

    this.errorValue = null
    this.checking = true
    this.host.changed()
    try {
      const output = await this.host.adb.run(args)
      if (this.host.targetSerial !== device.serial) return
      const body = output.combined
      if (
        !output.isSuccess ||
        !output.combined ||
        body.toLowerCase().includes('error:')
      ) {
        const detail = body || `adb exit ${output.exitCode}`
        this.stateCheckedSerial = device.serial
        this.note = `录音状态读取失败\n${detail}`
        if (force) this.errorValue = this.note
        this.host.log(
          'error',
          '读取麦克风静音状态失败',
          [output.command, body].filter(Boolean).join('\n')
        )
        return
      }

      const mode = parseAppOpsRecordAudioMode(
        output.stdoutText || body
      )
      this.stateCheckedSerial = device.serial
      if (mode === 'ignore') {
        this.applyState('app', packageName, device)
        this.note = '设备已确认应用静音'
      } else if (
        mode === 'allow' ||
        mode === 'default' ||
        mode === 'foreground'
      ) {
        if (
          stored?.mode === 'app' ||
          (this.active &&
            this.appliedMode === 'app' &&
            this.appliedStableKeyValue === key)
        ) {
          this.clearAppliedState(device)
        }
        this.note = '设备已确认应用未静音'
      } else {
        this.note = `无法识别 RECORD_AUDIO 状态\n${mode ?? '无状态'}`
      }
      this.host.log(
        'info',
        '麦克风静音状态已刷新',
        `${packageName}\n${mode ?? '未知'}\n${output.command}`
      )
    } catch (error) {
      this.stateCheckedSerial = device.serial
      const message =
        error instanceof Error ? error.message : String(error)
      this.note = `录音状态读取失败\n${message}`
      if (force) this.errorValue = this.note
      this.host.log('error', '读取麦克风静音状态出错', message)
    } finally {
      this.checking = false
      this.host.changed()
    }
  }

  async loadPackagesIfNeeded(): Promise<void> {
    if (
      this.mode !== 'app' ||
      this.active ||
      this.host.busy ||
      !this.host.targetSerial ||
      this.packagesSerial === this.host.targetSerial
    ) {
      return
    }
    await this.loadPackages()
  }

  async loadPackages(): Promise<void> {
    if (this.host.adbMissing) {
      this.setError('ADB 不可用，请检查连接环境')
      return
    }
    if (this.host.busy) {
      this.setError('等待当前操作完成')
      return
    }
    const serial = this.host.targetSerial
    if (!serial) {
      this.setError(
        this.host.selectedSerial === null
          ? '需要先在左侧选中一台在线设备'
          : '设备已离线，请重新连接或选择其他设备'
      )
      return
    }
    if (!this.host.acquireBusy()) return
    this.errorValue = null
    this.packagesLoading = true
    this.host.changed()
    const args = ['-s', serial, 'shell', 'pm', 'list', 'packages']
    try {
      const output = await this.host.adb.run(args)
      const body = output.combined
      if (!output.isSuccess || body.toLowerCase().includes('error:')) {
        const detail = body || `adb exit ${output.exitCode}`
        this.setError(`应用列表加载失败\n${detail}`)
        this.host.log(
          'error',
          '加载应用列表失败',
          [output.command, body].filter(Boolean).join('\n')
        )
        return
      }
      const installed = parsePackageList(output.stdoutText)
      this.packages = [...new Set([...installed, DEFAULT_MIC_MUTE_PACKAGE])].sort()
      this.packagesSerial = serial
      this.host.log(
        'success',
        '应用包列表已加载',
        `${installed.length} 个已安装应用\n${output.command}`
      )
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      this.setError(`应用列表加载失败\n${message}`)
      this.host.log('error', '加载应用列表出错', message)
    } finally {
      this.packagesLoading = false
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  async setEnabled(enabled: boolean): Promise<void> {
    const reason = this.blockingReason(enabled)
    if (reason) {
      this.setError(reason)
      this.host.log(
        'warning',
        enabled ? '无法开启麦克风静音' : '无法解除麦克风静音',
        reason
      )
      return
    }

    let mode: MicMuteMode
    let packageName: string
    if (enabled) {
      mode = this.mode
      packageName = this.packageName.trim()
    } else if (this.active && this.appliedMode) {
      mode = this.appliedMode
      packageName = this.appliedPackage ?? this.packageName.trim()
    } else {
      mode = this.mode
      packageName = this.packageName.trim()
    }

    const serial = this.host.targetSerial
    const device = this.host.targetDevice
    if (!serial || !device) {
      this.setError(this.blockingReason(enabled))
      return
    }

    if (!enabled && mode === 'app') {
      await this.releaseAppMute(packageName, serial, device)
      return
    }

    const args = micMuteArgs(mode, packageName, serial, enabled)
    if (args.length === 0) {
      this.setError('麦克风静音命令参数无效')
      return
    }
    const modeText = mode === 'app' ? `应用 ${packageName}` : '整机'
    await this.performMicMuteCommand(
      enabled ? '开启麦克风静音' : '解除麦克风静音',
      args,
      async () => {
        if (enabled) {
          this.applyState(mode, mode === 'app' ? packageName : null, device)
          this.stateCheckedSerial = serial
          this.note =
            mode === 'device'
              ? '整机静音已通过命令设置；系统不提供状态查询。'
              : '单应用静音已通过命令设置。'
          return `${modeText}已进入静音状态`
        }
        this.clearAppliedState(device)
        this.stateCheckedSerial = serial
        this.note = `${modeText}已恢复麦克风`
        return `${modeText}已恢复麦克风`
      }
    )
  }

  async forceDisable(): Promise<void> {
    await this.setEnabled(false)
  }

  snapshot(): MicMuteSnapshot {
    return {
      mode: this.mode,
      packageName: this.packageName,
      packages: this.packages,
      packagesLoading: this.packagesLoading,
      active: this.active,
      appliedMode: this.appliedMode,
      appliedPackage: this.appliedPackage,
      appliedSerial: this.appliedSerial,
      appliedStableKey: this.appliedStableKeyValue,
      checking: this.checking,
      note: this.note,
      error: this.errorValue,
      selectionLocked: this.selectionLocked,
      packagesDescription: this.packagesDescription(),
      statusText: this.statusText(),
      blockingReason: this.blockingReason(!this.active),
      preview: this.preview()
    }
  }

  private async performMicMuteCommand(
    label: string,
    args: string[],
    onSuccess: () => Promise<string>
  ): Promise<void> {
    if (!this.host.acquireBusy()) return
    this.errorValue = null
    this.host.changed()
    try {
      const output = await this.host.adb.run(args)
      const body = output.combined
      if (!output.isSuccess || body.toLowerCase().includes('error:')) {
        const detail = body || `adb exit ${output.exitCode}`
        this.setError(`${label}失败\n${detail}`)
        this.host.log(
          'error',
          `${label}失败`,
          [output.command, body].filter(Boolean).join('\n')
        )
        return
      }
      const message = await onSuccess()
      this.host.log(
        'success',
        `${label}成功`,
        [message, body, output.command].filter(Boolean).join('\n')
      )
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      this.setError(`${label}出错\n${message}`)
      this.host.log('error', `${label}出错`, message)
    } finally {
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  private async releaseAppMute(
    packageName: string,
    serial: string,
    device: AdbDevice
  ): Promise<void> {
    const defaultArgs = micMuteAppModeArgs(
      packageName,
      serial,
      'default'
    )
    const allowArgs = micMuteAppModeArgs(packageName, serial, 'allow')
    if (defaultArgs.length === 0 || allowArgs.length === 0) {
      this.setError('麦克风静音命令参数无效')
      return
    }
    if (!this.host.acquireBusy()) return
    this.errorValue = null
    this.host.changed()
    const commands = [this.host.adb.display(defaultArgs)]
    try {
      const first = await this.host.adb.run(defaultArgs)
      const firstBody = first.combined
      if (
        !first.isSuccess ||
        firstBody.toLowerCase().includes('error:')
      ) {
        const detail = firstBody || `adb exit ${first.exitCode}`
        this.setError(`收音恢复失败\n${detail}`)
        this.host.log(
          'error',
          '解除麦克风静音失败',
          [first.command, detail].join('\n')
        )
        return
      }

      let mode = await this.readAppOpsMode(packageName, serial)
      let usedAllow = false
      if (micMuteModeBlocksMic(mode)) {
        usedAllow = true
        commands.push(this.host.adb.display(allowArgs))
        const second = await this.host.adb.run(allowArgs)
        const secondBody = second.combined
        if (
          !second.isSuccess ||
          secondBody.toLowerCase().includes('error:')
        ) {
          const detail = secondBody || `adb exit ${second.exitCode}`
          this.setError(`收音恢复失败\n${detail}`)
          this.host.log(
            'error',
            '解除麦克风静音失败',
            [...commands, detail].join('\n')
          )
          return
        }
        mode = await this.readAppOpsMode(packageName, serial)
      }

      this.stateCheckedSerial = serial
      if (micMuteModeBlocksMic(mode)) {
        this.applyState('app', packageName, device)
        const note =
          `已执行解除命令，但设备仍回报 ${mode ?? '静音'}，` +
          '可能被系统权限策略锁定（请检查系统隐私/权限设置）。'
        this.note = note
        this.setError(note)
        this.host.log(
          'warning',
          '解除麦克风静音未生效',
          `${commands.join('\n')}\n设备状态  ${mode ?? '未知'}`
        )
        return
      }

      this.clearAppliedState(device)
      this.note = usedAllow
        ? `应用 ${packageName} 已恢复麦克风（该机型 default 仍是静音，已改用 allow）`
        : `应用 ${packageName} 已恢复麦克风`
      this.host.log(
        'success',
        '解除麦克风静音成功',
        `${commands.join('\n')}\n设备状态  ${mode ?? '未知'}`
      )
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      this.setError(`收音恢复失败\n${message}`)
      this.host.log(
        'error',
        '解除麦克风静音出错',
        `${commands.join('\n')}\n${message}`
      )
    } finally {
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  private async readAppOpsMode(
    packageName: string,
    serial: string
  ): Promise<string | null> {
    const args = micMuteQueryArgs('app', packageName, serial)
    if (args.length === 0) return null
    try {
      const output = await this.host.adb.run(args)
      if (!output.isSuccess) return null
      return parseAppOpsRecordAudioMode(
        output.stdoutText || output.combined
      )
    } catch {
      return null
    }
  }

  private blockingReason(enabling: boolean): string {
    return micMuteBlockingReason({
      adbMissing: this.host.adbMissing,
      busy: this.host.busy,
      selectedSerial: this.host.selectedSerial,
      targetSerial: this.host.targetSerial,
      enabling,
      virtualMicActive: this.host.virtualMicActive,
      active: this.active,
      mode: this.mode,
      packageName: this.packageName,
      appliedStableKey: this.appliedStableKeyValue,
      currentStableKey: this.host.targetDevice
        ? stableKey(this.host.targetDevice)
        : null
    })
  }

  private preview(): string {
    const enabling = !this.active
    const mode = enabling ? this.mode : this.appliedMode ?? this.mode
    const packageName = enabling
      ? this.packageName.trim()
      : this.appliedPackage ?? this.packageName.trim()
    const args = micMuteArgs(
      mode,
      packageName,
      this.host.targetSerial,
      enabling
    )
    return args.length > 0 ? this.host.adb.display(args) : ''
  }

  private packagesDescription(): string {
    if (this.packagesLoading) return '正在加载设备应用'
    if (!this.host.targetSerial) return '连接设备后可选取应用'
    if (this.packagesSerial === this.host.targetSerial) {
      return (
        `${this.packages.length} 个候选应用（含默认包）\n` +
        this.host.targetSerial
      )
    }
    return '输入包名，或刷新后选取应用'
  }

  private statusText(): string {
    const serial =
      this.host.targetSerial ?? this.appliedSerial ?? '未知设备'
    if (this.appliedMode === 'app') {
      const packageName = this.appliedPackage ?? this.packageName.trim()
      return `应用录音已静音\n${packageName}\n${serial}`
    }
    if (this.appliedMode === 'device') {
      return `整个设备已静音\n${serial}`
    }
    return `录音已静音\n${serial}`
  }

  private applyState(
    mode: MicMuteMode,
    packageName: string | null,
    device: AdbDevice
  ): void {
    this.active = true
    this.appliedMode = mode
    this.appliedPackage = mode === 'app' ? packageName : null
    this.appliedSerial = device.serial
    this.appliedStableKeyValue = stableKey(device)
    this.states[stableKey(device)] = {
      mode,
      packageName: mode === 'app' ? packageName : null,
      serial: device.serial,
      updatedAt: new Date().toISOString()
    }
    this.persist()
  }

  private clearAppliedState(device: AdbDevice | null): void {
    this.active = false
    this.appliedMode = null
    this.appliedPackage = null
    this.appliedSerial = null
    this.appliedStableKeyValue = null
    if (device) {
      delete this.states[stableKey(device)]
      this.persist()
    }
  }

  private persist(): void {
    this.host.settings.update({ micMuteStates: this.states })
  }

  private setError(message: string): void {
    this.errorValue = message
    this.host.changed()
  }
}

