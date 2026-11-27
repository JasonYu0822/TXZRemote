import { useMemo, useState, type JSX } from 'react'
import { api } from '../api'
import { icons } from '../icons'
import { useAppStore } from '../store'
import {
  ActionButton,
  Card,
  CommandBlock,
  DeviceContext,
  Disclosure,
  FormField,
  GlyphIcon,
  InlineWarning,
  TextInput,
  useRemoteDraft
} from '../components/ui'

export function BroadcastPage(): JSX.Element {
  const { snapshot, perform } = useAppStore()
  const [settingsOpen, setSettingsOpen] = useState(false)
  const [uriOpen, setUriOpen] = useState(false)
  const [historyOpen, setHistoryOpen] = useState(false)

  const text = useRemoteDraft(snapshot.voiceText, (value) => {
    void api.setBroadcastText(value)
  })
  const action = useRemoteDraft(snapshot.broadcastAction, (value) => {
    void api.setBroadcastAction(value)
  })
  const uri = useRemoteDraft(snapshot.uriTemplate, (value) => {
    void api.setUriTemplate(value)
  })
  const extra = useRemoteDraft(snapshot.broadcastExtraArgs, (value) => {
    void api.setBroadcastExtraArgs(value)
  })

  const favorite = useMemo(() => {
    const trimmed = text.value.trim()
    return snapshot.voiceHistory.some((entry) => entry.text === trimmed && entry.isFavorite)
  }, [snapshot.voiceHistory, text.value])

  const favorites = snapshot.voiceHistory.filter((entry) => entry.isFavorite)
  const recent = snapshot.voiceHistory.filter((entry) => !entry.isFavorite).slice(0, 20)

  function selectHistory(value: string): void {
    text.setValue(value)
    void api.setBroadcastText(value)
    setHistoryOpen(false)
  }

  async function sendNow(): Promise<void> {
    await api.setBroadcastText(text.value)
    await api.setBroadcastAction(action.value)
    await api.setUriTemplate(uri.value)
    await api.setBroadcastExtraArgs(extra.value)
    await api.sendBroadcast()
  }

  return (
    <div className="workspace-page">
      <DeviceContext device={snapshot.targetDevice} busy={snapshot.busy} />

      <Card title="发送文字">
        <div className="adaptive-row adaptive-row--bottom">
          <FormField label="指令内容">
            <TextInput
              value={text.value}
              placeholder="输入指令"
              onFocus={text.onFocus}
              onBlur={text.onBlur}
              onChange={(event) => text.setValue(event.target.value)}
              onKeyDown={(event) => {
                if (event.key !== 'Enter') return
                event.preventDefault()
                void perform(sendNow)
              }}
              aria-label="指令内容"
            />
          </FormField>
          <div className="button-row">
            <ActionButton
              icon={icons.send}
              size="large"
              variant="primary"
              disabled={!snapshot.canSendBroadcast}
              onClick={() => void perform(sendNow)}
            >
              发送文字
            </ActionButton>
            <div className="menu-anchor">
              <ActionButton
                icon={icons.history}
                disabled={snapshot.voiceHistory.length === 0}
                onClick={() => setHistoryOpen((current) => !current)}
              >
                历史指令
              </ActionButton>
              {historyOpen ? (
                <div className="popover popover--history">
                  {favorites.length > 0 ? (
                    <section>
                      <h3>已收藏</h3>
                      {favorites.map((entry) => (
                        <button
                          type="button"
                          key={entry.text}
                          onClick={() => selectHistory(entry.text)}
                        >
                          {entry.text}（{entry.useCount} 次）
                        </button>
                      ))}
                    </section>
                  ) : null}
                  {recent.length > 0 ? (
                    <section>
                      <h3>最近发送</h3>
                      {recent.map((entry) => (
                        <button
                          type="button"
                          key={entry.text}
                          onClick={() => selectHistory(entry.text)}
                        >
                          {entry.text}（{entry.useCount} 次）
                        </button>
                      ))}
                    </section>
                  ) : null}
                </div>
              ) : null}
            </div>
            <ActionButton
              icon={icons.favorite}
              disabled={!text.value.trim()}
              onClick={() =>
                void perform(() => api.toggleVoiceFavorite(text.value.trim()))
              }
            >
              {favorite ? '取消收藏' : '收藏指令'}
            </ActionButton>
          </div>
        </div>
        {!snapshot.canSendBroadcast && snapshot.broadcastBlockingReason ? (
          <InlineWarning>{snapshot.broadcastBlockingReason}</InlineWarning>
        ) : null}
      </Card>

      <Card title="发送配置">
        <Disclosure
          title="广播设置"
          open={settingsOpen}
          onOpenChange={setSettingsOpen}
        >
          <FormField label="Action">
            <TextInput
              mono
              value={action.value}
              placeholder="广播 Action"
              onFocus={action.onFocus}
              onBlur={action.onBlur}
              onChange={(event) => action.setValue(event.target.value)}
              aria-label="广播 Action"
            />
          </FormField>
          <FormField label="URI 模板">
            <TextInput
              mono
              value={uri.value}
              placeholder="txznet://…"
              onFocus={uri.onFocus}
              onBlur={uri.onBlur}
              onChange={(event) => uri.setValue(event.target.value)}
              aria-label="URI 模板"
            />
          </FormField>
          <FormField label="附加参数">
            <TextInput
              mono
              value={extra.value}
              placeholder="选填"
              onFocus={extra.onFocus}
              onBlur={extra.onBlur}
              onChange={(event) => extra.setValue(event.target.value)}
              aria-label="广播附加参数"
            />
          </FormField>
        </Disclosure>
      </Card>

      <Card title="发送预览">
        <CommandBlock
          command={snapshot.broadcastPreview}
          tint="primary"
          defaultExpanded
        />
        <Disclosure title="最终 URI" open={uriOpen} onOpenChange={setUriOpen}>
          <pre className="raw-text">{snapshot.dataUri}</pre>
        </Disclosure>
      </Card>
    </div>
  )
}

