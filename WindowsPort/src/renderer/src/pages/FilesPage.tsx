import { useEffect, useRef, useState, type JSX } from 'react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  ConfirmDialog,
  DeviceContext,
  FormField,
  InlineError,
  TextInput
} from '../components/ui'

const collectionActions = [
  { action: 'enableTXZLog', label: '启用语音日志', icon: icons.fileSearch },
  { action: 'enableSaveVoice', label: '启用录音保存', icon: icons.disc },
  { action: 'enableYZSLog', label: '启用云知声日志', icon: icons.audio }
] as const

export function FilesPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const [userKey, setUserKey] = useState('AHzVgmaqV')
  const [confirmDelete, setConfirmDelete] = useState(false)
  const [playing, setPlaying] = useState(false)
  const [playError, setPlayError] = useState<string | null>(null)
  const audioRef = useRef<HTMLAudioElement | null>(null)
  const blobUrlRef = useRef<string | null>(null)
  const disabled = snapshot.busy || !snapshot.targetSerial

  useEffect(() => {
    return () => {
      stopPlayback()
    }
  }, [])

  function stopPlayback(): void {
    audioRef.current?.pause()
    audioRef.current = null
    if (blobUrlRef.current) {
      URL.revokeObjectURL(blobUrlRef.current)
      blobUrlRef.current = null
    }
    setPlaying(false)
  }

  async function playDecoded(): Promise<void> {
    if (!snapshot.decodedAudioPath) return
    setPlayError(null)
    stopPlayback()
    try {
      const bytes = await api.readFile(snapshot.decodedAudioPath)
      const buffer = new ArrayBuffer(bytes.byteLength)
      new Uint8Array(buffer).set(bytes)
      const blob = new Blob([buffer], { type: 'audio/wav' })
      const url = URL.createObjectURL(blob)
      blobUrlRef.current = url
      const audio = new Audio(url)
      audioRef.current = audio
      audio.onended = stopPlayback
      audio.onerror = () => {
        setPlayError('无法播放音频')
        stopPlayback()
      }
      setPlaying(true)
      await audio.play()
    } catch (error) {
      setPlayError(error instanceof Error ? error.message : String(error))
      stopPlayback()
    }
  }

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <Card title="采集与导出">
        <div className="button-row">
          <ActionButton
            icon={icons.camera}
            disabled={disabled}
            onClick={() => void perform(() => api.captureScreenshot())}
          >
            保存截图…
          </ActionButton>
          <ActionButton
            icon={icons.archive}
            disabled={disabled}
            onClick={() => void perform(() => api.exportTxzLog())}
          >
            导出日志…
          </ActionButton>
          <ActionButton
            icon={icons.fileAudio}
            disabled={disabled}
            onClick={() => void perform(() => api.exportVoiceRecordings())}
          >
            导出录音…
          </ActionButton>
        </div>
        <div className="divider" />
        <span className="subsection-label">采集设置</span>
        <div className="button-row">
          {collectionActions.map((item) => (
            <ActionButton
              key={item.action}
              icon={item.icon}
              disabled={disabled}
              onClick={() => void perform(() => api.quickAction(item.action))}
            >
              {item.label}
            </ActionButton>
          ))}
        </div>
      </Card>

      <Card title="RF 转 WAV" subtitle="在本机转换录音文件">
        <div className="adaptive-row adaptive-row--bottom">
          <FormField label="解码密钥">
            <TextInput
              mono
              value={userKey}
              placeholder="输入密钥"
              aria-label="RF 解码密钥"
              onChange={(event) => setUserKey(event.target.value)}
            />
          </FormField>
          <div className="button-row">
            <ActionButton
              icon={icons.activity}
              size="large"
              disabled={snapshot.busy}
              onClick={() => void perform(() => api.decodeRf(userKey))}
            >
              选择文件并转换…
            </ActionButton>
            <ActionButton
              icon={playing ? icons.pause : icons.play}
              disabled={!snapshot.decodedAudioPath || snapshot.busy}
              onClick={() => (playing ? stopPlayback() : void playDecoded())}
            >
              {playing ? '停止播放' : '播放结果'}
            </ActionButton>
          </div>
        </div>
        {snapshot.decodedAudioPath ? (
          <code className="raw-inline">{snapshot.decodedAudioPath}</code>
        ) : null}
        {playError ? <InlineError>{playError}</InlineError> : null}
      </Card>

      <Card
        title="录音清理"
        aside={
          <ActionButton
            variant="destructive"
            disabled={disabled}
            onClick={() => setConfirmDelete(true)}
          >
            删除设备录音…
          </ActionButton>
        }
      >
        <span className="sr-only">清空设备录音</span>
      </Card>

      {confirmDelete ? (
        <ConfirmDialog
          title="删除设备录音"
          message="将删除 /sdcard/txz/voice 中的录音，此操作无法撤销。"
          confirmLabel="删除录音"
          danger
          onCancel={() => setConfirmDelete(false)}
          onConfirm={() => {
            setConfirmDelete(false)
            void perform(() => api.quickAction('clearVoice'))
          }}
        />
      ) : null}
    </div>
  )
}

