import { useEffect, useMemo, useState, type JSX } from 'react'
import type { ProcessInfo } from '../../../shared/domain'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  Checkbox,
  ConfirmDialog,
  DeviceContext,
  EmptyState,
  Spinner,
  TextInput
} from '../components/ui'

type PendingAction = 'clear' | 'uninstall' | null

export function ApplicationsPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const [processFilter, setProcessFilter] = useState('txz')
  const [selectedPid, setSelectedPid] = useState<string | null>(null)
  const [autoRefresh, setAutoRefresh] = useState(false)
  const [pendingAction, setPendingAction] = useState<PendingAction>(null)
  const disabled = snapshot.busy || !snapshot.targetSerial

  const selectedProcess =
    snapshot.processes.find((process) => process.pid === selectedPid) ?? null

  const filteredProcesses = useMemo(() => {
    const query = processFilter.trim().toLocaleLowerCase()
    const matches = query
      ? snapshot.processes.filter(
          (process) =>
            process.name.toLocaleLowerCase().includes(query) ||
            process.pid.toLocaleLowerCase().includes(query)
        )
      : snapshot.processes
    return matches.slice(0, 300)
  }, [processFilter, snapshot.processes])

  useEffect(() => {
    if (!snapshot.targetSerial) return
    setSelectedPid(null)
    void api.loadProcesses(false).catch(() => undefined)
  }, [snapshot.targetSerial])

  useEffect(() => {
    if (!autoRefresh) return
    const timer = window.setInterval(() => {
      if (!snapshot.busy && snapshot.targetSerial) {
        void api.loadProcesses(true).catch(() => undefined)
      }
    }, 5000)
    return () => window.clearInterval(timer)
  }, [autoRefresh, snapshot.busy, snapshot.targetSerial])

  useEffect(() => {
    if (selectedPid && !snapshot.processes.some((process) => process.pid === selectedPid)) {
      setSelectedPid(null)
    }
  }, [selectedPid, snapshot.processes])

  function isApplication(process: ProcessInfo): boolean {
    return process.name.includes('.') && !process.name.startsWith('[')
  }

  function appPackage(process: ProcessInfo): string {
    return process.name.split(':', 1)[0] ?? process.name
  }

  async function refresh(): Promise<void> {
    setSelectedPid(null)
    await perform(() => api.loadProcesses(true))
  }

  async function runAction(action: 'kill' | 'forceStop' | 'clear' | 'uninstall'): Promise<void> {
    if (!selectedProcess) return
    const pid = selectedProcess.pid
    await perform(async () => {
      if (action === 'kill') await api.killProcess(pid)
      if (action === 'forceStop') await api.forceStopProcess(pid)
      if (action === 'clear') await api.clearAppData(pid)
      if (action === 'uninstall') await api.uninstallApp(pid)
      await api.loadProcesses(true).catch(() => undefined)
    })
    setPendingAction(null)
  }

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <Card title="设备进程">
        <div className="adaptive-row">
          <TextInput
            value={processFilter}
            placeholder="筛选名称或 PID"
            aria-label="筛选进程"
            onChange={(event) => setProcessFilter(event.target.value)}
          />
          <div className="button-row">
            <ActionButton
              icon={icons.refresh}
              disabled={disabled || snapshot.processLoading}
              onClick={() => void refresh()}
            >
              刷新列表
            </ActionButton>
            <Checkbox
              checked={autoRefresh}
              onChange={setAutoRefresh}
              label="自动刷新"
            />
            <ActionButton
              icon={icons.download}
              disabled={disabled}
              onClick={() => void perform(() => api.chooseAndInstallApk())}
            >
              安装 APK…
            </ActionButton>
            {snapshot.processLoading ? <Spinner /> : null}
          </div>
        </div>

        <div className="process-list" role="listbox" aria-label="设备进程">
          {filteredProcesses.length === 0 ? (
            <EmptyState
              icon={icons.appLayers}
              title={snapshot.processLoading ? '正在加载进程' : '没有符合条件的进程'}
            />
          ) : (
            filteredProcesses.map((process) => (
              <button
                type="button"
                role="option"
                aria-selected={selectedPid === process.pid}
                className={`process-row ${selectedPid === process.pid ? 'is-selected' : ''}`}
                key={process.pid}
                onClick={() => setSelectedPid(process.pid)}
              >
                <code className="process-row__name" title={process.name}>
                  {process.name}
                </code>
                <span className="process-row__meta">
                  <span>PID {process.pid}</span>
                  <span>{process.user}</span>
                  <span>{process.residentSize}</span>
                </span>
              </button>
            ))
          )}
        </div>

        <div className="divider" />

        <div className="adaptive-row">
          {selectedProcess ? (
            <pre className="raw-text process-selected">
              {selectedProcess.name}
              {'\n'}PID {selectedProcess.pid}
            </pre>
          ) : (
            <span className="inline-muted">选择进程以执行操作</span>
          )}
          <div className="button-row">
            <ActionButton
              disabled={disabled || !selectedProcess}
              onClick={() => void runAction('kill')}
            >
              结束进程
            </ActionButton>
            <ActionButton
              disabled={disabled || !selectedProcess || !isApplication(selectedProcess)}
              onClick={() => void runAction('forceStop')}
            >
              停止应用
            </ActionButton>
            <ActionButton
              variant="destructive"
              disabled={disabled || !selectedProcess || !isApplication(selectedProcess)}
              onClick={() => setPendingAction('clear')}
            >
              清除应用数据
            </ActionButton>
            <ActionButton
              variant="destructive"
              disabled={disabled || !selectedProcess || !isApplication(selectedProcess)}
              onClick={() => setPendingAction('uninstall')}
            >
              卸载应用
            </ActionButton>
          </div>
        </div>
      </Card>

      {pendingAction === 'clear' && selectedProcess ? (
        <ConfirmDialog
          title="清除应用数据"
          message={
            <>
              <code>{appPackage(selectedProcess)}</code>
              <br />
              登录状态、本地配置和应用数据将被删除。
            </>
          }
          confirmLabel="清除数据"
          danger
          onCancel={() => setPendingAction(null)}
          onConfirm={() => void runAction('clear')}
        />
      ) : null}

      {pendingAction === 'uninstall' && selectedProcess ? (
        <ConfirmDialog
          title="卸载应用"
          message={
            <>
              <code>{appPackage(selectedProcess)}</code>
              <br />
              应用及其数据将从当前设备移除。
            </>
          }
          confirmLabel="卸载"
          danger
          onCancel={() => setPendingAction(null)}
          onConfirm={() => void runAction('uninstall')}
        />
      ) : null}
    </div>
  )
}

