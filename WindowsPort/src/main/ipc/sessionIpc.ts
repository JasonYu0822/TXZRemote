import { ipcMain } from 'electron'
import type { EnqueuePcmInput, MirrorCache, MirrorSnapshot, VirtualMicSnapshot } from '../../shared/domain'
import { IPC_CHANNELS } from '../../shared/api'
import type { AppController } from '../services/app/appController'
import { edgeTTSClient } from '../services/tts/edgeTtsClient'
import { isTrustedSender } from './trust'

function handle<TArgs extends unknown[], TResult>(
  channel: string,
  listener: (...args: TArgs) => TResult | Promise<TResult>
): void {
  ipcMain.handle(channel, (event, ...args) => {
    if (!isTrustedSender(event)) throw new Error('IPC sender is not trusted')
    return listener(...(args as TArgs))
  })
}

export function registerSessionIpc(controller: AppController): void {
  handle<[], VirtualMicSnapshot>(
    IPC_CHANNELS.getVirtualMicSnapshot,
    () => controller.virtualMic.snapshot()
  )
  handle(IPC_CHANNELS.setVirtualMicTarget, (packageName: string) => {
    controller.virtualMic.setTargetPackage(packageName)
  })
  handle(IPC_CHANNELS.setVirtualMicVoice, (voiceId: string) => {
    controller.virtualMic.setVoiceIdentifier(voiceId)
  })
  handle(IPC_CHANNELS.detectVirtualMic, () =>
    controller.virtualMic.detect()
  )
  handle(IPC_CHANNELS.startVirtualMic, () =>
    controller.virtualMic.start()
  )
  handle(IPC_CHANNELS.stopVirtualMic, () =>
    controller.virtualMic.stop()
  )
  handle(IPC_CHANNELS.reapplyVirtualMicMix, () =>
    controller.virtualMic.reapplyMix()
  )
  handle(IPC_CHANNELS.setVirtualMicIsolation, (enabled: boolean) =>
    controller.virtualMic.setIsolateDeviceMicrophone(enabled)
  )
  handle(IPC_CHANNELS.restoreVirtualMicIsolation, () =>
    controller.virtualMic.restoreMicIsolationManually()
  )
  handle(
    IPC_CHANNELS.synthesizeSpeech,
    (text: string, voiceId: string) =>
      edgeTTSClient.synthesizeMP3(text, voiceId)
  )
  handle(
    IPC_CHANNELS.enqueueVirtualMicPcm,
    (input: EnqueuePcmInput) => {
      const samples =
        input.samples instanceof Int16Array
          ? input.samples
          : Int16Array.from(input.samples as ArrayLike<number>)
      controller.virtualMic.enqueuePcm(
        samples,
        input.sourceSampleCount
      )
    }
  )
  handle(
    IPC_CHANNELS.setVirtualMicSynthesizing,
    (value: boolean) => {
      controller.virtualMic.setSynthesizing(value)
    }
  )

  handle<[], MirrorSnapshot>(
    IPC_CHANNELS.getMirrorSnapshot,
    () => controller.mirror.snapshot()
  )
  handle(IPC_CHANNELS.startMirror, () => controller.mirror.start())
  handle(IPC_CHANNELS.stopMirror, () => controller.mirror.stop())
  handle(IPC_CHANNELS.setMirrorControl, (enabled: boolean) =>
    controller.mirror.setControlEnabled(enabled)
  )
  handle<[], MirrorCache>(
    IPC_CHANNELS.getMirrorCache,
    () => controller.mirror.getCache()
  )
  handle(IPC_CHANNELS.sendMirrorControl, (data: Uint8Array) => {
    controller.mirror.sendControl(new Uint8Array(data))
  })
  handle(IPC_CHANNELS.reportMirrorFirstFrame, () => {
    controller.mirror.reportFirstFrame()
  })
}

