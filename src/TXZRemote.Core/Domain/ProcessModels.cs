namespace TXZRemote.Core.Domain;

public sealed record ProcessInfo(
    string User,
    string Pid,
    string ParentPid,
    string VirtualSize,
    string ResidentSize,
    string Name);

public sealed record VoiceHistoryEntry(
    string Text,
    int UseCount,
    DateTimeOffset LastUsed,
    bool IsFavorite);
