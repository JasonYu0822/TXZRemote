using System.Globalization;
using System.Text.RegularExpressions;

namespace TXZRemote.Core.AssistantLog;

public enum AssistantLogSource
{
    Broadcast,
    VirtualMic
}

public enum AssistantLogEventKind
{
    Kws,
    AssistantStart,
    AssistantEnd,
    ConnectId,
    Cancel,
    Tts,
    Semantic,
    Recognition,
    CommandEcho,
    ProtocolCommand
}

public abstract record AssistantLogEvent(AssistantLogEventKind Kind);

public sealed record KwsEvent(string Text)
    : AssistantLogEvent(AssistantLogEventKind.Kws);

public sealed record AssistantStartEvent()
    : AssistantLogEvent(AssistantLogEventKind.AssistantStart);

public sealed record AssistantEndEvent()
    : AssistantLogEvent(AssistantLogEventKind.AssistantEnd);

public sealed record ConnectIdEvent(string Id)
    : AssistantLogEvent(AssistantLogEventKind.ConnectId);

public sealed record CancelEvent()
    : AssistantLogEvent(AssistantLogEventKind.Cancel);

public sealed record TtsEvent(int Type, string Text)
    : AssistantLogEvent(AssistantLogEventKind.Tts);

public sealed record SemanticEvent(string Domain, string Intent, string Answer)
    : AssistantLogEvent(AssistantLogEventKind.Semantic);

public sealed record RecognitionEvent(string Text, bool IsFinal)
    : AssistantLogEvent(AssistantLogEventKind.Recognition);

public sealed record CommandEchoEvent(string Text)
    : AssistantLogEvent(AssistantLogEventKind.CommandEcho);

public sealed record ProtocolCommandEvent(string Command)
    : AssistantLogEvent(AssistantLogEventKind.ProtocolCommand);

public static class AssistantLogParser
{
    public const string HistoryKey = "assistantLogHistory.v1";
    public const int HistoryLimit = 20;
    public const int MaxStoredLines = 4_000;
    public const int MaxVisibleLines = 1_200;

    private static readonly Regex DisplayRegex = new(
        @"^\d{2}-\d{2} (\d{2}:\d{2}:\d{2}\.\d{3})\s+\d+\s+\d+\s+([VDIWEF])\s+(.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex KwsRegex = new(
        @"on kws result: (.*?)(?:, isLast = (?:true|false))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex RecognitionRegex = new(
        @"onRecognitionResultChange isLastResult=(true|false), text=(.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex OnlineFinalRegex = new(
        @"OnlineResultDTO\(code=200,.*?content=(.*?), contentType=",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex SemanticRegex = new(
        @"final semantic\[[^\]]*\]: .*?semantic=TxzSemantic\(domain=([^,]*), intent=([^,]*), style=[^,]*, answer=(.*?), confidence=",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex TtsRegex = new(
        @"speak Synthesis\(type=(\d+), state=[^,]+, text=(.*?), extras=",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex EchoRegex = new(
        @"ConsoleInvokeReceiver: receive uri invoke cmd=[^,]+, query=(.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex EmitRegex = new(
        @"SourceIntentTransform: emit: [^,]+, text = (.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex ConnectRegex = new(
        @"(?:generateConnectId->create connect_id = |sendStartCommandToServer->start-up connect_id = )([0-9A-Fa-f]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex ProtocolRegex = new(
        @"""command"":""([A-Z_]+)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly string[] RelevantMarkers =
    [
        "asr_online",
        "AsrOnline",
        "kws",
        "Mds",
        "VoiceAssistantWin",
        "DefaultSemanticAnalysisStrategy",
        "speak Synthesis",
        "tts_online",
        "TxzGuiManager",
        "TxzIntentManager",
        "TxzSessionManager",
        "PositionSession",
        "ConsoleInvokeReceiver",
        "SourceIntentTransform",
        "OnlineResultDTO",
        "KeywordsResultMerger",
        "TxzKeywordsManager",
        "TxzCommand",
        "TxzTask",
        "MdsLLMRequester"
    ];

    private static readonly string[] AnswerActivityMarkers =
    [
        "speak Synthesis",
        "final semantic",
        "MdsLLMRequester",
        "TxzGuiManager",
        "tts_online",
        "TtsControllerSingleImpl"
    ];

    public static string DisplayLine(string raw)
    {
        var match = DisplayRegex.Match(raw);
        return match.Success
            ? string.Concat(
                match.Groups[1].Value,
                " ",
                match.Groups[2].Value,
                "/",
                match.Groups[3].Value
            )
            : raw;
    }

    public static AssistantLogEvent? EventFromLine(string raw)
    {
        if (raw.Contains("TXZ#ASSISTANT#START", StringComparison.Ordinal))
        {
            return new AssistantStartEvent();
        }

        if (raw.Contains("TXZ#ASSISTANT#END", StringComparison.Ordinal))
        {
            return new AssistantEndEvent();
        }

        var match = ConnectRegex.Match(raw);
        if (match.Success)
        {
            return new ConnectIdEvent(match.Groups[1].Value);
        }

        if (raw.Contains("recognizeCancel->", StringComparison.Ordinal)
            && raw.Contains("send cancel cmd", StringComparison.Ordinal))
        {
            return new CancelEvent();
        }

        match = KwsRegex.Match(raw);
        if (match.Success)
        {
            var text = match.Groups[1].Value.Trim();
            if (text.Length > 0)
            {
                return new KwsEvent(text);
            }
        }

        match = TtsRegex.Match(raw);
        if (match.Success
            && int.TryParse(
                match.Groups[1].Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var ttsType))
        {
            return new TtsEvent(ttsType, match.Groups[2].Value);
        }

        match = SemanticRegex.Match(raw);
        if (match.Success)
        {
            return new SemanticEvent(
                match.Groups[1].Value,
                match.Groups[2].Value,
                match.Groups[3].Value
            );
        }

        match = RecognitionRegex.Match(raw);
        if (match.Success)
        {
            return new RecognitionEvent(
                match.Groups[2].Value,
                string.Equals(match.Groups[1].Value, "true", StringComparison.Ordinal)
            );
        }

        match = OnlineFinalRegex.Match(raw);
        if (match.Success)
        {
            return new RecognitionEvent(match.Groups[1].Value, true);
        }

        match = EchoRegex.Match(raw);
        if (match.Success)
        {
            return new CommandEchoEvent(match.Groups[1].Value);
        }

        match = EmitRegex.Match(raw);
        if (match.Success)
        {
            return new CommandEchoEvent(match.Groups[1].Value);
        }

        match = ProtocolRegex.Match(raw);
        if (match.Success)
        {
            return new ProtocolCommandEvent(match.Groups[1].Value);
        }

        return null;
    }

    public static bool IsRelevant(string raw)
    {
        return RelevantMarkers.Any(marker => raw.Contains(marker, StringComparison.Ordinal));
    }

    public static bool IsAnswerActivity(string raw)
    {
        return AnswerActivityMarkers.Any(
            marker => raw.Contains(marker, StringComparison.Ordinal)
        );
    }
}
