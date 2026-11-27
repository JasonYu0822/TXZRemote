namespace TXZRemote.Core.Domain;

public enum LogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record LogEntry(
    string Id,
    DateTimeOffset Date,
    LogLevel Level,
    string Text,
    string? Detail);
