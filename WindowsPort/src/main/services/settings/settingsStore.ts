import {
  existsSync,
  mkdirSync,
  readFileSync,
  renameSync,
  writeFileSync
} from 'node:fs'
import { dirname, join } from 'node:path'
import type {
  AdbMode,
  MicMuteMode,
  MockLocationPlace,
  MockLocationProvider,
  VoiceHistoryEntry
} from '../../../shared/domain'

export interface StoredMicMuteState {
  mode: MicMuteMode
  packageName: string | null
  serial: string | null
  updatedAt: string
}

export interface StoredMockLocationState {
  provider: MockLocationProvider
  place: MockLocationPlace
  accuracy: number
  serial: string | null
  locationEnabledOriginally: boolean | null
  mockLocationAppOpsOriginally: string | null
  providerRemoved: boolean | null
  updatedAt: string
}

export interface PersistedSettings {
  version: 1
  adbMode: AdbMode
  adbCustomPath: string
  restartAdbOnLaunch: boolean
  captureLogcatOnLog: boolean
  nicknames: Record<string, string>
  pairHost: string
  pairPort: string
  connectHost: string
  connectPort: string
  voiceHistory: VoiceHistoryEntry[]
  micMuteStates: Record<string, StoredMicMuteState>
  mockLocationStates: Record<string, StoredMockLocationState>
  mockLocationLastPlace: MockLocationPlace | null
  virtualMicTargetPackage: string
  virtualMicVoiceIdentifier: string
  virtualMicIsolateDeviceMicrophone: boolean
  virtualMicMicIsolationPendingSerial: string | null
  screenMirrorControlEnabled: boolean
}

const DEFAULT_SETTINGS: PersistedSettings = {
  version: 1,
  adbMode: 'bundled',
  adbCustomPath: '',
  restartAdbOnLaunch: true,
  captureLogcatOnLog: false,
  nicknames: {},
  pairHost: '',
  pairPort: '',
  connectHost: '',
  connectPort: '',
  voiceHistory: [],
  micMuteStates: {},
  mockLocationStates: {},
  mockLocationLastPlace: null,
  virtualMicTargetPackage: 'com.txzing.voiceassistant',
  virtualMicVoiceIdentifier: 'zh-CN-XiaoxiaoNeural',
  virtualMicIsolateDeviceMicrophone: false,
  virtualMicMicIsolationPendingSerial: null,
  screenMirrorControlEnabled: false
}

export class SettingsStore {
  private readonly filePath: string
  private value: PersistedSettings

  constructor(filePath: string) {
    this.filePath = filePath
    this.value = this.load()
  }

  static inUserData(userDataPath: string): SettingsStore {
    return new SettingsStore(join(userDataPath, 'settings.json'))
  }

  get current(): PersistedSettings {
    return this.value
  }

  update(patch: Partial<PersistedSettings>): void {
    this.value = { ...this.value, ...patch, version: 1 }
    this.save()
  }

  private load(): PersistedSettings {
    if (!existsSync(this.filePath)) return structuredClone(DEFAULT_SETTINGS)
    try {
      const parsed = JSON.parse(
        readFileSync(this.filePath, 'utf8')
      ) as Partial<PersistedSettings>
      return {
        ...structuredClone(DEFAULT_SETTINGS),
        ...parsed,
        version: 1,
        nicknames: { ...(parsed.nicknames ?? {}) },
        voiceHistory: parsed.voiceHistory ?? [],
        micMuteStates: { ...(parsed.micMuteStates ?? {}) },
        mockLocationStates: { ...(parsed.mockLocationStates ?? {}) }
      }
    } catch {
      return structuredClone(DEFAULT_SETTINGS)
    }
  }

  private save(): void {
    mkdirSync(dirname(this.filePath), { recursive: true })
    const temporary = `${this.filePath}.tmp`
    writeFileSync(temporary, JSON.stringify(this.value, null, 2), 'utf8')
    renameSync(temporary, this.filePath)
  }
}

