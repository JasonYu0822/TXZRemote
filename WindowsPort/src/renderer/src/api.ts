import type { TxzApi } from '../../shared/api'

type UnknownFunction = (...args: unknown[]) => unknown

function bridge(): Partial<TxzApi> {
  const candidate = (window as Window & { txz?: unknown }).txz
  return candidate && typeof candidate === 'object'
    ? (candidate as Partial<TxzApi>)
    : {}
}

/**
 * Renderer-only typed facade over the preload bridge.
 *
 * The shared preload declaration is intentionally minimal while the main
 * process is still being completed. This proxy keeps all calls on window.txz,
 * provides the final TxzApi types to the renderer, and fails with a readable
 * message instead of crashing when an IPC method has not landed yet.
 */
export const api: TxzApi = new Proxy({} as TxzApi, {
  get(_target, property) {
    const key = String(property)
    const source = bridge()
    const method = source[property as keyof TxzApi] as UnknownFunction | undefined

    if (typeof method === 'function') {
      return (...args: unknown[]) => method.apply(source, args)
    }

    if (key.startsWith('on')) {
      return () => () => undefined
    }

    return async () => {
      throw new Error(`主进程接口尚未接入 ${key}`)
    }
  }
})

export function hasApi(property: keyof TxzApi): boolean {
  const candidate = bridge()[property]
  return typeof candidate === 'function'
}

export function errorMessage(error: unknown): string {
  if (error instanceof Error) return error.message
  return String(error)
}

