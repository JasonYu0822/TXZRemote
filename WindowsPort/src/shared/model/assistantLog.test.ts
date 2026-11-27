import { describe, expect, it } from 'vitest'
import {
  displayLine,
  eventFromLine,
  isAnswerActivity,
  isRelevant
} from './assistantLog'

describe('assistant log parser', () => {
  it('formats a threadtime display line', () => {
    const raw =
      '11-10 20:15:46.398 13388 13388 D MdsMixSpeechSynthesizer: speak Synthesis(type=11, state=Created, text=, extras=Bundle[{LLM_ID=zhuc}], id=x, voiceInfo=null)'
    expect(displayLine(raw)).toBe(
      '20:15:46.398 D/MdsMixSpeechSynthesizer: speak Synthesis(type=11, state=Created, text=, extras=Bundle[{LLM_ID=zhuc}], id=x, voiceInfo=null)'
    )
    expect(eventFromLine(raw)).toMatchObject({ kind: 'tts', type: 11 })
  })

  it('recognizes TTS, semantic, recognition, KWS, echo, connect, cancel, start/end', () => {
    expect(
      eventFromLine(
        '11-10 20:13:37.581 13388 13388 D MdsMixSpeechSynthesizer: speak Synthesis(type=10, state=Created, text=深圳市今天……级(北风), extras=Bundle[{}], id=x, voiceInfo=null)'
      )
    ).toEqual({ kind: 'tts', type: 10, text: '深圳市今天……级(北风)' })

    expect(
      eventFromLine(
        '11-10 20:13:37.487 13388 13418 I DefaultSemanticAnalysisStrategy: final semantic[TxzOnlineNlu]: key=TXZ#SEMANTIC#SEMANTIC_ANALYSIS_RESULT, semantic=TxzSemantic(domain=weather, intent=query, style=, answer=深圳市今天的天气情况是：晴，15至22℃，2级(北风), confidence=0.0, text=深圳的天气怎么样)'
      )
    ).toEqual({
      kind: 'semantic',
      domain: 'weather',
      intent: 'query',
      answer: '深圳市今天的天气情况是：晴，15至22℃，2级(北风)'
    })

    expect(
      eventFromLine(
        '11-10 20:13:36.447 13388 13388 D VoiceAssistantWin: [0011] onRecognitionResultChange isLastResult=false, text=深圳的天气怎么样'
      )
    ).toEqual({ kind: 'recognition', text: '深圳的天气怎么样', isFinal: false })

    expect(
      eventFromLine(
        '11-10 20:13:32.360 13388 13388 D MdsKeywordsSpeechRecognizer: [0001-zh]: on kws result: 你好小踢, isLast = false'
      )
    ).toEqual({ kind: 'kws', text: '你好小踢' })

    expect(
      eventFromLine(
        '11-10 20:33:29.018 13388 13388 D ConsoleInvokeReceiver: receive uri invoke cmd=comm.asr.startWithRawText, query=今天天气怎么样'
      )
    ).toEqual({ kind: 'commandEcho', text: '今天天气怎么样' })

    expect(
      eventFromLine(
        '11-10 20:13:51.585 13388 13486 I asr_online: generateConnectId->create connect_id = 3b673914519f37599fa216df4075b141[asr_online.cpp:2052]'
      )
    ).toEqual({
      kind: 'connectID',
      id: '3b673914519f37599fa216df4075b141'
    })

    expect(
      eventFromLine(
        '11-10 20:15:48.964 13388 13486 I asr_online: recognizeCancel->[24] send cancel cmd:{"command":"CANCEL","connect_id":"15f5d9a934511ef5e2d2c5a507d622b3"}[asr_online.cpp:1674]'
      )
    ).toEqual({ kind: 'cancel' })

    expect(
      eventFromLine(
        '11-10 20:15:51.198 13388 13418 V PositionSession: [0001-primary] enqueue state=-1, task=TxzIntentKey(value=TXZ#ASSISTANT#START)'
      )
    ).toEqual({ kind: 'assistantStart' })
    expect(
      eventFromLine(
        '11-10 20:15:48.959 13388 13418 V PositionSession: [0001-primary] enqueue state=0, task=TxzIntentKey(value=TXZ#ASSISTANT#END)'
      )
    ).toEqual({ kind: 'assistantEnd' })
  })

  it('distinguishes activity and heartbeat lines', () => {
    expect(
      isRelevant('11-10 20:32:45.159 13388 13435 I txz_cloud_server: heart_beat :35ms')
    ).toBe(false)
    expect(isAnswerActivity('speak Synthesis(type=10, text=x)')).toBe(true)
    expect(isRelevant('11-10 20:13:51.585 I asr_online: hello')).toBe(true)
  })
})

