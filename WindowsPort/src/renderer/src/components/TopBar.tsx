import type { JSX } from 'react'
import type { NavigationItem } from '../../../shared/navigation'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Badge,
  GlyphIcon,
  IconButton,
  displayDeviceName
} from './ui'

export function TopBar({ item }: { item: NavigationItem }): JSX.Element {
  const { snapshot, mirror, perform } = useAppStore()
  const target = snapshot.targetDevice
  const mirrorRunning =
    mirror.phase === 'starting' ||
    mirror.phase === 'waitingForVideo' ||
    mirror.phase === 'streaming' ||
    mirror.phase === 'stopping'

  return (
    <header className="topbar">
      <div className="topbar__title">
        <span className="topbar__group">{item.group}</span>
        <h1>{item.label}</h1>
      </div>
      <div className="topbar__actions">
        {snapshot.busy ? <Badge tone="accent">操作进行中</Badge> : null}
        {target ? (
          <span className="topbar__target">
            <GlyphIcon icon={icons.target} size={13} />
            {displayDeviceName(target, snapshot.nicknames)}
          </span>
        ) : (
          <span className="topbar__target is-muted">尚未连接设备</span>
        )}
        <IconButton
          label="刷新设备列表"
          icon={icons.refresh}
          onClick={() => void perform(() => api.refreshDevices())}
        />
        {mirrorRunning ? (
          <ActionButton
            icon={icons.independent}
            onClick={() => void perform(() => api.openMonitorWindow())}
          >
            独立查看
          </ActionButton>
        ) : null}
      </div>
    </header>
  )
}

