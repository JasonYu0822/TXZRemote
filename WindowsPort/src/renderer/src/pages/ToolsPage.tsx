import { useEffect, useState, type JSX } from 'react'
import type { SendCallEventInput } from '../../../shared/domain'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  Checkbox,
  CommandBlock,
  DeviceContext,
  FormField,
  GlyphIcon,
  InlineError,
  InlineMuted,
  InlineWarning,
  Segmented,
  Spinner,
  TextInput,
  Toggle,
  useRemoteDraft
} from '../components/ui'

const vehicleActions = [
  { action: 'enterReverse', label: '开始倒车', icon: icons.carRear },
  { action: 'quitReverse', label: '结束倒车', icon: icons.car },
  { action: 'openDebugPage', label: '进入调试页', icon: icons.bug }
] as const

const callEvents: Array<{ event: SendCallEventInput['event']; label: string }> = [
  { event: 'incoming', label: '来电' },
  { event: 'makeCall', label: '呼出' },
  { event: 'offhook', label: '接听' },
  { event: 'idle', label: '空闲' }
]

export function ToolsPage(): JSX.Element {
  const { snapshot, virtualMic, perform } = useAppStore()
  const [callName, setCallName] = useState('中国移动')
  const [callNumber, setCallNumber] = useState('10086')
  const [micPackage, setMicPackage] = useState(snapshot.micMute.packageName)
  const micMute = snapshot.micMute
  const toolsDisabled = snapshot.busy || !snapshot.targetSerial

  useEffect(() => {
    setMicPackage(micMute.packageName)
  }, [micMute.packageName])

  useEffect(() => {
    if (micMute.mode === 'app') {
      void api.loadMicMutePackages().catch(() => undefined)
    }
  }, [micMute.mode, snapshot.targetSerial])

  function sendCall(event: SendCallEventInput['event']): void {
    void perform(() => api.callEvent({ event, name: callName, number: callNumber }))
  }

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <div className="adaptive-pair">
        <Card title="车辆事件">
          <div className="button-row">
            {vehicleActions.map((item) => (
              <ActionButton
                key={item.action}
                icon={item.icon}
                disabled={toolsDisabled}
                onClick={() => void perform(() => api.quickAction(item.action))}
              >
                {item.label}
              </ActionButton>
            ))}
          </div>
          {snapshot.deviceToolBlockingReason ? (
            <InlineWarning>{snapshot.deviceToolBlockingReason}</InlineWarning>
          ) : null}
        </Card>

        <Card title="通话事件">
          <div className="adaptive-row adaptive-row--top">
            <FormField label="联系人">
              <TextInput
                value={callName}
                placeholder="输入姓名"
                aria-label="通话联系人"
                onChange={(event) => setCallName(event.target.value)}
              />
            </FormField>
            <FormField label="电话号码">
              <TextInput
                value={callNumber}
                placeholder="输入号码"
                aria-label="通话号码"
                onChange={(event) => setCallNumber(event.target.value)}
              />
            </FormField>
          </div>
          <div className="button-row">
            {callEvents.map((item) => (
              <ActionButton
                key={item.event}
                disabled={
                  toolsDisabled ||
                  ((item.event === 'incoming' || item.event === 'makeCall') &&
                    !callNumber.trim())
                }
                onClick={() => sendCall(item.event)}
              >
                {item.label}
              </ActionButton>
            ))}
          </div>
        </Card>
      </div>

      <Card
        title="录音限制"
        subtitle="将指定应用或整个设备的录音设为静音"
      >
        <div className="adaptive-row">
          <div className="flow-row">
            <Toggle
              checked={micMute.active}
              disabled={
                snapshot.busy || (snapshot.virtualMicActive && !micMute.active)
              }
              label={micMute.active ? '录音已静音' : '静音录音输入'}
              onChange={(enabled) => {
                void perform(() =>
                  enabled ? api.setMicMute(true) : api.setMicMute(false)
                )
              }}
            />
            {micMute.checking ? (
              <>
                <Spinner />
                <InlineMuted>正在读取状态</InlineMuted>
              </>
            ) : micMute.packagesLoading ? (
              <>
                <Spinner />
                <InlineMuted>正在加载应用</InlineMuted>
              </>
            ) : null}
          </div>
          <div className="inline-segment">
            <span>影响范围</span>
            <Segmented
              value={micMute.mode}
              disabled={micMute.selectionLocked}
              options={[
                { value: 'app', label: '指定应用' },
                { value: 'device', label: '整个设备' }
              ]}
              onChange={(mode) => void perform(() => api.setMicMuteMode(mode))}
              label="影响范围"
            />
          </div>
        </div>

        {micMute.mode === 'app' ? (
          <FormField label="应用包名">
            <div className="adaptive-row">
              <TextInput
                mono
                value={micPackage}
                placeholder="com.txzing.voiceassistant"
                disabled={micMute.selectionLocked}
                onChange={(event) => {
                  setMicPackage(event.target.value)
                  void api.setMicMutePackage(event.target.value)
                }}
              />
              <div className="button-row">
                <label className="inline-select">
                  <span>选取应用</span>
                  <select
                    value={micPackage}
                    disabled={micMute.selectionLocked}
                    onChange={(event) => {
                      setMicPackage(event.target.value)
                      void api.setMicMutePackage(event.target.value)
                    }}
                  >
                    {micMute.packages.length === 0 ? (
                      <option value="">未找到应用</option>
                    ) : null}
                    {micMute.packages.map((packageName) => (
                      <option value={packageName} key={packageName}>
                        {packageName}
                      </option>
                    ))}
                  </select>
                </label>
                <ActionButton
                  icon={icons.refresh}
                  disabled={micMute.selectionLocked || !snapshot.targetSerial}
                  title="从当前设备重新读取已安装应用"
                  onClick={() => void perform(() => api.loadMicMutePackages())}
                >
                  刷新
                </ActionButton>
              </div>
            </div>
            <span className="form-field__hint">{micMute.packagesDescription}</span>
          </FormField>
        ) : (
          <InlineMuted>整个设备的所有应用都将收到静音输入。</InlineMuted>
        )}

        {micMute.active ? (
          <div className="success-status">
            <GlyphIcon icon={icons.success} size={15} />
            <pre>{micMute.statusText}</pre>
          </div>
        ) : null}

        <div className="button-row">
          <ActionButton
            icon={icons.refresh}
            disabled={snapshot.busy || !snapshot.targetSerial}
            title="单应用模式会从设备读取 AppOps；整机模式没有查询命令"
            onClick={() => void perform(() => api.refreshMicMute(true))}
          >
            读取状态
          </ActionButton>
          <ActionButton
            icon={icons.lockOpen}
            disabled={
              snapshot.busy ||
              !snapshot.targetSerial ||
              (micMute.mode === 'app' && !micPackage.trim())
            }
            title="不依赖本机记录，直接解除当前范围的麦克风静音"
            onClick={() => void perform(() => api.forceDisableMicMute())}
          >
            强制恢复收音
          </ActionButton>
        </div>

        {micMute.note ? <InlineMuted>{micMute.note}</InlineMuted> : null}
        {micMute.error ? (
          <InlineError>{micMute.error}</InlineError>
        ) : micMute.blockingReason ? (
          <InlineWarning>{micMute.blockingReason}</InlineWarning>
        ) : null}
        <CommandBlock command={micMute.preview} tint="primary" />
      </Card>

      <span className="sr-only">
        {virtualMic.phase === 'streaming' ? '语音注入运行中' : ''}
      </span>
    </div>
  )
}

