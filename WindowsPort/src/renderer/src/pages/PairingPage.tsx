import { useEffect, useRef, useState, type JSX } from 'react'
import QRCode from 'qrcode'
import type { QRPairState } from '../../../shared/domain'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  CommandBlock,
  Disclosure,
  FormField,
  GlyphIcon,
  InlineMuted,
  InlineWarning,
  Notice,
  Segmented,
  Spinner,
  TextInput,
  Toggle,
  useRemoteDraft
} from '../components/ui'

const steps = [
  ['打开开发者选项', 'Android 11 及以上，在设备设置中连续点击版本号 7 次。'],
  ['打开无线调试', '设备与电脑连接同一 Wi-Fi，在开发者选项中启用无线调试。'],
  ['取得配对码', '打开使用配对码配对设备，获取地址、配对端口和六位码。'],
  ['执行配对', '在首次配对中填写弹窗信息。配对码过期后重新获取。'],
  ['执行连接', '回到无线调试首页，将连接端口填入连接设备区域。'],
  ['确认设备', '设备会出现在侧栏。已配对的设备再次使用时直接连接。']
] as const

export function PairingPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const [guideOpen, setGuideOpen] = useState(true)
  const [qrDetailsOpen, setQrDetailsOpen] = useState(false)
  const [choosingAdb, setChoosingAdb] = useState(false)

  const pairHost = useRemoteDraft(snapshot.pairHost, (value) => {
    void api.setPairField('pairHost', value)
  })
  const pairPort = useRemoteDraft(snapshot.pairPort, (value) => {
    void api.setPairField('pairPort', value)
  })
  const pairCode = useRemoteDraft(snapshot.pairCode, (value) => {
    void api.setPairField('pairCode', value)
  })
  const connectHost = useRemoteDraft(snapshot.connectHost, (value) => {
    void api.setPairField('connectHost', value)
  })
  const connectPort = useRemoteDraft(snapshot.connectPort, (value) => {
    void api.setPairField('connectPort', value)
  })
  const adbPath = useRemoteDraft(snapshot.adbCustomPath, (value) => {
    void api.setAdbCustomPath(value)
  })

  const qrRunning = isQrRunning(snapshot.qrState)

  async function chooseAdb(): Promise<void> {
    setChoosingAdb(true)
    try {
      const path = await api.chooseAdbPath()
      if (path) {
        adbPath.setValue(path)
        await api.setAdbCustomPath(path)
        await api.applyAdbSettings()
      }
    } finally {
      setChoosingAdb(false)
    }
  }

  async function performConnect(): Promise<void> {
    await api.setPairField('connectHost', connectHost.value)
    await api.setPairField('connectPort', connectPort.value)
    await api.connect()
  }

  async function performPair(): Promise<void> {
    await api.setPairField('pairHost', pairHost.value)
    await api.setPairField('pairPort', pairPort.value)
    await api.setPairField('pairCode', pairCode.value)
    await api.pair()
  }

  return (
    <div className="workspace-page">
      {snapshot.adbMissing ? (
        <Notice tone="danger" title="ADB 不可用">
          在连接环境中选择可用的 ADB，或安装 Android Platform Tools。
        </Notice>
      ) : null}

      <Card title="连接与配对">
        <div className="adaptive-pair">
          <section className="paired-section">
            <div className="subsection-heading">
              <h3>连接设备</h3>
              <p>使用无线调试首页的端口，与配对端口不同</p>
            </div>
            <div className="field-grid field-grid--pairing">
              <span className="field-grid__label">IP 地址</span>
              <TextInput
                value={connectHost.value}
                onFocus={connectHost.onFocus}
                onBlur={connectHost.onBlur}
                onChange={(event) => connectHost.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(performConnect)
                }}
                aria-label="连接 IP 地址"
              />
              <span className="field-grid__label">连接端口</span>
              <TextInput
                value={connectPort.value}
                onFocus={connectPort.onFocus}
                onBlur={connectPort.onBlur}
                onChange={(event) => connectPort.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(performConnect)
                }}
                aria-label="连接端口"
              />
            </div>
            {snapshot.connectPreview ? (
              <CommandBlock command={snapshot.connectPreview} />
            ) : null}
            <ActionButton
              size="large"
              variant="primary"
              disabled={!snapshot.canConnect}
              onClick={() => void perform(performConnect)}
            >
              连接设备
            </ActionButton>
            {!snapshot.canConnect && snapshot.connectBlockingReason ? (
              <InlineMuted>{snapshot.connectBlockingReason}</InlineMuted>
            ) : null}
          </section>

          <section className="paired-section">
            <div className="subsection-heading">
              <h3>首次配对</h3>
              <p>使用设备配对弹窗中的端口与六位码</p>
            </div>
            <div className="field-grid field-grid--pairing">
              <span className="field-grid__label">IP 地址</span>
              <TextInput
                value={pairHost.value}
                onFocus={pairHost.onFocus}
                onBlur={pairHost.onBlur}
                onChange={(event) => pairHost.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(performPair)
                }}
                aria-label="配对 IP 地址"
              />
              <span className="field-grid__label">配对端口</span>
              <TextInput
                value={pairPort.value}
                onFocus={pairPort.onFocus}
                onBlur={pairPort.onBlur}
                onChange={(event) => pairPort.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(performPair)
                }}
                aria-label="配对端口"
              />
              <span className="field-grid__label">配对码</span>
              <TextInput
                value={pairCode.value}
                onFocus={pairCode.onFocus}
                onBlur={pairCode.onBlur}
                onChange={(event) => pairCode.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(performPair)
                }}
                aria-label="六位配对码"
              />
            </div>
            {snapshot.pairPreview ? (
              <CommandBlock command={snapshot.pairPreview} />
            ) : null}
            <ActionButton
              size="large"
              disabled={!snapshot.canPair}
              onClick={() => void perform(performPair)}
            >
              配对设备
            </ActionButton>
            {!snapshot.canPair && snapshot.pairBlockingReason ? (
              <InlineMuted>{snapshot.pairBlockingReason}</InlineMuted>
            ) : null}
          </section>
        </div>

        <div className="divider" />

        <section className="qr-section">
          {snapshot.qrPayload ? (
            <div className="adaptive-row adaptive-row--top">
              <QrCanvas
                value={snapshot.qrPayload.stringValue}
                label="ADB 无线调试配对二维码"
              />
              <div className="qr-copy">
                <QrStatus state={snapshot.qrState} />
                <Disclosure
                  title="配对信息"
                  open={qrDetailsOpen}
                  onOpenChange={setQrDetailsOpen}
                >
                  <pre className="raw-text">
                    {snapshot.qrPayload.serviceName}
                    {'\n'}
                    {snapshot.qrPayload.password}
                  </pre>
                </Disclosure>
                <InlineMuted>保持同一 Wi-Fi，用设备相机扫描。</InlineMuted>
                <div className="button-row">
                  {qrRunning ? (
                    <ActionButton
                      size="large"
                      onClick={() => void perform(() => api.cancelQrPairing())}
                    >
                      取消
                    </ActionButton>
                  ) : (
                    <ActionButton
                      size="large"
                      disabled={snapshot.adbMissing || snapshot.busy}
                      onClick={() => void perform(() => api.startQrPairing())}
                    >
                      重新生成
                    </ActionButton>
                  )}
                </div>
              </div>
            </div>
          ) : (
            <div className="qr-idle">
              <div>
                <InlineMuted>扫描后自动配对并连接。</InlineMuted>
                <ActionButton
                  icon={icons.qr}
                  size="large"
                  disabled={snapshot.adbMissing || snapshot.busy}
                  onClick={() => void perform(() => api.startQrPairing())}
                >
                  使用二维码配对
                </ActionButton>
              </div>
            </div>
          )}
        </section>
      </Card>

      <Card title="连接环境">
        <Segmented
          value={snapshot.adbMode}
          disabled={snapshot.screenMirrorActive}
          options={[
            { value: 'bundled', label: '默认来源' },
            { value: 'custom', label: '指定文件' }
          ]}
          onChange={(mode) =>
            void perform(async () => {
              await api.setAdbMode(mode)
              await api.applyAdbSettings()
            })
          }
          label="ADB 来源"
        />

        {snapshot.adbMode === 'custom' ? (
          <>
            <div className="adaptive-row adaptive-row--bottom">
              <TextInput
                mono
                value={adbPath.value}
                placeholder="adb 可执行文件的完整路径"
                disabled={snapshot.screenMirrorActive}
                onFocus={adbPath.onFocus}
                onBlur={adbPath.onBlur}
                onChange={(event) => adbPath.setValue(event.target.value)}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') void perform(() => api.applyAdbSettings())
                }}
              />
              <div className="button-row">
                <ActionButton
                  disabled={snapshot.screenMirrorActive || choosingAdb}
                  onClick={() => void perform(() => chooseAdb())}
                >
                  选择文件…
                </ActionButton>
                <ActionButton
                  size="large"
                  disabled={
                    snapshot.screenMirrorActive || !adbPath.value.trim()
                  }
                  onClick={() => void perform(() => api.applyAdbSettings())}
                >
                  应用路径
                </ActionButton>
              </div>
            </div>
            {snapshot.adbOverrideProblem ? (
              <InlineWarning>{snapshot.adbOverrideProblem}</InlineWarning>
            ) : null}
          </>
        ) : null}

        <div className="kv-block">
          <span>当前 ADB</span>
          <code>{snapshot.adbCurrentPath}</code>
          <small>
            {snapshot.adbVersion
              ? `${snapshot.adbVersion}\n${snapshot.adbSource}`
              : '版本尚未读取'}
          </small>
        </div>

        <Toggle
          checked={snapshot.restartAdbOnLaunch}
          disabled={snapshot.adbMissing}
          label="启动时重启 ADB"
          description="帮助发现无线设备，也会中断其他工具的 ADB 连接。"
          onChange={(enabled) => void perform(() => api.setRestartAdb(enabled))}
        />
      </Card>

      <div className="toolbar-flow">
        <ActionButton
          icon={icons.refresh}
          onClick={() => void perform(() => api.refreshDevices())}
        >
          重新扫描设备
        </ActionButton>
        <ActionButton
          disabled={snapshot.busy || snapshot.adbMissing || snapshot.screenMirrorActive}
          title="排查连接异常时重启 adb 服务"
          onClick={() => void perform(() => api.restartAdb())}
        >
          重启 ADB
        </ActionButton>
        <ActionButton
          disabled={snapshot.busy || snapshot.adbMissing || snapshot.screenMirrorActive}
          onClick={() => void perform(() => api.disconnectAll())}
        >
          断开无线设备
        </ActionButton>
      </div>

      <Card
        title="首次连接指引"
        aside={
          <button
            type="button"
            className="text-button"
            onClick={() => setGuideOpen((current) => !current)}
          >
            <GlyphIcon icon={guideOpen ? icons.chevronUp : icons.chevronDown} size={13} />
            {guideOpen ? '收起指引' : '查看六个步骤'}
          </button>
        }
      >
        {guideOpen ? (
          <>
            <div className="divider" />
            <div className="guide-grid">
              {steps.map(([title, detail], index) => (
                <div className="guide-step" key={title}>
                  <span>{index + 1}</span>
                  <div>
                    <strong>{title}</strong>
                    <p>{detail}</p>
                  </div>
                </div>
              ))}
            </div>
          </>
        ) : null}
      </Card>
    </div>
  )
}

function QrCanvas({ value, label }: { value: string; label: string }): JSX.Element {
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const [error, setError] = useState(false)

  useEffect(() => {
    let cancelled = false
    const canvas = canvasRef.current
    if (!canvas) return
    setError(false)
    void QRCode.toCanvas(canvas, value, {
      errorCorrectionLevel: 'M',
      margin: 4,
      width: 340,
      color: { dark: '#000000', light: '#FFFFFF' }
    }).catch(() => {
      if (!cancelled) setError(true)
    })
    return () => {
      cancelled = true
    }
  }, [value])

  if (error) {
    return (
      <div className="qr-image qr-image--error" aria-label={label}>
        <GlyphIcon icon={icons.qr} size={84} />
      </div>
    )
  }

  return (
    <div className="qr-image">
      <canvas ref={canvasRef} aria-label={label} />
    </div>
  )
}

function QrStatus({ state }: { state: QRPairState }): JSX.Element {
  const description = qrStateDescription(state)
  return (
    <div className={`qr-status qr-status--${description.tone}`}>
      <GlyphIcon icon={description.icon} size={15} />
      <span>{description.text}</span>
    </div>
  )
}

function qrStateDescription(state: QRPairState): {
  text: string
  tone: string
  icon: typeof icons.success
} {
  switch (state.kind) {
    case 'idle':
      return { text: '尚未生成二维码', tone: 'muted', icon: icons.circle }
    case 'waiting':
      return { text: '请用设备扫描二维码', tone: 'accent', icon: icons.clock }
    case 'discovered':
      return { text: `正在配对 ${state.address}`, tone: 'accent', icon: icons.clock }
    case 'pairing':
      return { text: '正在建立配对', tone: 'accent', icon: icons.clock }
    case 'paired':
      return {
        text: `已配对，正在连接 ${state.address}`,
        tone: 'accent',
        icon: icons.clock
      }
    case 'connecting':
      return { text: '正在连接设备', tone: 'accent', icon: icons.clock }
    case 'connected':
      return {
        text: `设备已连接 ${state.address}`,
        tone: 'success',
        icon: icons.success
      }
    case 'failed':
      return { text: state.message, tone: 'danger', icon: icons.warning }
  }
}

function isQrRunning(state: QRPairState): boolean {
  return ['waiting', 'discovered', 'pairing', 'paired', 'connecting'].includes(
    state.kind
  )
}

