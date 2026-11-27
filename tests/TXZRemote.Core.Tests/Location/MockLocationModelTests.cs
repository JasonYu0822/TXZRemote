using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using Xunit;

namespace TXZRemote.Core.Tests.Location;

public sealed class MockLocationModelTests
{
    private static readonly MockLocationCoordinate Coordinate =
        new(31.2304, 121.4737);

    [Fact]
    public void ValidatesAndFormatsCoordinatesAndAccuracy()
    {
        Assert.True(MockLocationModel.IsValidCoordinate(Coordinate));
        Assert.False(MockLocationModel.IsValidCoordinate(new(91, 0)));
        Assert.False(MockLocationModel.IsValidCoordinate(new(double.NaN, 0)));
        Assert.Equal("31.2304000,121.4737000", MockLocationModel.FormatCoordinate(Coordinate));
        Assert.Equal("5.0", MockLocationModel.FormatAccuracy(5));
        Assert.True(MockLocationModel.IsValidAccuracy(1));
        Assert.False(MockLocationModel.IsValidAccuracy(1_001));
        Assert.Equal("融合定位", MockLocationModel.ProviderTitle(MockLocationProvider.Fused));
        Assert.Equal(
            "部分应用只监听 fused location",
            MockLocationModel.ProviderDetail(MockLocationProvider.Fused)
        );
        Assert.Equal(
            "地图选点|31.2304000,121.4737000",
            MockLocationModel.PlaceId(
                MockLocationModel.MakePlace("地图选点", "地址", Coordinate)
            )
        );
    }

    [Fact]
    public void KeepsMapKitAndWgs84Identical()
    {
        var mapKit = MockLocationModel.MapKitToWgs84(Coordinate);
        var wgs84 = MockLocationModel.Wgs84ToMapKit(Coordinate);

        Assert.Equal(Coordinate, mapKit);
        Assert.Equal(Coordinate, wgs84);
    }

    [Fact]
    public void BuildsTestProviderAndAppOpsCommandsAsArrays()
    {
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "cmd", "location", "is-location-enabled" },
            MockLocationModel.IsLocationEnabledArgs("S")
        );
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "cmd", "location", "set-location-enabled", "true" },
            MockLocationModel.SetLocationEnabledArgs("S", true)
        );
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "appops", "get", "2000", "android:mock_location" },
            MockLocationModel.AppOpsGetArgs("S")
        );
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "appops", "set", "2000", "android:mock_location", "allow" },
            MockLocationModel.AppOpsSetArgs("S", "allow")
        );
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "cmd", "location", "providers", "add-test-provider", "gps" },
            MockLocationModel.AddTestProviderArgs("S", MockLocationProvider.Gps)
        );
        Assert.Equal<string>(
            new[]
            {
                "-s", "S", "shell", "cmd", "location", "providers",
                "set-test-provider-enabled", "gps", "true"
            },
            MockLocationModel.SetProviderEnabledArgs("S", MockLocationProvider.Gps, true)
        );
        Assert.Equal<string>(
            new[]
            {
                "-s", "S", "shell", "cmd", "location", "providers",
                "set-test-provider-location", "gps", "--location",
                "31.2304000,121.4737000", "--accuracy", "5.0"
            },
            MockLocationModel.SetProviderLocationArgs("S", MockLocationProvider.Gps, Coordinate, 5)
        );
        Assert.Equal<string>(
            new[] { "-s", "S", "shell", "cmd", "location", "providers", "remove-test-provider", "fused" },
            MockLocationModel.RemoveTestProviderArgs("S", MockLocationProvider.Fused)
        );

        Assert.Empty(MockLocationModel.IsLocationEnabledArgs(" "));
        Assert.Empty(MockLocationModel.AppOpsSetArgs("S", "allow extra"));
        Assert.Empty(
            MockLocationModel.SetProviderLocationArgs(
                "S",
                MockLocationProvider.Gps,
                new(91, 0),
                5
            )
        );
        Assert.Empty(
            MockLocationModel.SetProviderLocationArgs(
                "S",
                MockLocationProvider.Gps,
                Coordinate,
                1_001
            )
        );
    }

    [Fact]
    public void ParsesSwitchesAppOpsProviderErrorsAndSdk()
    {
        Assert.True(MockLocationModel.ParseLocationEnabled("true\n"));
        Assert.False(MockLocationModel.ParseLocationEnabled("false\n"));
        Assert.Null(MockLocationModel.ParseLocationEnabled("unknown\n"));
        Assert.Equal(
            "allow",
            MockLocationModel.ParseMockLocationAppOpsMode(
                "Uid mode: MOCK_LOCATION: allow\n"
            )
        );
        Assert.Null(MockLocationModel.ParseMockLocationAppOpsMode("No operations."));
        Assert.True(
            MockLocationModel.OutputIndicatesMissingProvider(
                "java.lang.IllegalArgumentException: Unknown provider: gps"
            )
        );
        Assert.False(
            MockLocationModel.OutputIndicatesMissingProvider(
                "java.lang.SecurityException: uid 2000 does not have MOCK_LOCATION permission"
            )
        );
        Assert.True(MockLocationModel.AndroidVersionSupportsTestProvider("31"));
        Assert.False(MockLocationModel.AndroidVersionSupportsTestProvider("30"));
        Assert.True(MockLocationModel.AndroidVersionSupportsTestProvider("unknown"));
    }

    [Fact]
    public void BlocksDifferentDevicesWhileActiveOrPending()
    {
        Assert.True(
            MockLocationModel.BlocksTargetSwitch(
                new(
                    Active: true,
                    CleanupPending: false,
                    ProtectedStableKey: null,
                    CurrentSerial: "A",
                    RequestedSerial: "B",
                    RequestedStableKey: null
                )
            )
        );
        Assert.False(
            MockLocationModel.BlocksTargetSwitch(
                new(
                    Active: false,
                    CleanupPending: true,
                    ProtectedStableKey: null,
                    CurrentSerial: "A",
                    RequestedSerial: "A",
                    RequestedStableKey: null
                )
            )
        );
        Assert.True(
            MockLocationModel.BlocksTargetSwitch(
                new(
                    Active: false,
                    CleanupPending: false,
                    ProtectedStableKey: "device|model",
                    CurrentSerial: "A",
                    RequestedSerial: "B",
                    RequestedStableKey: "other|model"
                )
            )
        );
        Assert.False(
            MockLocationModel.BlocksTargetSwitch(
                new(
                    Active: false,
                    CleanupPending: false,
                    ProtectedStableKey: "device|model",
                    CurrentSerial: "A",
                    RequestedSerial: "B",
                    RequestedStableKey: "device|model"
                )
            )
        );
    }

    [Fact]
    public void SelectsProtectedStableKeyInPriorityOrder()
    {
        Assert.Equal(
            "applied|model",
            MockLocationModel.ProtectedStableKey(
                new(
                    Active: false,
                    CleanupPending: false,
                    SelectedStableKey: "selected|model",
                    AppliedStableKey: "applied|model",
                    StoredStableKeys: new[] { "applied|model", "selected|model" }
                )
            )
        );
        Assert.Equal(
            "selected|model",
            MockLocationModel.ProtectedStableKey(
                new(
                    Active: true,
                    CleanupPending: false,
                    SelectedStableKey: "selected|model",
                    AppliedStableKey: null,
                    StoredStableKeys: new[] { "selected|model" }
                )
            )
        );
        Assert.Null(
            MockLocationModel.ProtectedStableKey(
                new(
                    Active: false,
                    CleanupPending: false,
                    SelectedStableKey: "selected|model",
                    AppliedStableKey: null,
                    StoredStableKeys: Array.Empty<string>()
                )
            )
        );
        Assert.Equal(
            "only|model",
            MockLocationModel.ProtectedStableKey(
                new(
                    Active: false,
                    CleanupPending: false,
                    SelectedStableKey: "other|model",
                    AppliedStableKey: null,
                    StoredStableKeys: new[] { "only|model" }
                )
            )
        );
    }

    [Fact]
    public void InvalidatesStaleReverseGeocodeGenerations()
    {
        var lookup = new MockLocationAddressLookupState();
        var first = lookup.Begin();
        Assert.True(lookup.Resolving);
        lookup.Cancel();
        Assert.False(lookup.Finish(first));
        Assert.False(lookup.Resolving);

        var stale = lookup.Begin();
        var current = lookup.Begin();
        Assert.False(lookup.Finish(stale));
        Assert.True(lookup.Resolving);
        Assert.True(lookup.Finish(current));
        Assert.False(lookup.Resolving);
    }
}
