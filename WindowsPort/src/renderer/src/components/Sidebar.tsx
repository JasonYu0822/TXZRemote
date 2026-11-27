import { useEffect, useMemo, useState, type JSX } from 'react'
import type { SectionId } from '../../../shared/navigation'
import {
  NAVIGATION_GROUPS,
  NAVIGATION_ITEMS
} from '../../../shared/navigation'
import type { AdbDevice } from '../../../shared/domain'
import { api, errorMessage } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import { SECTION_ICONS } from '../navigation-icons'
import {
  ActionButton,
  ConfirmDialog,
  GlyphIcon,
  IconButton,
  Modal,
  TextInput,
  deviceNickname,
  deviceStateText,
  displayDeviceName
} from './ui'

export function Sidebar({
  activeSection,
  onSectionChange,
  collapsed,
  onToggleCollapsed
}: {
  activeSection: SectionId
  onSectionChange: (section: SectionId) => void
  collapsed: boolean
  onToggleCollapsed: () => void
}): JSX.Element {
  const { snapshot, mirror, virtualMic, perform } = useAppStore()
  const [renameDevice, setRenameDevice] = useState<AdbDevice | null>(null)
  const [renameValue, setRenameValue] = useState('')
  const [copiedSerial, setCopiedSerial] = useState<string | null>(null)
  const [pendingDevice, setPendingDevice] = useState<AdbDevice | null>(null)
  const [blockedReason, setBlockedReason] = useState<string | null>(null)
  const [switchingDevice, setSwitchingDevice] = useState(false)

  const selectedSerial =
    snapshot.selectedSerial ??
    snapshot.targetSerial ??
    snapshot.devices.find((device) => device.state === 'device')?.serial ??
    null
  const targetDevice = snapshot.targetDevice

  useEffect(() => {
    if (!copiedSerial) return
    const timer = window.setTimeout(() => setCopiedSerial(null), 1200)
    return () => window.clearTimeout(timer)
  }, [copiedSerial])

  const itemsByGroup = useMemo(
    () =>
      NAVIGATION_GROUPS.map((group) => ({
        group,
        items: NAVIGATION_ITEMS.filter((item) => item.group === group)
      })),
    []
  )

  function openRename(device: AdbDevice): void {
    setRenameDevice(device)
    setRenameValue(deviceNickname(device, snapshot.nicknames))
  }

  async function copySerial(serial: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(serial)
      setCopiedSerial(serial)
    } catch (error) {
      await perform(() => Promise.reject(error))
    }
  }

  function selectDevice(device: AdbDevice): void {
    if (switchingDevice) return
    if (device.serial === selectedSerial) return
    if (snapshot.virtualMicActive) {
      setBlockedReason('请先停止语音注入，再切换设备。')
      return
    }
    if (snapshot.mockLocation.cleanupPending) {
      setBlockedReason('定位设置尚未恢复，请在位置模拟中重试恢复。')
      return
    }
    if (snapshot.mockLocation.active) {
      setBlockedReason('请先在位置模拟中停止定位，再切换设备。')
      return
    }
    if (
      mirror.phase === 'starting' ||
      mirror.phase === 'waitingForVideo' ||
      mirror.phase === 'streaming' ||
      mirror.phase === 'stopping'
    ) {
      setPendingDevice(device)
      return
    }
    void perform(() => api.selectDevice(device.serial))
  }

  async function switchMirroredDevice(serial: string): Promise<void> {
    setSwitchingDevice(true)
    try {
      await api.stopMirror()
      await api.closeMonitorWindow()
      await api.selectDevice(serial)
    } catch (error) {
      setBlockedReason(errorMessage(error))
    } finally {
      setSwitchingDevice(false)
    }
  }

  return (
    <aside className={`sidebar ${collapsed ? 'is-collapsed' : ''}`}>
      <header className="sidebar__header">
        <div className="sidebar__brand">
          <span className="sidebar__brand-mark">
            <GlyphIcon icon={icons.brand} size={17} />
          </span>
          <span className="sidebar__brand-copy">同行者设备测试助手</span>
        </div>
        <div className="sidebar__header-actions">
          {!collapsed ? (
            <IconButton
              label="刷新设备列表"
              icon={icons.refresh}
              onClick={() => void perform(() => api.refreshDevices())}
            />
          ) : null}
          <IconButton
            label={collapsed ? '展开侧栏' : '收起侧栏'}
            icon={collapsed ? icons.sidebarExpand : icons.sidebarCollapse}
            onClick={onToggleCollapsed}
          />
        </div>
      </header>

      <nav className="sidebar__navigation" aria-label="页面导航">
        {itemsByGroup.map(({ group, items }) => (
          <div className="nav-group" key={group}>
            <div className="nav-group__label">{collapsed ? null : group}</div>
            {items.map((item) => {
              const SectionIcon = SECTION_ICONS[item.id]
              const active = item.id === activeSection
              const stateBadge =
                item.id === 'mirror' && mirror.phase !== 'idle' && mirror.phase !== 'failed'
                  ? '投屏中'
                  : item.id === 'virtualMic' && virtualMic.phase === 'streaming'
                    ? '注入中'
                    : null

              return (
                <button
                  type="button"
                  key={item.id}
                  className={`nav-item ${active ? 'is-active' : ''}`}
                  title={collapsed ? item.label : undefined}
                  aria-current={active ? 'page' : undefined}
                  onClick={() => onSectionChange(item.id)}
                >
                  <GlyphIcon icon={SectionIcon} size={15} />
                  <span className="nav-item__label">{item.label}</span>
                  {stateBadge ? <span className="nav-item__badge">{stateBadge}</span> : null}
                </button>
              )
            })}
          </div>
        ))}
      </nav>

      <section className="sidebar__devices" aria-label="设备列表">
        {!collapsed ? (
          <div className="sidebar__section-heading">
            <span>设备</span>
            <span>{snapshot.devices.length}</span>
          </div>
        ) : null}
        {snapshot.devices.length === 0 ? (
          <div className="sidebar__empty" title="尚无设备">
            <GlyphIcon icon={icons.wifiOff} size={24} />
            {!collapsed ? (
              <>
                <strong>尚无设备</strong>
                <span>在连接管理中添加设备</span>
              </>
            ) : null}
          </div>
        ) : (
          <div className="device-list">
            {snapshot.devices.map((device) => {
              const selected = selectedSerial === device.serial
              const stateText = deviceStateText(device.state)
              const wireless =
                device.serial.includes(':') ||
                device.serial.endsWith('_adb-tls-connect._tcp')

              return (
                <div
                  className={`device-row ${selected ? 'is-selected' : ''}`}
                  key={device.serial}
                  title={collapsed ? displayDeviceName(device, snapshot.nicknames) : undefined}
                >
                  <button
                    type="button"
                    className="device-row__main"
                    onClick={() => selectDevice(device)}
                  >
                    <span className="device-row__icon">
                      <GlyphIcon icon={icons.navMirror} size={15} />
                    </span>
                    {!collapsed ? (
                      <span className="device-row__copy">
                        <span className="device-row__name">
                          {displayDeviceName(device, snapshot.nicknames)}
                          {wireless ? <GlyphIcon icon={icons.wifi} size={10} /> : null}
                        </span>
                        <small title={device.serial}>{device.serial}</small>
                        {stateText ? <em>{stateText}</em> : null}
                      </span>
                    ) : null}
                  </button>
                  {!collapsed ? (
                    <span className="device-row__actions">
                      <IconButton
                        label="重命名设备"
                        icon={icons.pencil}
                        onClick={() => openRename(device)}
                      />
                      <IconButton
                        label="复制设备序列号"
                        icon={copiedSerial === device.serial ? icons.check : icons.copy}
                        onClick={() => void copySerial(device.serial)}
                      />
                    </span>
                  ) : null}
                </div>
              )
            })}
          </div>
        )}
      </section>

      <footer className="sidebar__target">
        <div className="sidebar__target-title">
          <GlyphIcon icon={icons.target} size={12} />
          {!collapsed ? <span>当前设备</span> : null}
        </div>
        {targetDevice ? (
          <>
            <strong title={displayDeviceName(targetDevice, snapshot.nicknames)}>
              {displayDeviceName(targetDevice, snapshot.nicknames)}
            </strong>
            {!collapsed ? (
              <>
                <span className="sidebar__target-serial" title={targetDevice.serial}>
                  {targetDevice.serial}
                </span>
                {deviceStateText(targetDevice.state) ? (
                  <em>{deviceStateText(targetDevice.state)}</em>
                ) : null}
              </>
            ) : null}
          </>
        ) : (
          <>
            <strong>尚无可用设备</strong>
            {!collapsed ? (
              <span className="sidebar__target-muted">
                {snapshot.selectedSerial
                  ? '设备已离线，等待重新连接'
                  : '连接后自动选择设备'}
              </span>
            ) : null}
            {!collapsed && snapshot.selectedSerial ? (
              <span className="sidebar__target-serial" title={snapshot.selectedSerial}>
                {snapshot.selectedSerial}
              </span>
            ) : null}
          </>
        )}
      </footer>

      {renameDevice ? (
        <Modal
          title="命名设备"
          onClose={() => setRenameDevice(null)}
          footer={
            <>
              <ActionButton onClick={() => setRenameDevice(null)}>取消</ActionButton>
              <ActionButton
                onClick={() => {
                  void perform(() => api.renameDevice(renameDevice.serial, ''))
                  setRenameDevice(null)
                }}
              >
                清除昵称
              </ActionButton>
              <ActionButton
                variant="primary"
                onClick={() => {
                  void perform(() => api.renameDevice(renameDevice.serial, renameValue))
                  setRenameDevice(null)
                }}
              >
                保存
              </ActionButton>
            </>
          }
        >
          <p className="modal-note">名称仅保存在本机，清除后使用设备原名。</p>
          <code className="modal-code">{renameDevice.serial}</code>
          <TextInput
            autoFocus
            value={renameValue}
            placeholder="输入设备名称"
            onChange={(event) => setRenameValue(event.target.value)}
            onKeyDown={(event) => {
              if (event.key !== 'Enter') return
              void perform(() => api.renameDevice(renameDevice.serial, renameValue))
              setRenameDevice(null)
            }}
          />
        </Modal>
      ) : null}

      {pendingDevice ? (
        <ConfirmDialog
          title="切换设备"
          message="切换设备将停止当前投屏，并关闭独立查看窗口。"
          confirmLabel="确认"
          danger
          onCancel={() => setPendingDevice(null)}
          onConfirm={() => {
            const serial = pendingDevice.serial
            setPendingDevice(null)
            void switchMirroredDevice(serial)
          }}
        />
      ) : null}

      {blockedReason ? (
        <Modal
          title="无法切换设备"
          onClose={() => setBlockedReason(null)}
          footer={
            <ActionButton
              variant="primary"
              onClick={() => setBlockedReason(null)}
            >
              好
            </ActionButton>
          }
        >
          {blockedReason}
        </Modal>
      ) : null}
    </aside>
  )
}

