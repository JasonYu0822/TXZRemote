import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type JSX,
  type ReactNode
} from 'react'
import type { AppInfo, RuntimeStatus } from '../../shared/domain'
import type { CloseRequest } from '../../shared/domain'
import type {
  AppSnapshot,
  MirrorSnapshot,
  VirtualMicSnapshot
} from '../../shared/domain'
import { api, errorMessage, hasApi } from './api'
import {
  FALLBACK_APP_SNAPSHOT,
  FALLBACK_MIRROR_SNAPSHOT,
  FALLBACK_VIRTUAL_MIC_SNAPSHOT
} from './fallback'

interface AppStoreValue {
  snapshot: AppSnapshot
  virtualMic: VirtualMicSnapshot
  mirror: MirrorSnapshot
  appInfo: AppInfo | null
  runtime: RuntimeStatus | null
  closeRequest: CloseRequest | null
  actionError: string | null
  initialLoading: boolean
  setActionError: (error: string | null) => void
  clearActionError: () => void
  refreshSnapshot: () => Promise<void>
  perform: (action: () => Promise<unknown>) => Promise<void>
  dismissCloseRequest: () => void
}

const AppStoreContext = createContext<AppStoreValue | null>(null)

export function AppStoreProvider({ children }: { children: ReactNode }): JSX.Element {
  const [snapshot, setSnapshot] = useState<AppSnapshot>(FALLBACK_APP_SNAPSHOT)
  const [virtualMic, setVirtualMic] = useState<VirtualMicSnapshot>(
    FALLBACK_VIRTUAL_MIC_SNAPSHOT
  )
  const [mirror, setMirror] = useState<MirrorSnapshot>(FALLBACK_MIRROR_SNAPSHOT)
  const [appInfo, setAppInfo] = useState<AppInfo | null>(null)
  const [runtime, setRuntime] = useState<RuntimeStatus | null>(null)
  const [closeRequest, setCloseRequest] = useState<CloseRequest | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [initialLoading, setInitialLoading] = useState(true)

  const refreshSnapshot = useCallback(async (): Promise<void> => {
    const next = await api.getSnapshot()
    setSnapshot(next)
  }, [])

  const perform = useCallback(
    async (action: () => Promise<unknown>): Promise<void> => {
      setActionError(null)
      try {
        await action()
        await refreshSnapshot().catch(() => undefined)
      } catch (error) {
        setActionError(errorMessage(error))
      }
    },
    [refreshSnapshot]
  )

  useEffect(() => {
    let disposed = false

    async function load(): Promise<void> {
      try {
        if (hasApi('getAppInfo')) {
          const info = await api.getAppInfo()
          if (!disposed) setAppInfo(info)
        }
        if (hasApi('getRuntimeStatus')) {
          const nextRuntime = await api.getRuntimeStatus()
          if (!disposed) setRuntime(nextRuntime)
        }
        if (hasApi('getSnapshot')) {
          const next = await api.getSnapshot()
          if (!disposed) setSnapshot(next)
        }
        await Promise.allSettled([
          api.getVirtualMicSnapshot().then((next) => {
            if (!disposed) setVirtualMic(next)
          }),
          api.getMirrorSnapshot().then((next) => {
            if (!disposed) setMirror(next)
          })
        ])
      } catch (error) {
        if (!disposed) {
          setActionError(errorMessage(error))
        }
      } finally {
        if (!disposed) setInitialLoading(false)
      }
    }

    void load()

    const unsubscribeSnapshot = api.onSnapshot((next) => {
      setSnapshot(next)
      setInitialLoading(false)
    })
    const unsubscribeVirtualMic = api.onVirtualMicSnapshot((next) => {
      setVirtualMic(next)
    })
    const unsubscribeMirror = api.onMirrorSnapshot((next) => {
      setMirror(next)
    })
    const unsubscribeClose = api.onCloseRequest((request) => {
      setCloseRequest(request)
    })

    return () => {
      disposed = true
      unsubscribeSnapshot()
      unsubscribeVirtualMic()
      unsubscribeMirror()
      unsubscribeClose()
    }
  }, [])

  const dismissCloseRequest = useCallback(() => {
    setCloseRequest(null)
  }, [])

  const value = useMemo<AppStoreValue>(
    () => ({
      snapshot,
      virtualMic,
      mirror,
      appInfo,
      runtime,
      closeRequest,
      actionError,
      initialLoading,
      setActionError,
      clearActionError: () => setActionError(null),
      refreshSnapshot,
      perform,
      dismissCloseRequest
    }),
    [
      actionError,
      appInfo,
      closeRequest,
      dismissCloseRequest,
      initialLoading,
      mirror,
      perform,
      refreshSnapshot,
      runtime,
      snapshot,
      virtualMic
    ]
  )

  return <AppStoreContext.Provider value={value}>{children}</AppStoreContext.Provider>
}

export function useAppStore(): AppStoreValue {
  const value = useContext(AppStoreContext)
  if (!value) {
    throw new Error('AppStoreProvider is missing')
  }
  return value
}

