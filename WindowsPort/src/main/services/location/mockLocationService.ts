import type {
  AdbDevice,
  LogLevel,
  MockLocationPlace,
  MockLocationProvider,
  MockLocationSnapshot
} from '../../../shared/domain'
import {
  deviceToolBlockingReason,
  type DeviceToolState
} from '../../../shared/model/commands'
import { stableKey } from '../../../shared/model/device'
import {
  addTestProviderArgs,
  androidVersionSupportsTestProvider,
  appOpsGetArgs,
  appOpsSetArgs,
  formatAccuracy,
  isValidAccuracy,
  isValidCoordinate,
  isLocationEnabledArgs,
  mockLocationBlocksTargetSwitch,
  mockLocationProtectedStableKey,
  outputIndicatesMissingProvider,
  parseLocationEnabled,
  parseMockLocationAppOpsMode,
  providerTitle,
  removeTestProviderArgs,
  setLocationEnabledArgs,
  setProviderEnabledArgs,
  setProviderLocationArgs
} from '../../../shared/model/mockLocation'
import { adbOutputIndicatesFailure } from '../adb/adbFailure'
import type { AdbRunner, AdbOutput } from '../adb/adbRunner'
import type {
  PersistedSettings,
  SettingsStore,
  StoredMockLocationState
} from '../settings/settingsStore'

export interface MockLocationHost {
  readonly adb: AdbRunner
  readonly settings: SettingsStore
  readonly targetSerial: string | null
  readonly targetDevice: AdbDevice | null
  readonly selectedSerial: string | null
  readonly selectedStableKey: string | null
  readonly busy: boolean
  readonly adbMissing: boolean
  acquireBusy(): boolean
  releaseBusy(): void
  log(level: LogLevel, text: string, detail?: string | null): void
  changed(): void
}

interface CleanupResult {
  providerCleaned: boolean
  failures: string[]
  commands: string[]
}

interface CommandOutcome {
  succeeded: boolean
  providerMissing: boolean
}

export class MockLocationService {
  private active = false
  private cleanupPending = false
  private statusNote: string | null = null
  private errorValue: string | null = null
  private appliedPlace: MockLocationPlace | null = null
  private appliedProvider: MockLocationProvider | null = null
  private appliedAccuracy: number | null = null
  private appliedSerial: string | null = null
  private appliedStableKey: string | null = null
  private restoredStableKey: string | null = null
  private states: Record<string, StoredMockLocationState>
  private lastPlace: MockLocationPlace | null

  constructor(private readonly host: MockLocationHost) {
    this.states = host.settings.current.mockLocationStates
    this.lastPlace = host.settings.current.mockLocationLastPlace
  }

  get protectedStableKey(): string | null {
    return mockLocationProtectedStableKey({
      active: this.active,
      cleanupPending: this.cleanupPending,
      selectedStableKey: this.host.selectedStableKey,
      appliedStableKey: this.appliedStableKey,
      storedStableKeys: Object.keys(this.states)
    })
  }

  get activeState(): boolean {
    return this.active
  }

  get cleanupPendingState(): boolean {
    return this.cleanupPending
  }

  get stateError(): string | null {
    return this.errorValue
  }

  blocksTargetSwitch(device: AdbDevice): boolean {
    return mockLocationBlocksTargetSwitch({
      active: this.active,
      cleanupPending: this.cleanupPending,
      protectedStableKey: this.protectedStableKey,
      currentSerial: this.host.targetSerial,
      requestedSerial: device.serial,
      requestedStableKey: stableKey(device)
    })
  }

  targetSwitchBlockingReason(device: AdbDevice): string | null {
    if (!this.blocksTargetSwitch(device)) return null
    if (this.cleanupPending) {
      return '定位设置尚未恢复，请在位置模拟中重试恢复。'
    }
    if (this.protectedStableKey !== null) {
      return '有虚拟定位记录尚未清理，请重新连接原设备并先停止虚拟定位。'
    }
    return '请先在位置模拟中停止定位，再切换设备。'
  }

  clearError(): void {
    this.errorValue = null
    this.host.changed()
  }

  adopt(
    place: MockLocationPlace,
    provider: MockLocationProvider,
    accuracy: number
  ): void {
    if (!isValidCoordinate(place.coordinate)) return
    this.lastPlace = place
    this.host.settings.update({
      mockLocationLastPlace: place
    })
    void provider
    void accuracy
    this.host.changed()
  }

  restoreForTarget(): void {
    const device = this.host.targetDevice
    if (!device) {
      if (
        this.active ||
        this.cleanupPending ||
        this.appliedPlace ||
        this.appliedProvider ||
        this.restoredStableKey
      ) {
        this.clearApplied(null)
      }
      this.statusNote = null
      this.host.changed()
      return
    }

    const key = stableKey(device)
    const stored = this.states[key]
    if (!stored) {
      if (
        this.restoredStableKey === key &&
        !this.active &&
        !this.cleanupPending
      ) {
        return
      }
      this.clearApplied(null)
      this.restoredStableKey = key
      this.statusNote = null
      this.host.changed()
      return
    }

    const providerRemoved = stored.providerRemoved === true
    if (
      this.restoredStableKey === key &&
      this.appliedSerial === device.serial &&
      this.active !== providerRemoved &&
      this.cleanupPending === providerRemoved
    ) {
      return
    }

    this.restoredStableKey = key
    this.active = !providerRemoved
    this.cleanupPending = providerRemoved
    this.appliedPlace = stored.place
    this.appliedProvider = stored.provider
    this.appliedAccuracy = stored.accuracy
    this.appliedSerial = device.serial
    this.appliedStableKey = key
    this.statusNote = providerRemoved
      ? '模拟定位已移除，系统设置尚未恢复。请重试恢复。'
      : '已恢复本机定位记录，可更新位置或停止。'
    if (stored.serial !== device.serial) {
      this.states[key] = { ...stored, serial: device.serial }
      this.persist()
    }
    this.host.changed()
  }

  async apply(
    place: MockLocationPlace,
    provider: MockLocationProvider,
    accuracy: number
  ): Promise<void> {
    if (this.cleanupPending) {
      this.setError('请先重试恢复上次会话的系统设置')
      return
    }
    const reason = this.deviceReason()
    if (reason) {
      this.setError(reason)
      this.host.log('warning', '无法开启虚拟定位', reason)
      return
    }
    if (!isValidCoordinate(place.coordinate)) {
      this.setError('目的地坐标无效')
      return
    }
    if (!isValidAccuracy(accuracy)) {
      this.setError('精度应在 1–1000 米之间')
      return
    }
    const serial = this.host.targetSerial
    const device = this.host.targetDevice
    if (!serial || !device || !this.host.acquireBusy()) return

    this.errorValue = null
    this.statusNote = '正在写入 Android test provider…'
    this.host.changed()
    const commands: string[] = []
    let originalLocationEnabled: boolean | null = null
    let originalMockAppOps: string | null = null
    let changedLocationEnabled = false
    let changedMockAppOps = false
    let providerMutationStarted = false

    try {
      const versionArgs = [
        '-s',
        serial,
        'shell',
        'getprop',
        'ro.build.version.sdk'
      ]
      commands.push(this.host.adb.display(versionArgs))
      const versionOutput = await this.safeRun(versionArgs, 5_000)
      if (
        versionOutput?.isSuccess &&
        !adbOutputIndicatesFailure(versionOutput.combined)
      ) {
        const sdk = versionOutput.stdoutText.trim()
        if (!androidVersionSupportsTestProvider(sdk)) {
          throw new Error(
            `当前设备 Android ${sdk} 不支持 test provider；需要 Android 12 及以上`
          )
        }
      }

      const enabledQuery = isLocationEnabledArgs(serial)
      commands.push(this.host.adb.display(enabledQuery))
      const enabledOutput = await this.safeRun(enabledQuery)
      if (
        enabledOutput?.isSuccess &&
        !adbOutputIndicatesFailure(enabledOutput.combined)
      ) {
        originalLocationEnabled = parseLocationEnabled(
          enabledOutput.stdoutText || enabledOutput.combined
        )
      }
      if (originalLocationEnabled !== true) {
        const args = setLocationEnabledArgs(serial, true)
        commands.push(this.host.adb.display(args))
        await this.runCommand(args, '开启定位总开关')
        changedLocationEnabled = true
      }

      const appOpsQuery = appOpsGetArgs(serial)
      commands.push(this.host.adb.display(appOpsQuery))
      const appOpsOutput = await this.safeRun(appOpsQuery)
      if (
        appOpsOutput?.isSuccess &&
        !adbOutputIndicatesFailure(appOpsOutput.combined)
      ) {
        originalMockAppOps = parseMockLocationAppOpsMode(
          appOpsOutput.stdoutText || appOpsOutput.combined
        )
      }
      const appOpsSet = appOpsSetArgs(serial, 'allow')
      commands.push(this.host.adb.display(appOpsSet))
      await this.runCommand(appOpsSet, '允许 shell 模拟位置')
      changedMockAppOps = true

      const removeArgs = removeTestProviderArgs(serial, provider)
      commands.push(this.host.adb.display(removeArgs))
      providerMutationStarted = true
      await this.safeRun(removeArgs)

      const addArgs = addTestProviderArgs(serial, provider)
      commands.push(this.host.adb.display(addArgs))
      let addOutput = await this.host.adb.run(addArgs)
      if (
        !addOutput.isSuccess ||
        adbOutputIndicatesFailure(addOutput.combined)
      ) {
        await this.safeRun(removeArgs)
        addOutput = await this.host.adb.run(addArgs)
      }
      this.validate(addOutput, `添加 ${providerTitle(provider)} test provider`)

      const enableArgs = setProviderEnabledArgs(serial, provider, true)
      commands.push(this.host.adb.display(enableArgs))
      await this.runCommand(
        enableArgs,
        `启用 ${providerTitle(provider)} test provider`
      )

      const locationArgs = setProviderLocationArgs(
        serial,
        provider,
        place.coordinate,
        accuracy
      )
      commands.push(this.host.adb.display(locationArgs))
      await this.runCommand(locationArgs, '写入虚拟位置')

      if (this.host.targetSerial !== serial) {
        throw new Error('写入过程中目标设备发生变化，已停止')
      }

      const state: StoredMockLocationState = {
        provider,
        place,
        accuracy,
        serial,
        locationEnabledOriginally: originalLocationEnabled,
        mockLocationAppOpsOriginally: originalMockAppOps,
        providerRemoved: false,
        updatedAt: new Date().toISOString()
      }
      this.states[stableKey(device)] = state
      this.lastPlace = place
      this.persist()
      this.applyState(state, device)
      this.statusNote =
        `已写入 ${place.name}；目标应用若检查 Location.isMock() 仍可能拒绝。 ` +
        '退出应用时会尝试自动清理。'
      this.host.log('success', '虚拟定位已开启', commands.join('\n'))
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      const needsCleanup =
        changedLocationEnabled || changedMockAppOps || providerMutationStarted
      const cleanup = needsCleanup
        ? await this.cleanup(
            serial,
            provider,
            originalLocationEnabled,
            originalMockAppOps,
            {
              removeProvider: providerMutationStarted,
              restoreAppOps: changedMockAppOps,
              restoreLocation: changedLocationEnabled
            }
          )
        : null
      this.errorValue = `位置模拟启动失败\n${message}`
      if (
        cleanup &&
        (!cleanup.providerCleaned || cleanup.failures.length > 0)
      ) {
        const state: StoredMockLocationState = {
          provider,
          place,
          accuracy,
          serial,
          locationEnabledOriginally: originalLocationEnabled,
          mockLocationAppOpsOriginally: originalMockAppOps,
          providerRemoved: cleanup.providerCleaned,
          updatedAt: new Date().toISOString()
        }
        this.states[stableKey(device)] = state
        this.persist()
        this.applyState(state, device)
        this.statusNote = cleanup.providerCleaned
          ? '模拟定位已移除，请重试恢复系统设置。'
          : '清理未完成，已保留记录。请重试恢复。'
      } else {
        this.statusNote = null
      }
      this.host.log(
        'error',
        '虚拟定位开启失败',
        [
          commands.join('\n'),
          message,
          cleanup?.failures.length
            ? `清理失败\n${cleanup.failures.join('\n')}`
            : null
        ]
          .filter(Boolean)
          .join('\n')
      )
    } finally {
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  async update(
    place: MockLocationPlace,
    accuracy: number
  ): Promise<void> {
    if (this.cleanupPending) {
      this.setError('请先重试恢复上次会话的系统设置')
      return
    }
    const reason = this.deviceReason()
    if (reason) {
      this.setError(reason)
      return
    }
    const provider = this.appliedProvider
    const device = this.host.targetDevice
    const record = device ? this.states[stableKey(device)] : undefined
    if (
      !provider ||
      !record ||
      record.providerRemoved === true ||
      !device ||
      this.appliedStableKey !== stableKey(device)
    ) {
      this.setError('当前设备没有可更新的虚拟定位')
      return
    }
    if (!isValidCoordinate(place.coordinate)) {
      this.setError('目的地坐标无效')
      return
    }
    if (!isValidAccuracy(accuracy)) {
      this.setError('精度应在 1–1000 米之间')
      return
    }
    const serial = this.host.targetSerial
    if (!serial) return
    const args = setProviderLocationArgs(
      serial,
      provider,
      place.coordinate,
      accuracy
    )
    if (args.length === 0 || !this.host.acquireBusy()) return

    this.errorValue = null
    this.host.changed()
    try {
      await this.runCommand(args, '更新虚拟位置')
      const state: StoredMockLocationState = {
        provider,
        place,
        accuracy,
        serial,
        locationEnabledOriginally: record.locationEnabledOriginally,
        mockLocationAppOpsOriginally: record.mockLocationAppOpsOriginally,
        providerRemoved: false,
        updatedAt: new Date().toISOString()
      }
      this.states[stableKey(device)] = state
      this.lastPlace = place
      this.persist()
      this.applyState(state, device)
      this.statusNote = `位置已更新为 ${place.name}。`
      this.host.log(
        'success',
        '虚拟位置已更新',
        `${place.coordinate.latitude.toFixed(7)},${place.coordinate.longitude.toFixed(7)}\n${this.host.adb.display(args)}`
      )
    } catch (error) {
      const message =
        error instanceof Error ? error.message : String(error)
      this.setError(`设备位置更新失败\n${message}`)
      this.host.log('error', '虚拟位置更新失败', message)
    } finally {
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  async stop(): Promise<void> {
    const reason = this.deviceReason()
    if (reason) {
      this.setError(reason)
      return
    }
    const device = this.host.targetDevice
    const serial = this.host.targetSerial
    if (!device || !serial) {
      this.setError('当前设备没有可清理的虚拟定位记录')
      return
    }
    const stored = this.states[stableKey(device)]
    if (!stored) {
      this.setError('当前设备没有可清理的虚拟定位记录')
      return
    }
    if (!this.host.acquireBusy()) return

    this.errorValue = null
    this.statusNote =
      stored.providerRemoved === true
        ? '正在重试恢复 AppOps 和定位总开关…'
        : '正在停止并清理 test provider…'
    this.host.changed()
    try {
      const result = await this.cleanup(
        serial,
        stored.provider,
        stored.locationEnabledOriginally,
        stored.mockLocationAppOpsOriginally,
        { removeProvider: stored.providerRemoved !== true }
      )
      if (result.providerCleaned) {
        if (result.failures.length === 0) {
          this.clearApplied(device)
          this.statusNote = '已停止虚拟定位并恢复相关系统状态。'
          this.host.log(
            'success',
            '虚拟定位已停止',
            result.commands.join('\n')
          )
        } else {
          const pending: StoredMockLocationState = {
            ...stored,
            serial,
            providerRemoved: true,
            updatedAt: new Date().toISOString()
          }
          this.states[stableKey(device)] = pending
          this.persist()
          this.applyState(pending, device)
          this.statusNote =
            'test provider 已移除，但部分系统状态恢复失败；已保留恢复记录。'
          this.setError(result.failures.join('\n'))
        }
      } else {
        const detail =
          result.failures.length > 0
            ? result.failures.join('\n')
            : '无法移除 test provider'
        this.applyState(stored, device)
        this.setError(`位置模拟停止失败\n${detail}`)
        this.statusNote = '清理失败，记录已保留，可稍后重试。'
        this.host.log(
          'error',
          '停止虚拟定位失败',
          `${result.commands.join('\n')}\n${detail}`
        )
      }
    } finally {
      this.host.releaseBusy()
      this.host.changed()
    }
  }

  async stopForTermination(): Promise<void> {
    const targetKey = this.host.targetDevice
      ? stableKey(this.host.targetDevice)
      : null
    const stable =
      this.appliedStableKey ??
      (targetKey && this.states[targetKey] ? targetKey : null)
    if (!stable) return
    const stored = this.states[stable]
    if (!stored) return

    for (let index = 0; index < 8 && this.host.busy; index += 1) {
      await new Promise((resolve) => setTimeout(resolve, 100))
    }
    if (this.host.busy) {
      this.host.log(
        'warning',
        '退出前跳过虚拟定位清理',
        '另一个 adb 操作仍未结束'
      )
      return
    }
    const serial =
      stored.serial ?? this.appliedSerial ?? this.host.targetSerial
    if (!serial || !this.host.acquireBusy()) return
    try {
      const result = await this.cleanup(
        serial,
        stored.provider,
        stored.locationEnabledOriginally,
        stored.mockLocationAppOpsOriginally,
        {
          timeoutMs: 1_200,
          removeProvider: stored.providerRemoved !== true,
          disableProvider: false,
          deadline: Date.now() + 3_200
        }
      )
      if (result.providerCleaned) {
        if (result.failures.length === 0) {
          delete this.states[stable]
        } else {
          this.states[stable] = {
            ...stored,
            serial,
            providerRemoved: true,
            updatedAt: new Date().toISOString()
          }
        }
        this.persist()
      }
      const fullyCleaned =
        result.providerCleaned && result.failures.length === 0
      this.host.log(
        fullyCleaned
          ? 'info'
          : result.providerCleaned
            ? 'warning'
            : 'error',
        fullyCleaned
          ? '退出前已清理虚拟定位'
          : result.providerCleaned
            ? '退出前已移除虚拟定位 provider，但系统状态未完全恢复'
            : '退出前虚拟定位清理失败',
        [...result.commands, ...result.failures].join('\n')
      )
    } finally {
      this.host.releaseBusy()
    }
  }

  snapshot(): MockLocationSnapshot {
    return {
      active: this.active,
      cleanupPending: this.cleanupPending,
      statusNote: this.statusNote,
      error: this.errorValue,
      appliedPlace: this.appliedPlace,
      appliedProvider: this.appliedProvider,
      appliedAccuracy: this.appliedAccuracy,
      appliedSerial: this.appliedSerial,
      appliedStableKey: this.appliedStableKey,
      lastPlace: this.lastPlace,
      statusText: this.statusText()
    }
  }

  private statusText(): string {
    if (!this.appliedPlace || !this.appliedProvider) {
      return this.cleanupPending
        ? 'test provider 已移除，等待恢复系统状态'
        : '虚拟定位已开启'
    }
    const serial =
      this.host.targetSerial ?? this.appliedSerial ?? '未知设备'
    return (
      `${providerTitle(this.appliedProvider)}  ${this.appliedPlace.name}\n` +
      `${this.appliedPlace.coordinate.latitude.toFixed(7)},` +
      `${this.appliedPlace.coordinate.longitude.toFixed(7)}\n${serial}`
    )
  }

  private deviceReason(): string {
    const state: DeviceToolState = {
      adbMissing: this.host.adbMissing,
      busy: this.host.busy,
      selectedSerial: this.host.selectedSerial,
      targetSerial: this.host.targetSerial
    }
    return deviceToolBlockingReason(state)
  }

  private async cleanup(
    serial: string,
    provider: MockLocationProvider,
    locationEnabledOriginally: boolean | null,
    mockLocationAppOpsOriginally: string | null,
    options: {
      timeoutMs?: number
      removeProvider?: boolean
      disableProvider?: boolean
      restoreAppOps?: boolean
      restoreLocation?: boolean
      deadline?: number | null
    } = {}
  ): Promise<CleanupResult> {
    const timeoutMs = options.timeoutMs ?? 15_000
    const removeProvider = options.removeProvider ?? true
    const disableProvider = options.disableProvider ?? true
    const restoreAppOps = options.restoreAppOps ?? true
    const restoreLocation = options.restoreLocation ?? true
    const deadline = options.deadline ?? null
    const failures: string[] = []
    const commands: string[] = []
    let providerCleaned = !removeProvider

    if (removeProvider) {
      if (disableProvider) {
        const args = setProviderEnabledArgs(serial, provider, false)
        commands.push(this.host.adb.display(args))
        await this.runCleanupCommand(args, timeoutMs, deadline)
      }

      const args = removeTestProviderArgs(serial, provider)
      commands.push(this.host.adb.display(args))
      const outcome = await this.runCleanupCommand(args, timeoutMs, deadline)
      providerCleaned = outcome.succeeded || outcome.providerMissing
      if (!providerCleaned) {
        failures.push(`移除 ${providerTitle(provider)} test provider 失败`)
      }
    }

    if (!providerCleaned) {
      return { providerCleaned, failures, commands }
    }

    const parallel: Promise<void>[] = []
    if (restoreAppOps && mockLocationAppOpsOriginally !== 'allow') {
      const args = appOpsSetArgs(
        serial,
        mockLocationAppOpsOriginally ?? 'default'
      )
      if (args.length === 0) {
        failures.push('mock_location AppOps 恢复失败，命令参数无效')
      } else {
        commands.push(this.host.adb.display(args))
        parallel.push(
          this.runCleanupCommand(args, timeoutMs, deadline).then((outcome) => {
            if (!outcome.succeeded) failures.push('恢复 mock_location AppOps 失败')
          })
        )
      }
    }
    if (restoreLocation && locationEnabledOriginally === false) {
      const args = setLocationEnabledArgs(serial, false)
      if (args.length === 0) {
        failures.push('定位总开关恢复失败，命令参数无效')
      } else {
        commands.push(this.host.adb.display(args))
        parallel.push(
          this.runCleanupCommand(args, timeoutMs, deadline).then((outcome) => {
            if (!outcome.succeeded) failures.push('恢复定位总开关失败')
          })
        )
      }
    }
    await Promise.all(parallel)
    return { providerCleaned: true, failures, commands }
  }

  private async runCleanupCommand(
    args: string[],
    timeoutMs: number,
    deadline: number | null
  ): Promise<CommandOutcome> {
    if (args.length === 0) {
      return { succeeded: false, providerMissing: false }
    }
    let effectiveTimeout = timeoutMs
    if (deadline !== null) {
      const remaining = deadline - Date.now()
      if (remaining <= 350) {
        return { succeeded: false, providerMissing: false }
      }
      effectiveTimeout = Math.min(
        effectiveTimeout,
        Math.max(250, remaining - 1_050)
      )
    }
    try {
      const output = await this.host.adb.run(args, effectiveTimeout)
      return {
        succeeded:
          output.isSuccess && !adbOutputIndicatesFailure(output.combined),
        providerMissing: outputIndicatesMissingProvider(output.combined)
      }
    } catch {
      return { succeeded: false, providerMissing: false }
    }
  }

  private async safeRun(
    args: string[],
    timeoutMs = 15_000
  ): Promise<AdbOutput | null> {
    try {
      return await this.host.adb.run(args, timeoutMs)
    } catch {
      return null
    }
  }

  private async runCommand(args: string[], label: string): Promise<void> {
    if (args.length === 0) {
      throw new Error(`${label}未执行，缺少命令参数`)
    }
    const output = await this.host.adb.run(args)
    this.validate(output, label)
  }

  private validate(output: AdbOutput, label: string): void {
    const body = output.combined
    if (!output.isSuccess || adbOutputIndicatesFailure(body)) {
      const detail = body || `adb exit ${output.exitCode}`
      throw new Error(`${label}执行失败\n${detail}`)
    }
  }

  private applyState(
    state: StoredMockLocationState,
    device: AdbDevice
  ): void {
    const providerRemoved = state.providerRemoved === true
    this.active = !providerRemoved
    this.cleanupPending = providerRemoved
    this.appliedPlace = state.place
    this.appliedProvider = state.provider
    this.appliedAccuracy = state.accuracy
    this.appliedSerial = device.serial
    this.appliedStableKey = stableKey(device)
    this.restoredStableKey = stableKey(device)
    this.lastPlace = state.place
    this.host.changed()
  }

  private clearApplied(device: AdbDevice | null): void {
    this.active = false
    this.cleanupPending = false
    this.appliedPlace = null
    this.appliedProvider = null
    this.appliedAccuracy = null
    this.appliedSerial = null
    this.appliedStableKey = null
    this.restoredStableKey = null
    if (device) {
      delete this.states[stableKey(device)]
      this.persist()
    }
  }

  private persist(): void {
    const update: Partial<PersistedSettings> = {
      mockLocationStates: this.states,
      mockLocationLastPlace: this.lastPlace
    }
    this.host.settings.update(update)
  }

  private setError(message: string): void {
    this.errorValue = message
    this.host.changed()
  }
}

