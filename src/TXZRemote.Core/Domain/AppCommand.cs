namespace TXZRemote.Core.Domain;

public enum AppCommandKind
{
    Navigate,
    Refresh,
    SendBroadcast,
    ConnectMirror,
    RunFreeCommand,
    OpenMonitor
}

public sealed record AppCommand(AppCommandKind Kind, SectionId? Section = null);
