import type { JSX } from 'react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import { MirrorViewport } from '../components/MirrorViewport'
import { RemoteKeysCard } from '../components/RemoteKeys'
import {
  ActionButton,
  Card,
  GlyphIcon,
  Spinner,
  Toggle,
  displayDeviceName
} from '../components/ui'

export function MirrorPage(): JSX.Element {
  const { snapshot, mirror, perform } = useAppStore()
  const target = snapshot.targetDevice
  const running =
    mirror.phase === 'starting' ||
    mirror.phase === 'waitingForVideo' ||
    mirror.phase === 'streaming' ||
    mirror.phase === 'stopping'
  const failed = mirror.phase === 'failed'

  return (
    <div className="workspace-page">
      <Card title="投屏会话">
        <div className="adaptive-row">
          <div className="flow-row flow-row--wide">
            {running ? (
              <ActionButton
                size="large"
                disabled={!mirror.canStop}
                onClick={() => void perform(() => api.stopMirror())}
              >
                停止画面
              </ActionButton>
            ) : (
              <ActionButton
                icon={icons.monitorPlay}
                size="large"
                variant="primary"
                disabled={!mirror.canStart || snapshot.busy || snapshot.adbMissing}
                onClick={() => void perform(() => api.startMirror())}
              >
                连接画面
              </ActionButton>
            )}
            {mirror.phase === 'starting' || mirror.phase === 'stopping' ? (
              <Spinner />
            ) : null}
            <div className="status-stack">
              <strong className={failed ? 'is-warning' : ''}>{mirror.statusText}</strong>
              {mirror.statusDetail && mirror.statusDetail !== mirror.statusText ? (
                <span>{mirror.statusDetail}</span>
              ) : null}
            </div>
          </div>
          <Toggle
            checked={mirror.controlEnabled}
            disabled={!mirror.canChangeControlMode || snapshot.busy}
            label="允许键鼠控制"
            description="切换控制方式会重新连接画面。"
            onChange={(enabled) =>
              void perform(() => api.setMirrorControl(enabled))
            }
          />
        </div>

        <div className="divider" />

        <div className="mirror-meta">
          <span>
            <GlyphIcon icon={icons.target} size={13} />
            {target ? displayDeviceName(target, snapshot.nicknames) : '未选择设备'}
          </span>
          {mirror.videoSize ? (
            <code>
              {Math.round(mirror.videoSize.width)} × {Math.round(mirror.videoSize.height)}
            </code>
          ) : null}
          <span className="mirror-meta__spacer" />
          <span>{mirror.controlEnabled ? '可操作' : '仅查看'}</span>
        </div>
      </Card>

      <section className="preview-card">
        <header className="preview-card__header">
          <h2>实时画面</h2>
          <span className="preview-card__spacer" />
          {mirror.controlEnabled ? (
            <span className="preview-card__hint">Esc 返回，⌫ 删除</span>
          ) : null}
          <ActionButton
            icon={icons.independent}
            title="在独立窗口中持续查看设备画面"
            onClick={() => void perform(() => api.openMonitorWindow())}
          >
            独立查看
          </ActionButton>
        </header>
        <div className="mirror-frame mirror-frame--main">
          <MirrorViewport
            mirror={mirror}
            screenState={snapshot.deviceScreenState}
          />
        </div>
      </section>

      <RemoteKeysCard />
    </div>
  )
}

