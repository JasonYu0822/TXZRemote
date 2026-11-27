namespace TXZRemote.Core.AssistantLog;

public static class AssistantLogSessionSplitter
{
    public static bool StartsSession(AssistantLogEvent? logEvent)
    {
        return logEvent is AssistantStartEvent or KwsEvent;
    }

    public static bool EndsSession(AssistantLogEvent? logEvent, bool responseSeen)
    {
        return logEvent is AssistantEndEvent
            || (responseSeen && logEvent is CancelEvent);
    }

    public static bool ShouldEndBefore(
        AssistantLogEvent? logEvent,
        bool responseSeen)
    {
        return responseSeen && StartsSession(logEvent);
    }

    public static bool ShouldEndAfter(
        AssistantLogEvent? logEvent,
        bool responseSeen,
        TimeSpan elapsedSinceAnswer)
    {
        if (EndsSession(logEvent, responseSeen))
        {
            return true;
        }

        return logEvent is ConnectIdEvent
            && responseSeen
            && elapsedSinceAnswer > TimeSpan.FromSeconds(2.5);
    }
}
