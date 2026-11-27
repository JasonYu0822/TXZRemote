namespace TXZRemote.Core.Domain;

public enum NavigationGroup
{
    Debug,
    Device,
    Tools
}

public enum SectionId
{
    Broadcast,
    VirtualMic,
    Mirror,
    Pairing,
    Location,
    Tools,
    Applications,
    Files,
    Command,
    Logs
}

public sealed record NavigationItem(
    SectionId Id,
    string Label,
    NavigationGroup Group,
    string Summary);
