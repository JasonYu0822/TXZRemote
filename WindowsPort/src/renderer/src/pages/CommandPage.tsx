import { useState, type JSX } from 'react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  CommandBlock,
  ConfirmDialog,
  DeviceContext,
  InlineWarning,
  TextInput,
  useRemoteDraft,
  displayDeviceName
} from '../components/ui'

const samples = [
  ['应用包名', 'shell pm list packages'],
  ['前台 Activity', 'shell dumpsys activity activities'],
  ['屏幕尺寸', 'shell wm size'],
  ['系统属性', 'shell getprop'],
  ['最近日志', 'shell logcat -d -t 200'],
  ['重启设备', 'reboot']
] as const

export function CommandPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const [rebootCommand, setRebootCommand] = useState<string | null>(null)
  const command = useRemoteDraft(snapshot.freeCommand, (value) => {
    void api.setFreeCommand(value)
  })
  const targetName = snapshot.targetDevice
    ? displayDeviceName(snapshot.targetDevice, snapshot.nicknames)
    : '当前目标'
  const samplesDisabled =
    snapshot.busy || snapshot.adbMissing || !snapshot.targetSerial

  async function execute(): Promise<void> {
    if (command.value !== snapshot.freeCommand) {
      await api.setFreeCommand(command.value)
    }
    await api.runFreeCommand()
  }

  async function runSample(value: string, requiresConfirmation: boolean): Promise<void> {
    if (requiresConfirmation) {
      setRebootCommand(value)
      return
    }
    await perform(async () => {
      await api.setFreeCommand(value)
      await api.runFreeCommand()
    })
  }

  return (
    <div className="workspace-page workspace-page--command">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <Card title="执行命令" subtitle="从子命令开始输入，设备命令自动带上当前目标。">
        <div className="adaptive-row adaptive-row--bottom">
          <TextInput
            mono
            value={command.value}
            placeholder="shell …"
            onFocus={command.onFocus}
            onBlur={command.onBlur}
            onChange={(event) => command.setValue(event.target.value)}
            onKeyDown={(event) => {
              if (event.key !== 'Enter') return
              event.preventDefault()
              if (snapshot.canRunFreeCommand) void perform(execute)
            }}
          />
          <ActionButton
            size="large"
            variant="primary"
            disabled={!snapshot.canRunFreeCommand}
            onClick={() => void perform(execute)}
          >
            执行
          </ActionButton>
        </div>

        {snapshot.freeCommandPreview ? (
          <CommandBlock command={snapshot.freeCommandPreview} />
        ) : null}
        {!snapshot.canRunFreeCommand &&
        snapshot.freeCommand.trim() &&
        snapshot.freeCommandBlockingReason ? (
          <InlineWarning>{snapshot.freeCommandBlockingReason}</InlineWarning>
        ) : null}
      </Card>

      <section className="quick-commands">
        <h2>快捷命令</h2>
        <div className="button-row">
          {samples.map(([label, value]) => (
            <ActionButton
              key={label}
              disabled={samplesDisabled}
              onClick={() => void runSample(value, value === 'reboot')}
            >
              {label}
            </ActionButton>
          ))}
        </div>
      </section>

      {rebootCommand ? (
        <ConfirmDialog
          title="重启设备"
          message={
            <>
              {targetName}
              <br />
              重启将中断正在运行的应用与调试会话。
            </>
          }
          confirmLabel="重启"
          danger
          onCancel={() => setRebootCommand(null)}
          onConfirm={() => {
            const value = rebootCommand
            setRebootCommand(null)
            void perform(async () => {
              await api.setFreeCommand(value)
              await api.runFreeCommand()
            })
          }}
        />
      ) : null}
    </div>
  )
}

