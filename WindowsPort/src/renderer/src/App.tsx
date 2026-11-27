import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type JSX
} from 'react'
import {
  NAVIGATION_ITEMS,
  type SectionId
} from '../../shared/navigation'
import { api, errorMessage } from './api'
import { icons } from './icons'
import { useAppStore } from './store'
import { Sidebar } from './components/Sidebar'
import { TopBar } from './components/TopBar'
import {
  ConfirmDialog,
  GlyphIcon,
  Notice
} from './components/ui'
import { PageRouter } from './pages/PageRouter'

const DEFAULT_SECTION: SectionId = 'pairing'

export function App(): JSX.Element {
  const {
    closeRequest,
    actionError,
    setActionError,
    dismissCloseRequest,
    perform
  } = useAppStore()
  const [activeSection, setActiveSection] = useState<SectionId>(DEFAULT_SECTION)
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false)
  const manualSidebarPreference = useRef(false)

  const activeItem = useMemo(
    () => NAVIGATION_ITEMS.find((item) => item.id === activeSection) ?? NAVIGATION_ITEMS[0],
    [activeSection]
  )

  useEffect(() => {
    const observer = new ResizeObserver(() => {
      if (manualSidebarPreference.current) return
      setSidebarCollapsed(window.innerWidth < 920)
    })
    observer.observe(document.documentElement)
    setSidebarCollapsed(window.innerWidth < 920)
    return () => observer.disconnect()
  }, [])

  useEffect(() => {
    return api.onCommand((command) => {
      switch (command.kind) {
        case 'navigate':
          if (command.section) setActiveSection(command.section)
          break
        case 'refresh':
          void perform(() => api.refreshDevices())
          break
        case 'send-broadcast':
          void perform(() => api.sendBroadcast())
          break
        case 'connect-mirror':
          void perform(async () => {
            const next = await api.getMirrorSnapshot()
            if (next.phase === 'idle' || next.phase === 'failed') {
              await api.startMirror()
            } else {
              await api.stopMirror()
            }
          })
          break
        case 'run-free-command':
          void perform(() => api.runFreeCommand())
          break
        case 'open-monitor':
          void perform(() => api.openMonitorWindow())
          break
      }
    })
  }, [perform])

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if (
        event.altKey &&
        !event.ctrlKey &&
        !event.metaKey &&
        !event.shiftKey &&
        event.key.toLowerCase() === 'q'
      ) {
        event.preventDefault()
        window.close()
        return
      }
      const command = event.ctrlKey || event.metaKey
      if (!command) return

      if (event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setActiveSection('pairing')
        return
      }
      if (event.key.toLowerCase() === 'r') {
        event.preventDefault()
        void perform(() => api.refreshDevices())
        return
      }
      if (event.key === 'Enter' && event.shiftKey) {
        event.preventDefault()
        void perform(() => api.sendBroadcast())
        return
      }
      if (event.key.toLowerCase() === 'm' && event.shiftKey) {
        event.preventDefault()
        void perform(() => api.openMonitorWindow())
        return
      }
      if (event.key === 'Enter' && !event.shiftKey) {
        if (activeSection === 'mirror') {
          event.preventDefault()
          void perform(async () => {
            const next = await api.getMirrorSnapshot()
            if (next.phase === 'idle' || next.phase === 'failed') {
              await api.startMirror()
            } else {
              await api.stopMirror()
            }
          })
        } else if (activeSection === 'command') {
          event.preventDefault()
          void perform(() => api.runFreeCommand())
        }
      }
    }

    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [activeSection, perform])

  useEffect(() => {
    if (!actionError) return
    const timer = window.setTimeout(() => setActionError(null), 8000)
    return () => window.clearTimeout(timer)
  }, [actionError, setActionError])

  async function confirmClose(): Promise<void> {
    try {
      await api.confirmClose()
      dismissCloseRequest()
    } catch (error) {
      setActionError(errorMessage(error))
    }
  }

  async function cancelClose(): Promise<void> {
    try {
      await api.cancelClose()
    } catch (error) {
      setActionError(errorMessage(error))
    } finally {
      dismissCloseRequest()
    }
  }

  return (
    <div className={`app-shell ${sidebarCollapsed ? 'is-sidebar-collapsed' : ''}`}>
      <Sidebar
        activeSection={activeSection}
        onSectionChange={setActiveSection}
        collapsed={sidebarCollapsed}
        onToggleCollapsed={() => {
          manualSidebarPreference.current = true
          setSidebarCollapsed((current) => !current)
        }}
      />

      <main className="main-area">
        <TopBar item={activeItem} />
        <div className="page-scroll">
          <div className="page-canvas">
            {actionError ? (
              <div className="global-notice">
                <Notice tone="danger" title="操作未完成">
                  {actionError}
                </Notice>
                <button
                  type="button"
                  className="global-notice__close"
                  aria-label="关闭错误提示"
                  onClick={() => setActionError(null)}
                >
                  <GlyphIcon icon={icons.close} size={14} />
                </button>
              </div>
            ) : null}
            <PageRouter section={activeSection} />
          </div>
        </div>
      </main>

      {closeRequest ? (
        <ConfirmDialog
          title="退出应用"
          danger
          confirmLabel="退出"
          message={
            closeRequest.mirroring
              ? '退出将停止设备投屏并清理会话，独立查看窗口也会关闭。'
              : '退出将同时关闭独立查看窗口。'
          }
          onConfirm={() => void confirmClose()}
          onCancel={() => void cancelClose()}
        />
      ) : null}
    </div>
  )
}

