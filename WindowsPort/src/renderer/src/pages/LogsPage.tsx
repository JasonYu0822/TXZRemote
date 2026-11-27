import { useMemo, type JSX } from 'react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Badge,
  EmptyState,
  StatusDot,
  Toggle
} from '../components/ui'

export function LogsPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const logs = useMemo(
    () => [...snapshot.logs].sort((a, b) => b.date.localeCompare(a.date)),
    [snapshot.logs]
  )

  return (
    <div className="logs-page">
      <div className="logs-toolbar">
        <Badge tone="neutral">{logs.length} 条</Badge>
        <ActionButton
          icon={icons.download}
          onClick={() => void perform(() => api.exportLogs())}
        >
          导出记录…
        </ActionButton>
        <ActionButton onClick={() => void perform(() => api.clearLogs())}>
          清空记录
        </ActionButton>
      </div>
      <div className="logs-options">
        <Toggle
          checked={snapshot.captureLogcatOnLog}
          label="操作记录附带 logcat"
          description="开启后，成功或失败的操作记录会附带最近 200 行 logcat。部分设备访问 logcat 会断开连接，建议仅在排障时开启。关闭时不会调用 logcat。"
          onChange={(enabled) =>
            void perform(() => api.setCaptureLogcat(enabled))
          }
        />
      </div>
      <div className="divider" />
      {logs.length === 0 ? (
        <EmptyState
          icon={icons.alignLeft}
          title="执行操作后，记录会显示在这里"
        />
      ) : (
        <div className="log-list">
          {logs.map((entry) => (
            <article className="log-row" key={entry.id}>
              <header>
                <StatusDot tone={entry.level} />
                <strong className={entry.level === 'error' ? 'is-error' : ''}>
                  {entry.text}
                </strong>
                <span className="log-spacer" />
                <time>
                  {new Date(entry.date).toLocaleTimeString('zh-CN', {
                    hour12: false
                  })}
                </time>
              </header>
              {entry.detail ? <pre>{entry.detail}</pre> : null}
            </article>
          ))}
        </div>
      )}
    </div>
  )
}

