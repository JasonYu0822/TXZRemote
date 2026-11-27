import type { EdgeTTSVoice } from '../domain'

export type { EdgeTTSVoice } from '../domain'

export const DEFAULT_EDGE_VOICE_ID = 'zh-CN-XiaoxiaoNeural'

export const EDGE_CHINESE_VOICES: ReadonlyArray<EdgeTTSVoice> = [
  {
    id: 'zh-CN-XiaoxiaoNeural',
    name: '晓晓',
    gender: '女',
    style: '温暖自然'
  },
  {
    id: 'zh-CN-XiaoyiNeural',
    name: '晓伊',
    gender: '女',
    style: '活泼'
  },
  {
    id: 'zh-CN-YunxiNeural',
    name: '云希',
    gender: '男',
    style: '阳光'
  },
  {
    id: 'zh-CN-YunjianNeural',
    name: '云健',
    gender: '男',
    style: '沉稳'
  },
  {
    id: 'zh-CN-YunyangNeural',
    name: '云扬',
    gender: '男',
    style: '新闻'
  },
  {
    id: 'zh-CN-YunxiaNeural',
    name: '云夏',
    gender: '男',
    style: '少年'
  },
  {
    id: 'zh-CN-liaoning-XiaobeiNeural',
    name: '晓北',
    gender: '女',
    style: '东北话'
  },
  {
    id: 'zh-CN-shaanxi-XiaoniNeural',
    name: '晓妮',
    gender: '女',
    style: '陕西话'
  }
]

export function edgeVoice(id: string | null | undefined): EdgeTTSVoice {
  const matched = id
    ? EDGE_CHINESE_VOICES.find((voice) => voice.id === id)
    : undefined
  return (
    matched ??
    EDGE_CHINESE_VOICES.find((voice) => voice.id === DEFAULT_EDGE_VOICE_ID) ??
    EDGE_CHINESE_VOICES[0]
  )
}

export function edgeVoiceDisplayName(voice: EdgeTTSVoice): string {
  return `${voice.name}（${voice.gender}，${voice.style}）`
}

export const EdgeTTSVoiceCatalog = {
  defaultVoiceID: DEFAULT_EDGE_VOICE_ID,
  chinese: EDGE_CHINESE_VOICES,
  voice: edgeVoice
}

