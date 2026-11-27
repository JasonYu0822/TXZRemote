import { existsSync } from 'node:fs'
import { join } from 'node:path'
import { app } from 'electron'
import type {
  ResourceProbe,
  RuntimeStatus
} from '../../../shared/domain'
import { adbRunner } from '../adb/adbRunner'

function resourcesRoot(): string {
  return app.isPackaged
    ? join(process.resourcesPath, 'resources')
    : join(app.getAppPath(), 'resources')
}

function probe(
  id: ResourceProbe['id'],
  label: string,
  path: string | null
): ResourceProbe {
  return {
    id,
    label,
    path,
    exists: Boolean(path && existsSync(path))
  }
}

export async function getRuntimeStatus(): Promise<RuntimeStatus> {
  const root = resourcesRoot()
  const adbPath = adbRunner.binaryPath
  return {
    resources: [
      probe('adb', 'ADB', adbPath),
      probe(
        'virtualMicJar',
        '虚拟麦克风 helper',
        join(root, 'txz-vmic.jar')
      ),
      probe(
        'scrcpyServer',
        'Scrcpy server',
        join(root, 'scrcpy-server')
      )
    ],
    adbVersion: adbPath ? await adbRunner.readVersion() : null
  }
}

