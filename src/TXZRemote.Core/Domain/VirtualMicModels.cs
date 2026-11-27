namespace TXZRemote.Core.Domain;

public sealed record VirtualMicCapabilities(
    int SdkInt,
    string Release,
    bool ShellHasRouting,
    bool HasRemoteSubmix,
    bool TargetInstalled,
    int? TargetUid,
    int? ShellUid);

public sealed record VirtualMicRecord(int Session, string Device, string State);

public enum VirtualMicRoutingKind
{
    Unknown,
    NoRecord,
    Physical,
    Submix
}

public sealed record VirtualMicRoutingState(
    VirtualMicRoutingKind Kind,
    string? Device = null,
    bool Active = false);
