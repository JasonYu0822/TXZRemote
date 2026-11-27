import { useEffect, useRef, useState, type JSX } from 'react'
import type { EdgeTTSVoice } from '../../../shared/domain'
import { api, errorMessage } from '../api'
import {
  decodeMp3To48kPcm,
  playMp3Preview,
  type PreviewAudioHandle
} from '../lib/audio'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  DeviceContext,
  Disclosure,
  FormField,
  GlyphIcon,
  InlineError,
  InlineMuted,
  InlineWarning,
  Spinner,
  TextInput,
  Toggle,
  useRemoteDraft
} from '../components/ui'

const mandarinVoice = (name: string): string => ['zh', 'CN', `${name}Neural`].join('-')
const dialectVoice = (region: string, name: string): string =>
  ['zh', 'CN', region, `${name}Neural`].join('-')

const voices: EdgeTTSVoice[] = [
  { id: mandarinVoice('Xiaoxiao'), name: '晓晓', gender: '女', style: '温暖自然' },
  { id: mandarinVoice('Xiaoyi'), name: '晓伊', gender: '女', style: '活泼' },
  { id: mandarinVoice('Yunxi'), name: '云希', gender: '男', style: '阳光' },
  { id: mandarinVoice('Yunjian'), name: '云健', gender: '男', style: '沉稳' },
  { id: mandarinVoice('Yunyang'), name: '云扬', gender: '男', style: '新闻' },
  { id: mandarinVoice('Yunxia'), name: '云夏', gender: '男', style: '少年' },
  { id: dialectVoice('liaoning', 'Xiaobei'), name: '晓北', gender: '女', style: '东北话' },
  { id: dialectVoice('shaanxi', 'Xiaoni'), name: '晓妮', gender: '女', style: '陕西话' }
]

const defaultVoiceId = voices[0].id

function voiceLabel(voice: EdgeTTSVoice): string {
  return `${voice.name}（${voice.gender}，${voice.style}）`
}

export function VirtualMicPage(): JSX.Element {
  const { snapshot, virtualMic, perform, setActionError } = useAppStore()
  const [capabilityOpen, setCapabilityOpen] = useState(false)
  const [localError, setLocalError] = useState<string | null>(null)
  const [synthBusy, setSynthBusy] = useState(false)
  const [previewBusy, setPreviewBusy] = useState(false)
  const previewRef = useRef<PreviewAudioHandle | null>(null)

  const target = useRemoteDraft(virtualMic.targetPackage, (value) => {
    void api.setVirtualMicTarget(value)
  })
  const speech = useRemoteDraft(snapshot.voiceText, (value) => {
    void api.setBroadcastText(value)
  })

  const failed = virtualMic.phase === 'failed'
  const voiceId = virtualMic.selectedVoiceIdentifier || defaultVoiceId

  useEffect(() => {
    return () => {
      previewRef.current?.stop()
      previewRef.current = null
    }
  }, [])

  async function commitTarget(): Promise<void> {
    if (target.value !== virtualMic.targetPackage) {
      await api.setVirtualMicTarget(target.value)
    }
  }

  async function detect(): Promise<void> {
    setLocalError(null)
    await perform(async () => {
      await commitTarget()
      await api.detectVirtualMic()
    })
  }

  async function start(): Promise<void> {
    setLocalError(null)
    await perform(async () => {
      await commitTarget()
      await api.startVirtualMic()
    })
  }

  async function speak(): Promise<void> {
    const text = speech.value.trim()
    if (!text) {
      setLocalError('请输入语音文本')
      return
    }
    setLocalError(null)
    setSynthBusy(true)
    try {
      await api.setVirtualMicSynthesizing(true)
      const mp3 = await api.synthesizeSpeech(text, voiceId)
      const pcm = await decodeMp3To48kPcm(mp3)
      await api.enqueueVirtualMicPcm({
        samples: pcm,
        sourceSampleCount: pcm.length
      })
    } catch (error) {
      setLocalError(errorMessage(error))
    } finally {
      setSynthBusy(false)
      await api.setVirtualMicSynthesizing(false).catch(() => undefined)
    }
  }

  async function preview(): Promise<void> {
    const text = speech.value.trim()
    if (!text) {
      setLocalError('请输入语音文本')
      return
    }
    setLocalError(null)
    setPreviewBusy(true)
    previewRef.current?.stop()
    try {
      const mp3 = await api.synthesizeSpeech(text, voiceId)
      const handle = await playMp3Preview(mp3)
      previewRef.current = handle
      await handle.done
    } catch (error) {
      setActionError(errorMessage(error))
    } finally {
      previewRef.current = null
      setPreviewBusy(false)
    }
  }

  const showDetail =
    virtualMic.phase !== 'idle' &&
    !failed &&
    Boolean(virtualMic.statusDetail) &&
    virtualMic.statusDetail !== virtualMic.statusText &&
    virtualMic.statusDetail !== virtualMic.lastError

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      {virtualMic.phase !== 'streaming' && virtualMic.micIsolationPendingSerial ? (
        <Card title="设备收音尚未恢复">
          <code className="raw-inline">{virtualMic.micIsolationPendingSerial}</code>
          <div className="button-row">
            <ActionButton
              icon={icons.mic}
              disabled={!virtualMic.canToggleMicIsolation}
              onClick={() =>
                void perform(() => api.restoreVirtualMicIsolation())
              }
            >
              恢复物理麦克风
            </ActionButton>
          </div>
          {virtualMic.micIsolationError ? (
            <InlineError>{virtualMic.micIsolationError}</InlineError>
          ) : null}
        </Card>
      ) : null}

      <Card title="目标与会话">
        <div className="adaptive-row adaptive-row--bottom">
          <FormField label="应用包名">
            <TextInput
              mono
              value={target.value}
              placeholder="输入应用包名"
              disabled={
                virtualMic.phase === 'streaming' ||
                virtualMic.phase === 'checking' ||
                virtualMic.phase === 'starting' ||
                virtualMic.phase === 'stopping'
              }
              onFocus={target.onFocus}
              onBlur={target.onBlur}
              onChange={(event) => target.setValue(event.target.value)}
              aria-label="注入目标包名"
            />
          </FormField>
          <div className="button-row">
            <ActionButton
              icon={icons.stethoscope}
              disabled={!virtualMic.canDetect}
              onClick={() => void detect()}
            >
              检测兼容性
            </ActionButton>
            {virtualMic.canStop ? (
              <ActionButton
                icon={icons.stop}
                size="large"
                onClick={() => void perform(() => api.stopVirtualMic())}
              >
                停止注入
              </ActionButton>
            ) : (
              <ActionButton
                icon={icons.play}
                size="large"
                variant="primary"
                disabled={!virtualMic.canStart}
                onClick={() => void start()}
              >
                启动注入
              </ActionButton>
            )}
            {['checking', 'starting', 'stopping'].includes(virtualMic.phase) ? (
              <Spinner />
            ) : null}
          </div>
        </div>

        <div className="status-line">
          {virtualMic.statusText !== virtualMic.lastError ? (
            <span className={`status-text status-text--${statusTone(virtualMic.phase)}`}>
              {virtualMic.statusText}
            </span>
          ) : null}
          {virtualMic.phase !== 'streaming' && !failed ? (
            <span className="status-hint">启动会重启目标应用</span>
          ) : null}
        </div>
        {showDetail ? <pre className="raw-text">{virtualMic.statusDetail}</pre> : null}
        {virtualMic.lastError ? <InlineError>{virtualMic.lastError}</InlineError> : null}
        {localError ? <InlineError>{localError}</InlineError> : null}
      </Card>

      <Card title="注入内容">
        <div className="adaptive-row adaptive-row--bottom">
          <FormField label="语音文本">
            <TextInput
              value={speech.value}
              placeholder="输入要合成的内容"
              onFocus={speech.onFocus}
              onBlur={speech.onBlur}
              onChange={(event) => speech.setValue(event.target.value)}
              onKeyDown={(event) => {
                if (event.key !== 'Enter') return
                event.preventDefault()
                if (virtualMic.canSpeak) void speak()
              }}
              aria-label="注入语音文本"
            />
          </FormField>
          <ActionButton
            icon={icons.mic}
            variant="primary"
            size="large"
            disabled={!virtualMic.canSpeak || synthBusy || virtualMic.isSynthesizing}
            onClick={() => void speak()}
          >
            注入语音
          </ActionButton>
        </div>

        <div className="flow-row">
          <label className="inline-select">
            <span>音色</span>
            <select
              value={voiceId}
              onChange={(event) =>
                void perform(() => api.setVirtualMicVoice(event.target.value))
              }
            >
              {voices.map((voice) => (
                <option value={voice.id} key={voice.id}>
                  {voiceLabel(voice)}
                </option>
              ))}
            </select>
          </label>
          <ActionButton
            icon={icons.speaker}
            disabled={previewBusy || virtualMic.isPreviewing}
            onClick={() => void preview()}
          >
            {previewBusy || virtualMic.isPreviewing ? '正在准备试听' : '本机试听'}
          </ActionButton>
          {synthBusy || virtualMic.isSynthesizing ? <Spinner /> : null}
        </div>

        {snapshot.micMute.active && coversTarget(snapshot, virtualMic.targetPackage) ? (
          <InlineWarning>录音已被静音，请在场景测试中解除。</InlineWarning>
        ) : null}
        {synthBusy || virtualMic.isSynthesizing ? (
          <InlineMuted>正在合成语音</InlineMuted>
        ) : null}
        <InlineMuted>
          Edge 语音合成需要联网。注入不经本机扬声器，试听在本机播放。
        </InlineMuted>
        {virtualMic.capabilities ? (
          <InlineMuted>
            已注入 {virtualMic.sentAudioSeconds.toFixed(1)} 秒
          </InlineMuted>
        ) : null}
      </Card>

      {virtualMic.phase === 'streaming' || virtualMic.isReapplyingMix ? (
        <Card title="录音来源">
          <p className={`routing-status routing-status--${routingTone(virtualMic.routingState.kind, virtualMic.routingState)}`}>
            {virtualMic.routingText}
          </p>
          <div className="button-row">
            <ActionButton
              icon={icons.reapply}
              disabled={!virtualMic.canReapplyMix}
              title="重新注册注入，让已打开的录音切换到虚拟输入"
              onClick={() => void perform(() => api.reapplyVirtualMicMix())}
            >
              重新选路
            </ActionButton>
            {virtualMic.isReapplyingMix ? <Spinner /> : null}
          </div>
        </Card>
      ) : null}

      <div className="adaptive-pair">
        <Card
          title="麦克风隔离"
          aside={
            <Toggle
              checked={virtualMic.isolateDeviceMicrophone}
              disabled={!virtualMic.canToggleMicIsolation}
              label="屏蔽物理麦克风"
              onChange={(enabled) =>
                void perform(() => api.setVirtualMicIsolation(enabled))
              }
            />
          }
        >
          <p className="hint-text">
            影响设备上所有应用的收音，停止注入时恢复。部分设备可能同时静音注入音频。
          </p>
          {virtualMic.isTogglingMicIsolation ? <Spinner /> : null}
          {virtualMic.micIsolationActive && virtualMic.phase === 'streaming' ? (
            <InlineWarning>物理麦克风已屏蔽</InlineWarning>
          ) : null}
          {(virtualMic.phase === 'streaming' ||
            virtualMic.micIsolationPendingSerial === null) &&
          virtualMic.micIsolationError ? (
            <InlineError>{virtualMic.micIsolationError}</InlineError>
          ) : null}
        </Card>

        <Card title="兼容性检查">
          <Disclosure
            title="查看检测详情"
            open={capabilityOpen}
            onOpenChange={setCapabilityOpen}
          >
            <pre className="raw-text">{virtualMic.capabilitySummary}</pre>
            <code className="raw-inline">{`目标 UID  ${virtualMic.targetUidText}`}</code>
          </Disclosure>
        </Card>
      </div>
    </div>
  )
}

function statusTone(phase: string): string {
  if (phase === 'streaming') return 'success'
  if (phase === 'failed') return 'error'
  if (phase === 'checking' || phase === 'starting' || phase === 'stopping') return 'warning'
  return 'muted'
}

function routingTone(
  kind: string,
  state: { kind: string; active?: boolean }
): string {
  if (kind === 'submix') return state.active ? 'success' : 'warning'
  if (kind === 'physical') return 'warning'
  return 'muted'
}

function coversTarget(
  snapshot: {
    micMute: {
      active: boolean
      appliedMode: 'app' | 'device' | null
      appliedPackage: string | null
    }
  },
  targetPackage: string
): boolean {
  if (!snapshot.micMute.active) return false
  if (snapshot.micMute.appliedMode === 'device') return true
  if (!snapshot.micMute.appliedPackage) return true
  return snapshot.micMute.appliedPackage.trim() === targetPackage.trim()
}

