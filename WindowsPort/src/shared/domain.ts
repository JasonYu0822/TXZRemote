import type { SectionId } from './navigation'

export type AdbMode = 'bundled' | 'custom'
export type MicMuteMode = 'app' | 'device'
export type DeviceScreenState = 'unknown' | 'unlocked' | 'locked' | 'screenOff'
export type LogLevel = 'info' | 'success' | 'warning' | 'error'
export type MockLocationProvider = 'gps' | 'fused'
export type MirrorPhaseKind =
  | 'idle'
  | 'starting'
  | 'waitingForVideo'
  | 'streaming'
  | 'stopping'
  | 'failed'
export type VirtualMicPhase =
  | 'idle'
  | 'checking'
  | 'ready'
  | 'starting'
  | 'streaming'
  | 'stopping'
  | 'failed'

export interface AdbDevice {
  serial: string
  state: string
  product: string | null
  model: string | null
  device: string | null
  transportId: string | null
}

export interface LogEntry {
  id: string
  date: string
  level: LogLevel
  text: string
  detail: string | null
}

export interface VoiceHistoryEntry {
  text: string
  useCount: number
  lastUsed: string
  isFavorite: boolean
}

export interface ProcessInfo {
  user: string
  pid: string
  ppid: string
  virtualSize: string
  residentSize: string
  name: string
}

export interface QRPayload {
  serviceName: string
  password: string
  stringValue: string
}

export type QRPairState =
  | { kind: 'idle' }
  | { kind: 'waiting' }
  | { kind: 'discovered'; address: string }
  | { kind: 'pairing' }
  | { kind: 'paired'; address: string }
  | { kind: 'connecting' }
  | { kind: 'connected'; address: string }
  | { kind: 'failed'; message: string }

export interface MockLocationCoordinate {
  latitude: number
  longitude: number
}

export interface MockLocationPlace {
  name: string
  address: string
  coordinate: MockLocationCoordinate
}

export interface MicMuteSnapshot {
  mode: MicMuteMode
  packageName: string
  packages: string[]
  packagesLoading: boolean
  active: boolean
  appliedMode: MicMuteMode | null
  appliedPackage: string | null
  appliedSerial: string | null
  appliedStableKey: string | null
  checking: boolean
  note: string | null
  error: string | null
  selectionLocked: boolean
  packagesDescription: string
  statusText: string
  blockingReason: string
  preview: string
}

export interface MockLocationSnapshot {
  active: boolean
  cleanupPending: boolean
  statusNote: string | null
  error: string | null
  appliedPlace: MockLocationPlace | null
  appliedProvider: MockLocationProvider | null
  appliedAccuracy: number | null
  appliedSerial: string | null
  appliedStableKey: string | null
  lastPlace: MockLocationPlace | null
  statusText: string
}

export interface AppSnapshot {
  adbMode: AdbMode
  adbCustomPath: string
  adbCurrentPath: string
  adbVersion: string | null
  adbSource: string
  adbMissing: boolean
  adbOverrideProblem: string | null
  restartAdbOnLaunch: boolean
  captureLogcatOnLog: boolean
  devices: AdbDevice[]
  selectedSerial: string | null
  selectedStableKey: string | null
  targetSerial: string | null
  targetDevice: AdbDevice | null
  deviceScreenState: DeviceScreenState
  nicknames: Record<string, string>
  pairHost: string
  pairPort: string
  pairCode: string
  connectHost: string
  connectPort: string
  qrPayload: QRPayload | null
  qrState: QRPairState
  voiceText: string
  broadcastAction: string
  uriTemplate: string
  broadcastExtraArgs: string
  voiceHistory: VoiceHistoryEntry[]
  processes: ProcessInfo[]
  processesSerial: string | null
  processLoading: boolean
  decodedAudioPath: string | null
  freeCommand: string
  micMute: MicMuteSnapshot
  mockLocation: MockLocationSnapshot
  logs: LogEntry[]
  busy: boolean
  screenMirrorActive: boolean
  virtualMicActive: boolean
  canSendBroadcast: boolean
  broadcastBlockingReason: string
  broadcastArgs: string[]
  broadcastPreview: string
  dataUri: string
  canPair: boolean
  pairBlockingReason: string
  pairAddress: string | null
  pairPreview: string
  canConnect: boolean
  connectBlockingReason: string
  connectAddress: string | null
  connectPreview: string
  deviceToolBlockingReason: string
  canRunFreeCommand: boolean
  freeCommandBlockingReason: string
  freeCommandPreview: string
}

export interface VirtualMicCapabilities {
  sdkInt: number
  release: string
  shellHasRouting: boolean
  hasRemoteSubmix: boolean
  targetInstalled: boolean
  targetUid: number | null
  shellUid: number | null
}

export type VirtualMicRoutingState =
  | { kind: 'unknown' }
  | { kind: 'noRecord' }
  | { kind: 'physical'; device: string }
  | { kind: 'submix'; device: string; active: boolean }

export interface EdgeTTSVoice {
  id: string
  name: string
  gender: string
  style: string
}

export interface VirtualMicSnapshot {
  phase: VirtualMicPhase
  phaseMessage: string | null
  targetPackage: string
  selectedVoiceIdentifier: string
  capabilities: VirtualMicCapabilities | null
  capabilitiesSerial: string | null
  statusDetail: string
  lastError: string | null
  isSynthesizing: boolean
  isPreviewing: boolean
  sentAudioSeconds: number
  routingState: VirtualMicRoutingState
  routingText: string
  isReapplyingMix: boolean
  isolateDeviceMicrophone: boolean
  micIsolationActive: boolean
  micIsolationPendingSerial: string | null
  micIsolationError: string | null
  isTogglingMicIsolation: boolean
  canDetect: boolean
  canStart: boolean
  canStop: boolean
  canSpeak: boolean
  canReapplyMix: boolean
  canToggleMicIsolation: boolean
  statusText: string
  targetUidText: string
  capabilitySummary: string
}

export interface MirrorSnapshot {
  phase: MirrorPhaseKind
  phaseMessage: string | null
  controlEnabled: boolean
  firstFrameReceived: boolean
  videoSize: { width: number; height: number } | null
  statusText: string
  statusDetail: string
  canStart: boolean
  canStop: boolean
  canChangeControlMode: boolean
  showsDisconnectedOverlay: boolean
}

export interface MirrorCache {
  videoSize: { width: number; height: number } | null
  configPayload: Uint8Array | null
  gopPackets: MirrorVideoPacket[]
  controlEnabled: boolean
  serial: string | null
}

export interface VideoSize {
  width: number
  height: number
}

export interface MirrorVideoPacket {
  payload: Uint8Array
  isConfig: boolean
  isKeyFrame: boolean
  presentationTime: number
}

export interface ResourceProbe {
  id: 'adb' | 'virtualMicJar' | 'scrcpyServer' | 'ffmpeg'
  label: string
  path: string | null
  exists: boolean
}

export interface AppInfo {
  name: string
  version: string
  platform: string
  arch: string
  isPackaged: boolean
}

export interface RuntimeStatus {
  resources: ResourceProbe[]
  adbVersion: string | null
}

export interface SendCallEventInput {
  event: 'incoming' | 'makeCall' | 'offhook' | 'idle'
  name: string
  number: string
}

export interface ApplyMockLocationInput {
  place: MockLocationPlace
  provider: MockLocationProvider
  accuracy: number
}

export interface EnqueuePcmInput {
  samples: Int16Array
  sourceSampleCount: number
}

export interface AppCommand {
  kind:
    | 'navigate'
    | 'refresh'
    | 'send-broadcast'
    | 'connect-mirror'
    | 'run-free-command'
    | 'open-monitor'
  section?: SectionId
}

export interface CloseRequest {
  mirroring: boolean
  monitorOpen: boolean
}

