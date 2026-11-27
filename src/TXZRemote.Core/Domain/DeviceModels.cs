namespace TXZRemote.Core.Domain;

public enum DeviceScreenState
{
    Unknown,
    Unlocked,
    Locked,
    ScreenOff
}

public sealed record AdbDevice(
    string Serial,
    string State,
    string? Product,
    string? Model,
    string? Device,
    string? TransportId);
