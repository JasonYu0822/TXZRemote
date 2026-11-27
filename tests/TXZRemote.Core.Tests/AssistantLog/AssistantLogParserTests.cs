using TXZRemote.Core.AssistantLog;
using Xunit;

namespace TXZRemote.Core.Tests.AssistantLog;

public sealed class AssistantLogParserTests
{
    [Fact]
    public void FormatsThreadtimeDisplayLineAndTtsEvent()
    {
        const string raw =
            "11-10 20:15:46.398 13388 13388 D MdsMixSpeechSynthesizer: speak Synthesis(type=11, state=Created, text=, extras=Bundle[{LLM_ID=zhuc}], id=x, voiceInfo=null)";

        Assert.Equal(
            "20:15:46.398 D/MdsMixSpeechSynthesizer: speak Synthesis(type=11, state=Created, text=, extras=Bundle[{LLM_ID=zhuc}], id=x, voiceInfo=null)",
            AssistantLogParser.DisplayLine(raw)
        );

        var parsed = Assert.IsType<TtsEvent>(AssistantLogParser.EventFromLine(raw));
        Assert.Equal(11, parsed.Type);
        Assert.Equal(string.Empty, parsed.Text);
    }

    [Fact]
    public void RecognizesTtsSemanticRecognitionKwsEchoConnectCancelAndStartEnd()
    {
        Assert.Equal<AssistantLogEvent?>(
            new TtsEvent(
                10,
                "深圳市今天……级(北风)"
            ),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:37.581 13388 13388 D MdsMixSpeechSynthesizer: speak Synthesis(type=10, state=Created, text=深圳市今天……级(北风), extras=Bundle[{}], id=x, voiceInfo=null)"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new SemanticEvent(
                "weather",
                "query",
                "深圳市今天的天气情况是：晴，15至22℃，2级(北风)"
            ),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:37.487 13388 13418 I DefaultSemanticAnalysisStrategy: final semantic[TxzOnlineNlu]: key=TXZ#SEMANTIC#SEMANTIC_ANALYSIS_RESULT, semantic=TxzSemantic(domain=weather, intent=query, style=, answer=深圳市今天的天气情况是：晴，15至22℃，2级(北风), confidence=0.0, text=深圳的天气怎么样)"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new RecognitionEvent("深圳的天气怎么样", false),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:36.447 13388 13388 D VoiceAssistantWin: [0011] onRecognitionResultChange isLastResult=false, text=深圳的天气怎么样"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new RecognitionEvent("深圳的天气怎么样", true),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:36.447 13388 13388 D asr_online: OnlineResultDTO(code=200, content=深圳的天气怎么样, contentType=text)"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new KwsEvent("你好小踢"),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:32.360 13388 13388 D MdsKeywordsSpeechRecognizer: [0001-zh]: on kws result: 你好小踢, isLast = false"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new CommandEchoEvent("今天天气怎么样"),
            AssistantLogParser.EventFromLine(
                "11-10 20:33:29.018 13388 13388 D ConsoleInvokeReceiver: receive uri invoke cmd=comm.asr.startWithRawText, query=今天天气怎么样"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new ConnectIdEvent("3b673914519f37599fa216df4075b141"),
            AssistantLogParser.EventFromLine(
                "11-10 20:13:51.585 13388 13486 I asr_online: generateConnectId->create connect_id = 3b673914519f37599fa216df4075b141[asr_online.cpp:2052]"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new CancelEvent(),
            AssistantLogParser.EventFromLine(
                "11-10 20:15:48.964 13388 13486 I asr_online: recognizeCancel->[24] send cancel cmd:{\"command\":\"CANCEL\",\"connect_id\":\"15f5d9a934511ef5e2d2c5a507d622b3\"}[asr_online.cpp:1674]"
            )
        );

        Assert.Equal<AssistantLogEvent?>(
            new AssistantStartEvent(),
            AssistantLogParser.EventFromLine(
                "11-10 20:15:51.198 13388 13418 V PositionSession: [0001-primary] enqueue state=-1, task=TxzIntentKey(value=TXZ#ASSISTANT#START)"
            )
        );
        Assert.Equal<AssistantLogEvent?>(
            new AssistantEndEvent(),
            AssistantLogParser.EventFromLine(
                "11-10 20:15:48.959 13388 13418 V PositionSession: [0001-primary] enqueue state=0, task=TxzIntentKey(value=TXZ#ASSISTANT#END)"
            )
        );
        Assert.Equal<AssistantLogEvent?>(
            new ProtocolCommandEvent("CANCEL"),
            AssistantLogParser.EventFromLine(
                "11-10 20:15:48.964 13388 13486 I asr_online: {\"command\":\"CANCEL\"}"
            )
        );
    }

    [Fact]
    public void DistinguishesActivityAndHeartbeatLines()
    {
        Assert.False(
            AssistantLogParser.IsRelevant(
                "11-10 20:32:45.159 13388 13435 I txz_cloud_server: heart_beat :35ms"
            )
        );
        Assert.True(AssistantLogParser.IsAnswerActivity("speak Synthesis(type=10, text=x)"));
        Assert.True(AssistantLogParser.IsRelevant("11-10 20:13:51.585 I asr_online: hello"));
        Assert.Null(AssistantLogParser.EventFromLine("no event here"));
    }

    [Fact]
    public void SplitsSessionsAtDocumentedEventBoundaries()
    {
        Assert.True(AssistantLogSessionSplitter.StartsSession(new AssistantStartEvent()));
        Assert.True(AssistantLogSessionSplitter.StartsSession(new KwsEvent("你好小踢")));
        Assert.False(AssistantLogSessionSplitter.StartsSession(new TtsEvent(10, "x")));
        Assert.True(
            AssistantLogSessionSplitter.EndsSession(
                new AssistantEndEvent(),
                false
            )
        );
        Assert.False(
            AssistantLogSessionSplitter.EndsSession(
                new CancelEvent(),
                false
            )
        );
        Assert.True(
            AssistantLogSessionSplitter.EndsSession(
                new CancelEvent(),
                true
            )
        );
        Assert.False(
            AssistantLogSessionSplitter.ShouldEndAfter(
                new ConnectIdEvent("a"),
                true,
                TimeSpan.FromSeconds(2)
            )
        );
        Assert.True(
            AssistantLogSessionSplitter.ShouldEndAfter(
                new ConnectIdEvent("b"),
                true,
                TimeSpan.FromSeconds(3)
            )
        );
        Assert.True(
            AssistantLogSessionSplitter.ShouldEndBefore(
                new KwsEvent("新唤醒"),
                true
            )
        );
    }
}
