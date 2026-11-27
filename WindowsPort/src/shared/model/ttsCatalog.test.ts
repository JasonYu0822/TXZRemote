import { describe, expect, it } from 'vitest'
import {
  DEFAULT_EDGE_VOICE_ID,
  EDGE_CHINESE_VOICES,
  edgeVoice,
  edgeVoiceDisplayName
} from './ttsCatalog'

describe('Edge TTS catalog', () => {
  it('contains the eight Chinese voices and the original default', () => {
    expect(EDGE_CHINESE_VOICES).toHaveLength(8)
    expect(EDGE_CHINESE_VOICES.map((voice) => voice.id)).toContain(
      DEFAULT_EDGE_VOICE_ID
    )
    expect(edgeVoice(undefined).id).toBe(DEFAULT_EDGE_VOICE_ID)
    expect(edgeVoice('missing').id).toBe(DEFAULT_EDGE_VOICE_ID)
    expect(edgeVoice('zh-CN-YunxiNeural').name).toBe('云希')
    expect(edgeVoiceDisplayName(edgeVoice(DEFAULT_EDGE_VOICE_ID))).toBe(
      '晓晓（女，温暖自然）'
    )
  })
})

