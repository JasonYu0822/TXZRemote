using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Settings;

public sealed record StoredMicMuteState(
    MicMuteMode Mode,
    string? PackageName,
    string? Serial,
    DateTimeOffset UpdatedAt);

public sealed record StoredMockLocationState(
    MockLocationProvider Provider,
    MockLocationPlace Place,
    double Accuracy,
    string? Serial,
    bool? LocationEnabledOriginally,
    string? MockLocationAppOpsOriginally,
    bool? ProviderRemoved,
    DateTimeOffset UpdatedAt);
