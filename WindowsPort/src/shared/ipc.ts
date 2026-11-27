export const IPC_CHANNELS = {
  getAppInfo: 'app:get-info',
  getRuntimeStatus: 'runtime:get-status',
  listDevices: 'devices:list'
} as const

export type IpcChannel = (typeof IPC_CHANNELS)[keyof typeof IPC_CHANNELS]
