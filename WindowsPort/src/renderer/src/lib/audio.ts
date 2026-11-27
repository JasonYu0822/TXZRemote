export const TTS_SAMPLE_RATE = 48_000

function audioBufferToMono(buffer: AudioBuffer): Float32Array {
  const output = new Float32Array(buffer.length)
  for (let channel = 0; channel < buffer.numberOfChannels; channel += 1) {
    const source = buffer.getChannelData(channel)
    for (let index = 0; index < source.length; index += 1) {
      output[index] += source[index] / buffer.numberOfChannels
    }
  }
  return output
}

function floatToPcm16(samples: Float32Array): Int16Array {
  const output = new Int16Array(samples.length)
  for (let index = 0; index < samples.length; index += 1) {
    const sample = Math.max(-1, Math.min(1, samples[index]))
    output[index] = sample < 0 ? Math.round(sample * 0x8000) : Math.round(sample * 0x7fff)
  }
  return output
}

export async function decodeMp3To48kPcm(data: Uint8Array): Promise<Int16Array> {
  const context = new AudioContext()
  try {
    const arrayBuffer = new Uint8Array(data).buffer
    const decoded = await context.decodeAudioData(arrayBuffer)
    const mono = audioBufferToMono(decoded)
    const outputLength = Math.max(
      1,
      Math.ceil((decoded.duration || mono.length / decoded.sampleRate) * TTS_SAMPLE_RATE)
    )
    const offline = new OfflineAudioContext(1, outputLength, TTS_SAMPLE_RATE)
    const monoBuffer = offline.createBuffer(1, mono.length, decoded.sampleRate)
    monoBuffer.getChannelData(0).set(mono)
    const source = offline.createBufferSource()
    source.buffer = monoBuffer
    source.connect(offline.destination)
    source.start()
    const rendered = await offline.startRendering()
    return floatToPcm16(rendered.getChannelData(0).slice())
  } finally {
    await context.close().catch(() => undefined)
  }
}

export interface PreviewAudioHandle {
  stop(): void
  done: Promise<void>
}

export async function playMp3Preview(data: Uint8Array): Promise<PreviewAudioHandle> {
  const context = new AudioContext()
  let source: AudioBufferSourceNode | null = null
  let stopped = false

  const cleanup = async (): Promise<void> => {
    if (stopped) return
    stopped = true
    try {
      source?.stop()
    } catch {
      // The source may already have ended.
    }
    source?.disconnect()
    await context.close().catch(() => undefined)
  }

  try {
    const decoded = await context.decodeAudioData(new Uint8Array(data).buffer)
    source = context.createBufferSource()
    source.buffer = decoded
    source.connect(context.destination)
    const done = new Promise<void>((resolve) => {
      if (!source) {
        resolve()
        return
      }
      source.onended = () => {
        void cleanup().finally(resolve)
      }
    })
    await context.resume()
    source.start()
    return {
      stop: () => {
        void cleanup()
      },
      done
    }
  } catch (error) {
    await cleanup()
    throw error
  }
}

