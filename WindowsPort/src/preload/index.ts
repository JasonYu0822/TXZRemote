import { contextBridge, ipcRenderer, type IpcRendererEvent } from 'electron'
import type {
  AppCommand,
  AppInfo,
  AppSnapshot,
  ApplyMockLocationInput,
  CloseRequest,
  EnqueuePcmInput,
  MirrorCache,
  MirrorSnapshot,
  MirrorVideoPacket,
  MockLocationCoordinate,
  MockLocationPlace,
  MockLocationProvider,
  ProcessInfo,
  RuntimeStatus,
  SendCallEventInput,
  VirtualMicSnapshot
} from '../shared/domain'
import { IPC_CHANNELS, type TxzApi, type Unsubscribe } from '../shared/api'
import type { SectionId } from '../shared/navigation'

function invoke<T>(channel: string, ...args: unknown[]): Promise<T> {
  return ipcRenderer.invoke(channel, ...args) as Promise<T>
}

function subscribe<T>(
  channel: string,
  listener: (payload: T) => void
): Unsubscribe {
  const handler = (_event: IpcRendererEvent, payload: T): void => listener(payload)
  ipcRenderer.on(channel, handler)
  return () => ipcRenderer.removeListener(channel, handler)
}

const api: TxzApi = {
  getAppInfo: () => invoke<AppInfo>(IPC_CHANNELS.getAppInfo),
  getRuntimeStatus: () => invoke<RuntimeStatus>(IPC_CHANNELS.getRuntimeStatus),
  getSnapshot: () => invoke<AppSnapshot>(IPC_CHANNELS.getSnapshot),
  onSnapshot: (listener) => subscribe(IPC_CHANNELS.onSnapshot, listener),
  onCommand: (listener) =>
    subscribe<AppCommand>(IPC_CHANNELS.onCommand, listener),
  onCloseRequest: (listener) =>
    subscribe<CloseRequest>(IPC_CHANNELS.onCloseRequest, listener),
  confirmClose: () => invoke<void>(IPC_CHANNELS.confirmClose),
  cancelClose: () => invoke<void>(IPC_CHANNELS.cancelClose),

  setAdbMode: (mode) => invoke<void>(IPC_CHANNELS.setAdbMode, mode),
  setAdbCustomPath: (path) =>
    invoke<void>(IPC_CHANNELS.setAdbCustomPath, path),
  chooseAdbPath: () => invoke<string | null>(IPC_CHANNELS.chooseAdbPath),
  applyAdbSettings: () => invoke<void>(IPC_CHANNELS.applyAdbSettings),
  setRestartAdb: (enabled) =>
    invoke<void>(IPC_CHANNELS.setRestartAdb, enabled),
  restartAdb: () => invoke<void>(IPC_CHANNELS.restartAdb),
  refreshDevices: () => invoke<void>(IPC_CHANNELS.refreshDevices),
  selectDevice: (serial) =>
    invoke<void>(IPC_CHANNELS.selectDevice, serial),
  renameDevice: (serial, name) =>
    invoke<void>(IPC_CHANNELS.renameDevice, serial, name),
  disconnectAll: () => invoke<void>(IPC_CHANNELS.disconnectAll),

  setPairField: (field, value) =>
    invoke<void>(IPC_CHANNELS.setPairField, field, value),
  pair: () => invoke<void>(IPC_CHANNELS.pair),
  connect: () => invoke<void>(IPC_CHANNELS.connect),
  startQrPairing: () => invoke<void>(IPC_CHANNELS.startQrPairing),
  cancelQrPairing: () => invoke<void>(IPC_CHANNELS.cancelQrPairing),

  setBroadcastText: (text) =>
    invoke<void>(IPC_CHANNELS.setBroadcastText, text),
  setBroadcastAction: (action) =>
    invoke<void>(IPC_CHANNELS.setBroadcastAction, action),
  setUriTemplate: (template) =>
    invoke<void>(IPC_CHANNELS.setUriTemplate, template),
  setBroadcastExtraArgs: (extra) =>
    invoke<void>(IPC_CHANNELS.setBroadcastExtraArgs, extra),
  sendBroadcast: () => invoke<void>(IPC_CHANNELS.sendBroadcast),
  toggleVoiceFavorite: (text) =>
    invoke<void>(IPC_CHANNELS.toggleVoiceFavorite, text),
  setCaptureLogcat: (enabled) =>
    invoke<void>(IPC_CHANNELS.setCaptureLogcat, enabled),
  exportLogs: () => invoke<void>(IPC_CHANNELS.exportLogs),
  clearLogs: () => invoke<void>(IPC_CHANNELS.clearLogs),

  quickAction: (action) =>
    invoke<void>(IPC_CHANNELS.quickAction, action),
  remoteKey: (key) => invoke<void>(IPC_CHANNELS.remoteKey, key),
  callEvent: (input: SendCallEventInput) =>
    invoke<void>(IPC_CHANNELS.callEvent, input),
  loadProcesses: (force) =>
    invoke<ProcessInfo[]>(IPC_CHANNELS.loadProcesses, force),
  killProcess: (pid) => invoke<void>(IPC_CHANNELS.killProcess, pid),
  forceStopProcess: (pid) =>
    invoke<void>(IPC_CHANNELS.forceStopProcess, pid),
  clearAppData: (pid) =>
    invoke<void>(IPC_CHANNELS.clearAppData, pid),
  uninstallApp: (pid) =>
    invoke<void>(IPC_CHANNELS.uninstallApp, pid),
  chooseAndInstallApk: () =>
    invoke<void>(IPC_CHANNELS.chooseAndInstallApk),
  captureScreenshot: () => invoke<void>(IPC_CHANNELS.captureScreenshot),
  exportTxzLog: () => invoke<void>(IPC_CHANNELS.exportTxzLog),
  exportVoiceRecordings: () =>
    invoke<void>(IPC_CHANNELS.exportVoiceRecordings),
  decodeRf: (userKey) => invoke<void>(IPC_CHANNELS.decodeRf, userKey),
  readFile: (path) => invoke<Uint8Array>(IPC_CHANNELS.readFile, path),

  setMicMuteMode: (mode) =>
    invoke<void>(IPC_CHANNELS.setMicMuteMode, mode),
  setMicMutePackage: (packageName) =>
    invoke<void>(IPC_CHANNELS.setMicMutePackage, packageName),
  setMicMute: (enabled) =>
    invoke<void>(IPC_CHANNELS.setMicMute, enabled),
  refreshMicMute: (force) =>
    invoke<void>(IPC_CHANNELS.refreshMicMute, force),
  loadMicMutePackages: () =>
    invoke<void>(IPC_CHANNELS.loadMicMutePackages),
  forceDisableMicMute: () =>
    invoke<void>(IPC_CHANNELS.forceDisableMicMute),

  searchPlaces: (query) =>
    invoke<MockLocationPlace[]>(IPC_CHANNELS.searchPlaces, query),
  reverseGeocode: (coordinate: MockLocationCoordinate) =>
    invoke<MockLocationPlace | null>(
      IPC_CHANNELS.reverseGeocode,
      coordinate
    ),
  adoptMockLocation: (
    place: MockLocationPlace,
    provider: MockLocationProvider,
    accuracy: number
  ) =>
    invoke<void>(
      IPC_CHANNELS.adoptMockLocation,
      place,
      provider,
      accuracy
    ),
  applyMockLocation: (input: ApplyMockLocationInput) =>
    invoke<void>(IPC_CHANNELS.applyMockLocation, input),
  updateMockLocation: (input: ApplyMockLocationInput) =>
    invoke<void>(IPC_CHANNELS.updateMockLocation, input),
  stopMockLocation: () =>
    invoke<void>(IPC_CHANNELS.stopMockLocation),
  restoreMockLocation: () =>
    invoke<void>(IPC_CHANNELS.restoreMockLocation),

  setFreeCommand: (command) =>
    invoke<void>(IPC_CHANNELS.setFreeCommand, command),
  runFreeCommand: () => invoke<void>(IPC_CHANNELS.runFreeCommand),

  getVirtualMicSnapshot: () =>
    invoke<VirtualMicSnapshot>(IPC_CHANNELS.getVirtualMicSnapshot),
  onVirtualMicSnapshot: (listener) =>
    subscribe(IPC_CHANNELS.onVirtualMicSnapshot, listener),
  setVirtualMicTarget: (packageName) =>
    invoke<void>(IPC_CHANNELS.setVirtualMicTarget, packageName),
  setVirtualMicVoice: (voiceId) =>
    invoke<void>(IPC_CHANNELS.setVirtualMicVoice, voiceId),
  detectVirtualMic: () =>
    invoke<void>(IPC_CHANNELS.detectVirtualMic),
  startVirtualMic: () => invoke<void>(IPC_CHANNELS.startVirtualMic),
  stopVirtualMic: () => invoke<void>(IPC_CHANNELS.stopVirtualMic),
  reapplyVirtualMicMix: () =>
    invoke<void>(IPC_CHANNELS.reapplyVirtualMicMix),
  setVirtualMicIsolation: (enabled) =>
    invoke<void>(IPC_CHANNELS.setVirtualMicIsolation, enabled),
  restoreVirtualMicIsolation: () =>
    invoke<void>(IPC_CHANNELS.restoreVirtualMicIsolation),
  synthesizeSpeech: (text, voiceId) =>
    invoke<Uint8Array>(IPC_CHANNELS.synthesizeSpeech, text, voiceId),
  enqueueVirtualMicPcm: (input: EnqueuePcmInput) =>
    invoke<void>(IPC_CHANNELS.enqueueVirtualMicPcm, input),
  setVirtualMicSynthesizing: (value) =>
    invoke<void>(IPC_CHANNELS.setVirtualMicSynthesizing, value),

  getMirrorSnapshot: () =>
    invoke<MirrorSnapshot>(IPC_CHANNELS.getMirrorSnapshot),
  onMirrorSnapshot: (listener) =>
    subscribe(IPC_CHANNELS.onMirrorSnapshot, listener),
  onMirrorVideo: (listener) =>
    subscribe<MirrorVideoPacket>(IPC_CHANNELS.onMirrorVideo, listener),
  startMirror: () => invoke<void>(IPC_CHANNELS.startMirror),
  stopMirror: () => invoke<void>(IPC_CHANNELS.stopMirror),
  setMirrorControl: (enabled) =>
    invoke<void>(IPC_CHANNELS.setMirrorControl, enabled),
  getMirrorCache: () =>
    invoke<MirrorCache>(IPC_CHANNELS.getMirrorCache),
  sendMirrorControl: (data: Uint8Array) =>
    invoke<void>(IPC_CHANNELS.sendMirrorControl, data),
  reportMirrorFirstFrame: () =>
    invoke<void>(IPC_CHANNELS.reportMirrorFirstFrame),
  openMonitorWindow: () =>
    invoke<void>(IPC_CHANNELS.openMonitorWindow),
  closeMonitorWindow: () =>
    invoke<void>(IPC_CHANNELS.closeMonitorWindow),

  navigate: (section: SectionId) =>
    invoke<void>('app:navigate', section)
}

contextBridge.exposeInMainWorld('txz', api)

