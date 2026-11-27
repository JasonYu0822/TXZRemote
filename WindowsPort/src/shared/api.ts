import type {
  AdbDevice,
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
} from './domain'
import type { SectionId } from './navigation'

export const IPC_CHANNELS = {
  getAppInfo: 'app:get-info',
  getRuntimeStatus: 'runtime:get-status',
  getSnapshot: 'app:get-snapshot',
  onSnapshot: 'app:snapshot',
  onCommand: 'app:command',
  onCloseRequest: 'app:close-request',
  confirmClose: 'app:confirm-close',
  cancelClose: 'app:cancel-close',

  setAdbMode: 'adb:set-mode',
  setAdbCustomPath: 'adb:set-custom-path',
  chooseAdbPath: 'adb:choose-path',
  applyAdbSettings: 'adb:apply-settings',
  setRestartAdb: 'adb:set-restart-on-launch',
  restartAdb: 'adb:restart',
  refreshDevices: 'devices:refresh',
  selectDevice: 'devices:select',
  renameDevice: 'devices:rename',
  disconnectAll: 'devices:disconnect-all',

  setPairField: 'pairing:set-field',
  pair: 'pairing:pair',
  connect: 'pairing:connect',
  startQrPairing: 'pairing:start-qr',
  cancelQrPairing: 'pairing:cancel-qr',

  setBroadcastText: 'broadcast:set-text',
  setBroadcastAction: 'broadcast:set-action',
  setUriTemplate: 'broadcast:set-uri-template',
  setBroadcastExtraArgs: 'broadcast:set-extra-args',
  sendBroadcast: 'broadcast:send',
  toggleVoiceFavorite: 'broadcast:toggle-favorite',
  setCaptureLogcat: 'logs:set-capture-logcat',
  exportLogs: 'logs:export',
  clearLogs: 'logs:clear',

  quickAction: 'tools:quick-action',
  remoteKey: 'tools:remote-key',
  callEvent: 'tools:call-event',
  loadProcesses: 'processes:load',
  killProcess: 'processes:kill',
  forceStopProcess: 'processes:force-stop',
  clearAppData: 'processes:clear-data',
  uninstallApp: 'processes:uninstall',
  chooseAndInstallApk: 'apps:install-apk',
  captureScreenshot: 'files:screenshot',
  exportTxzLog: 'files:export-txz-log',
  exportVoiceRecordings: 'files:export-recordings',
  decodeRf: 'files:decode-rf',
  readFile: 'files:read',

  setMicMuteMode: 'mic-mute:set-mode',
  setMicMutePackage: 'mic-mute:set-package',
  setMicMute: 'mic-mute:set-enabled',
  refreshMicMute: 'mic-mute:refresh',
  loadMicMutePackages: 'mic-mute:load-packages',
  forceDisableMicMute: 'mic-mute:force-disable',

  searchPlaces: 'location:search',
  reverseGeocode: 'location:reverse',
  adoptMockLocation: 'location:adopt',
  applyMockLocation: 'location:apply',
  updateMockLocation: 'location:update',
  stopMockLocation: 'location:stop',
  restoreMockLocation: 'location:restore',

  setFreeCommand: 'command:set',
  runFreeCommand: 'command:run',

  getVirtualMicSnapshot: 'virtual-mic:get-snapshot',
  onVirtualMicSnapshot: 'virtual-mic:snapshot',
  setVirtualMicTarget: 'virtual-mic:set-target',
  setVirtualMicVoice: 'virtual-mic:set-voice',
  detectVirtualMic: 'virtual-mic:detect',
  startVirtualMic: 'virtual-mic:start',
  stopVirtualMic: 'virtual-mic:stop',
  reapplyVirtualMicMix: 'virtual-mic:reapply',
  setVirtualMicIsolation: 'virtual-mic:set-isolation',
  restoreVirtualMicIsolation: 'virtual-mic:restore-isolation',
  synthesizeSpeech: 'virtual-mic:synthesize',
  enqueueVirtualMicPcm: 'virtual-mic:enqueue-pcm',
  setVirtualMicSynthesizing: 'virtual-mic:set-synthesizing',

  getMirrorSnapshot: 'mirror:get-snapshot',
  onMirrorSnapshot: 'mirror:snapshot',
  onMirrorVideo: 'mirror:video',
  startMirror: 'mirror:start',
  stopMirror: 'mirror:stop',
  setMirrorControl: 'mirror:set-control',
  getMirrorCache: 'mirror:get-cache',
  sendMirrorControl: 'mirror:send-control',
  reportMirrorFirstFrame: 'mirror:first-frame',
  openMonitorWindow: 'mirror:open-monitor',
  closeMonitorWindow: 'mirror:close-monitor'
} as const

export type IpcChannel = (typeof IPC_CHANNELS)[keyof typeof IPC_CHANNELS]

export type Unsubscribe = () => void

export interface TxzApi {
  getAppInfo(): Promise<AppInfo>
  getRuntimeStatus(): Promise<RuntimeStatus>
  getSnapshot(): Promise<AppSnapshot>
  onSnapshot(listener: (snapshot: AppSnapshot) => void): Unsubscribe
  onCommand(listener: (command: AppCommand) => void): Unsubscribe
  onCloseRequest(listener: (request: CloseRequest) => void): Unsubscribe
  confirmClose(): Promise<void>
  cancelClose(): Promise<void>

  setAdbMode(mode: AppSnapshot['adbMode']): Promise<void>
  setAdbCustomPath(path: string): Promise<void>
  chooseAdbPath(): Promise<string | null>
  applyAdbSettings(): Promise<void>
  setRestartAdb(enabled: boolean): Promise<void>
  restartAdb(): Promise<void>
  refreshDevices(): Promise<void>
  selectDevice(serial: string): Promise<void>
  renameDevice(serial: string, name: string): Promise<void>
  disconnectAll(): Promise<void>

  setPairField(field: 'pairHost' | 'pairPort' | 'pairCode' | 'connectHost' | 'connectPort', value: string): Promise<void>
  pair(): Promise<void>
  connect(): Promise<void>
  startQrPairing(): Promise<void>
  cancelQrPairing(): Promise<void>

  setBroadcastText(text: string): Promise<void>
  setBroadcastAction(action: string): Promise<void>
  setUriTemplate(template: string): Promise<void>
  setBroadcastExtraArgs(extra: string): Promise<void>
  sendBroadcast(): Promise<void>
  toggleVoiceFavorite(text: string): Promise<void>
  setCaptureLogcat(enabled: boolean): Promise<void>
  exportLogs(): Promise<void>
  clearLogs(): Promise<void>

  quickAction(action: string): Promise<void>
  remoteKey(key: string): Promise<void>
  callEvent(input: SendCallEventInput): Promise<void>
  loadProcesses(force: boolean): Promise<ProcessInfo[]>
  killProcess(pid: string): Promise<void>
  forceStopProcess(pid: string): Promise<void>
  clearAppData(pid: string): Promise<void>
  uninstallApp(pid: string): Promise<void>
  chooseAndInstallApk(): Promise<void>
  captureScreenshot(): Promise<void>
  exportTxzLog(): Promise<void>
  exportVoiceRecordings(): Promise<void>
  decodeRf(userKey: string): Promise<void>
  readFile(path: string): Promise<Uint8Array>

  setMicMuteMode(mode: AppSnapshot['micMute']['mode']): Promise<void>
  setMicMutePackage(packageName: string): Promise<void>
  setMicMute(enabled: boolean): Promise<void>
  refreshMicMute(force: boolean): Promise<void>
  loadMicMutePackages(): Promise<void>
  forceDisableMicMute(): Promise<void>

  searchPlaces(query: string): Promise<MockLocationPlace[]>
  reverseGeocode(coordinate: MockLocationCoordinate): Promise<MockLocationPlace | null>
  adoptMockLocation(place: MockLocationPlace, provider: MockLocationProvider, accuracy: number): Promise<void>
  applyMockLocation(input: ApplyMockLocationInput): Promise<void>
  updateMockLocation(input: ApplyMockLocationInput): Promise<void>
  stopMockLocation(): Promise<void>
  restoreMockLocation(): Promise<void>

  setFreeCommand(command: string): Promise<void>
  runFreeCommand(): Promise<void>

  getVirtualMicSnapshot(): Promise<VirtualMicSnapshot>
  onVirtualMicSnapshot(listener: (snapshot: VirtualMicSnapshot) => void): Unsubscribe
  setVirtualMicTarget(packageName: string): Promise<void>
  setVirtualMicVoice(voiceId: string): Promise<void>
  detectVirtualMic(): Promise<void>
  startVirtualMic(): Promise<void>
  stopVirtualMic(): Promise<void>
  reapplyVirtualMicMix(): Promise<void>
  setVirtualMicIsolation(enabled: boolean): Promise<void>
  restoreVirtualMicIsolation(): Promise<void>
  synthesizeSpeech(text: string, voiceId: string): Promise<Uint8Array>
  enqueueVirtualMicPcm(input: EnqueuePcmInput): Promise<void>
  setVirtualMicSynthesizing(value: boolean): Promise<void>

  getMirrorSnapshot(): Promise<MirrorSnapshot>
  onMirrorSnapshot(listener: (snapshot: MirrorSnapshot) => void): Unsubscribe
  onMirrorVideo(listener: (packet: MirrorVideoPacket) => void): Unsubscribe
  startMirror(): Promise<void>
  stopMirror(): Promise<void>
  setMirrorControl(enabled: boolean): Promise<void>
  getMirrorCache(): Promise<MirrorCache>
  sendMirrorControl(data: Uint8Array): Promise<void>
  reportMirrorFirstFrame(): Promise<void>
  openMonitorWindow(): Promise<void>
  closeMonitorWindow(): Promise<void>

  navigate(section: SectionId): Promise<void>
}

