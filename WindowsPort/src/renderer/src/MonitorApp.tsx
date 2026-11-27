import type { JSX } from 'react'
import { api } from './api'
import { icons } from './icons'
import { useAppStore } from './store'
import { MirrorViewport } from './components/MirrorViewport'
import {
  ActionButton,
  GlyphIcon,
  InlineWarning,
  Spinner,
  TextInput,
  Toggle,
  displayDeviceName,
  useRemoteDraft
} from './components/ui'

export function MonitorApp(): JSX.Element {
  const { snapshot, mirror, actionError, perform } = useAppStore()
  const text = useRemoteDraft(snapshot.voiceText, (value) => {
    void api.setBroadcastText(value)
  })
  const running =
    mirror.phase === 'starting' ||
    mirror.phase === 'waitingForVideo' ||
    mirror.phase === 'streaming' ||
    mirror.phase === 'stopping'
  const target = snapshot.targetDevice
  const targetName = target
    ? displayDeviceName(target, snapshot.nicknames)
    : snapshot.targetSerial
      ? '所选设备已断开'
      : '未选择设备'

  async function sendNow(): Promise<void> {
    await api.setBroadcastText(text.value)
    await api.sendBroadcast()
  }

  return (
    <div className="monitor-shell">
      <header className="monitor-toolbar">
        <div className="monitor-toolbar__copy">
          <div className="monitor-toolbar__title">
            <GlyphIcon icon={icons.navMirror} size={15} />
            <strong>设备画面</strong>
          </div>
          <div className="monitor-toolbar__meta">
            <span>
              <GlyphIcon icon={icons.target} size={12} />
              {targetName}
            </span>
            {mirror.videoSize ? (
              <code>
                {Math.round(mirror.videoSize.width)} ×{' '}
                {Math.round(mirror.videoSize.height)}
              </code>
            ) : null}
            <span>{mirror.statusText}</span>
          </div>
          {mirror.statusDetail && mirror.statusDetail !== mirror.statusText ? (
            <span className="monitor-toolbar__detail">{mirror.statusDetail}</span>
          ) : null}
        </div>
        <div className="monitor-toolbar__actions">
          {running ? (
            <ActionButton
              disabled={!mirror.canStop}
              onClick={() => void perform(() => api.stopMirror())}
            >
              停止画面
            </ActionButton>
          ) : (
            <ActionButton
              disabled={!mirror.canStart || snapshot.busy || snapshot.adbMissing}
              onClick={() => void perform(() => api.startMirror())}
            >
              连接画面
            </ActionButton>
          )}
          <Toggle
            checked={mirror.controlEnabled}
            disabled={!mirror.canChangeControlMode || snapshot.busy}
            label="允许键鼠控制"
            onChange={(enabled) =>
              void perform(() => api.setMirrorControl(enabled))
            }
          />
          {mirror.phase === 'starting' || mirror.phase === 'stopping' ? (
            <Spinner />
          ) : null}
        </div>
      </header>

      <main className="monitor-stage">
        <MirrorViewport
          mirror={mirror}
          screenState={snapshot.deviceScreenState}
          monitor
        />
      </main>

      <footer className="monitor-voice">
        <span>文字指令</span>
        <TextInput
          value={text.value}
          placeholder="输入指令"
          aria-label="监控窗口文字指令"
          onFocus={text.onFocus}
          onBlur={text.onBlur}
          onChange={(event) => text.setValue(event.target.value)}
          onKeyDown={(event) => {
            if (event.key !== 'Enter') return
            event.preventDefault()
            if (snapshot.canSendBroadcast) {
              void perform(sendNow)
            }
          }}
        />
        <ActionButton
          icon={icons.send}
          disabled={!snapshot.canSendBroadcast}
          title="向当前设备发送文字广播"
          onClick={() => void perform(sendNow)}
        >
          发送
        </ActionButton>
        {!snapshot.canSendBroadcast && snapshot.broadcastBlockingReason ? (
          <InlineWarning>{snapshot.broadcastBlockingReason}</InlineWarning>
        ) : null}
        {actionError ? <InlineWarning>{actionError}</InlineWarning> : null}
      </footer>
    </div>
  )
}

