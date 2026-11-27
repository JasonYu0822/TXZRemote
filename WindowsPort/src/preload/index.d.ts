import type { TxzApi } from '../shared/api'

declare global {
  interface Window {
    txz: TxzApi
  }
}

export {}
