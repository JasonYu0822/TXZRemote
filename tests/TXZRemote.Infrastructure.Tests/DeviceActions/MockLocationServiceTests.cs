using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.DeviceActions;
using TXZRemote.Infrastructure.Tests;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.DeviceActions;

public sealed class MockLocationServiceTests
{
    [Fact]
    public async Task ApplyAddsProviderAndPersistsOriginalState()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args.Contains("getprop", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success("33\n");
                }

                if (args.Contains("is-location-enabled", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success("true\n");
                }

                if (args.Contains("appops", StringComparer.Ordinal) &&
                    args.Contains("get", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success(
                        "Uid mode: MOCK_LOCATION: allow\n");
                }

                return FakeAdbRunner.Success(string.Empty);
            }
        };
        var host = Host(fake);
        var place = Place();
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        MockLocationPlace? savedLastPlace = null;
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                SaveState = (states, lastPlace) =>
                {
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal);
                    savedLastPlace = lastPlace;
                }
            });

        await service.ApplyAsync(place, MockLocationProvider.Gps, 5);

        Assert.True(service.Active);
        Assert.False(service.CleanupPending);
        Assert.Equal(place, service.Snapshot().AppliedPlace);
        Assert.Equal(place, savedLastPlace);
        var state = Assert.Single(saved).Value;
        Assert.Equal<bool?>(true, state.LocationEnabledOriginally);
        Assert.Equal("allow", state.MockLocationAppOpsOriginally);
        Assert.False(state.ProviderRemoved is true);
        Assert.Equal(8, fake.Calls.Count);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "getprop",
                "ro.build.version.sdk"
            },
            fake.Calls[0].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "cmd",
                "location",
                "is-location-enabled"
            },
            fake.Calls[1].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "appops",
                "get",
                "2000",
                "android:mock_location"
            },
            fake.Calls[2].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "appops",
                "set",
                "2000",
                "android:mock_location",
                "allow"
            },
            fake.Calls[3].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "cmd",
                "location",
                "providers",
                "remove-test-provider",
                "gps"
            },
            fake.Calls[4].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "cmd",
                "location",
                "providers",
                "add-test-provider",
                "gps"
            },
            fake.Calls[5].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "cmd",
                "location",
                "providers",
                "set-test-provider-enabled",
                "gps",
                "true"
            },
            fake.Calls[6].Args);
        Assert.Equal(
            new[]
            {
                "-s",
                "serial-1",
                "shell",
                "cmd",
                "location",
                "providers",
                "set-test-provider-location",
                "gps",
                "--location",
                "22.5431000,114.0579000",
                "--accuracy",
                "5.0"
            },
            fake.Calls[7].Args);
        Assert.True(
            fake.Calls.Any(
                call => call.Args.Contains("remove-test-provider", StringComparer.Ordinal)));
        Assert.True(
            fake.Calls.Any(
                call => call.Args.Contains("add-test-provider", StringComparer.Ordinal)));
        Assert.True(
            fake.Calls.Any(
                call => call.Args.Contains(
                    "set-test-provider-location",
                    StringComparer.Ordinal)));
    }

    [Fact]
    public async Task ApplyFailureRetainsCleanupRecord()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args.Contains("getprop", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success("33\n");
                }

                if (args.Contains("is-location-enabled", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success("true\n");
                }

                if (args.Contains("appops", StringComparer.Ordinal) &&
                    args.Contains("get", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Success(
                        "Uid mode: MOCK_LOCATION: allow\n");
                }

                if (args.Contains("remove-test-provider", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Failure("remove failed");
                }

                if (args.Contains("add-test-provider", StringComparer.Ordinal))
                {
                    return FakeAdbRunner.Failure("add failed");
                }

                return FakeAdbRunner.Success(string.Empty);
            }
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });

        await service.ApplyAsync(Place(), MockLocationProvider.Gps, 5);

        Assert.Contains("位置模拟启动失败", service.Error ?? string.Empty);
        Assert.Single(saved);
        Assert.False(service.Snapshot().CleanupPending);
        Assert.True(service.Active);
    }

    [Fact]
    public async Task ProviderMissingIsTreatedAsCleaned()
    {
        var place = Place();
        var state = StoredState(place, locationEnabledOriginally: true, appOps: "allow");
        var fake = new FakeAdbRunner
        {
            Handler = args => args.Contains("remove-test-provider", StringComparer.Ordinal)
                ? FakeAdbRunner.Failure("Unknown provider: gps")
                : FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                },
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });

        await service.StopAsync();

        Assert.False(service.Active);
        Assert.False(service.CleanupPending);
        Assert.Empty(saved);
        Assert.Null(service.Error);
        Assert.True(
            fake.Calls.Any(
                call => call.Args.Contains("remove-test-provider", StringComparer.Ordinal)));
    }

    [Fact]
    public async Task CleanupFailureRetainsPendingRecord()
    {
        var place = Place();
        var state = StoredState(
            place,
            locationEnabledOriginally: false,
            appOps: "default");
        var fake = new FakeAdbRunner
        {
            Handler = args =>
                args.Contains("appops", StringComparer.Ordinal) &&
                args.Contains("set", StringComparer.Ordinal)
                    ? FakeAdbRunner.Failure("appops restore failed")
                    : FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                },
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });

        await service.StopAsync();

        Assert.True(service.CleanupPending);
        Assert.Contains("系统状态恢复失败", service.Snapshot().StatusNote ?? string.Empty);
        var pending = Assert.Single(saved).Value;
        Assert.True(pending.ProviderRemoved == true);
        Assert.Contains("AppOps", service.Error ?? string.Empty);
    }

    [Fact]
    public async Task StableKeyProtectsTargetSwitching()
    {
        var place = Place();
        var state = StoredState(place, true, "allow");
        var service = new MockLocationService(
            Host(new FakeAdbRunner()),
            new MockLocationServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                }
            });
        service.RestoreForTarget();

        Assert.Equal("device|Model", service.ProtectedStableKey);
        var sameIdentity = new AdbDevice(
            "other-channel",
            "device",
            "product",
            "Model",
            "device",
            "2");
        var otherIdentity = sameIdentity with
        {
            Serial = "other",
            Device = "other",
            Model = "Other"
        };

        Assert.False(service.BlocksTargetSwitch(sameIdentity));
        Assert.True(service.BlocksTargetSwitch(otherIdentity));
        Assert.Contains("尚未清理", service.TargetSwitchBlockingReason(otherIdentity) ?? string.Empty);
    }

    [Fact]
    public async Task CleanupTimeoutRetainsRecordWithoutWaiting()
    {
        var place = Place();
        var state = StoredState(place, true, "allow");
        var host = Host(new TimeoutAdbRunner());
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                CleanupTimeout = TimeSpan.FromMilliseconds(20),
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                },
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });

        await service.StopAsync();

        Assert.Contains("位置模拟停止失败", service.Error ?? string.Empty);
        Assert.True(service.Active);
        Assert.Equal(place, service.Snapshot().AppliedPlace);
        Assert.Empty(saved);
    }

    [Fact]
    public async Task TerminationCleanupRemovesPersistedRecord()
    {
        var place = Place();
        var state = StoredState(place, true, "allow");
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                },
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });

        await service.StopForTerminationAsync();

        Assert.Empty(saved);
        Assert.True(
            fake.Calls.Any(
                call => call.Args.Contains("remove-test-provider", StringComparer.Ordinal)));
    }

    [Fact]
    public async Task UpdateWritesNewProviderLocationAndKeepsOriginalState()
    {
        var place = Place();
        var state = StoredState(
            place,
            locationEnabledOriginally: false,
            appOps: "default");
        var fake = new FakeAdbRunner
        {
            Handler = _ => FakeAdbRunner.Success(string.Empty)
        };
        var host = Host(fake);
        var saved = new Dictionary<string, StoredMockLocationState>(
            StringComparer.Ordinal);
        var service = new MockLocationService(
            host,
            new MockLocationServiceOptions
            {
                InitialStates = new Dictionary<string, StoredMockLocationState>(
                    StringComparer.Ordinal)
                {
                    ["device|Model"] = state
                },
                SaveState = (states, _) =>
                    saved = states.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value,
                        StringComparer.Ordinal)
            });
        service.RestoreForTarget();
        var next = new MockLocationPlace(
            "广州",
            "广州市",
            new MockLocationCoordinate(23.1291, 113.2644));

        await service.UpdateAsync(next, 10);

        Assert.Equal(next, service.Snapshot().AppliedPlace);
        var updated = Assert.Single(saved).Value;
        Assert.Equal<bool?>(false, updated.LocationEnabledOriginally);
        Assert.Equal("default", updated.MockLocationAppOpsOriginally);
        Assert.Equal(next, updated.Place);
        Assert.True(
            fake.Calls.Single().Args.Contains(
                "set-test-provider-location",
                StringComparer.Ordinal));
    }

    private static DeviceActionTestHost Host(FakeAdbRunner fake)
    {
        var device = Device();
        return new DeviceActionTestHost(fake)
        {
            TargetSerial = device.Serial,
            TargetDevice = device,
            SelectedSerial = device.Serial,
            SelectedStableKey = "device|Model"
        };
    }

    private static DeviceActionTestHost Host(IAdbRunner runner)
    {
        var device = Device();
        return new DeviceActionTestHost(runner)
        {
            TargetSerial = device.Serial,
            TargetDevice = device,
            SelectedSerial = device.Serial,
            SelectedStableKey = "device|Model"
        };
    }

    private static AdbDevice Device()
    {
        return new AdbDevice(
            "serial-1",
            "device",
            "product",
            "Model",
            "device",
            "1");
    }

    private static MockLocationPlace Place()
    {
        return new MockLocationPlace(
            "深圳",
            "深圳市",
            new MockLocationCoordinate(22.5431, 114.0579));
    }

    private static StoredMockLocationState StoredState(
        MockLocationPlace place,
        bool locationEnabledOriginally,
        string appOps)
    {
        return new StoredMockLocationState(
            MockLocationProvider.Gps,
            place,
            5,
            "serial-1",
            locationEnabledOriginally,
            appOps,
            false,
            DateTimeOffset.UtcNow);
    }

    private sealed class TimeoutAdbRunner : IAdbRunner
    {
        public string? BinaryPath => "fake-adb";
        public string SourceName => "timeout fake";
        public string? OverrideProblem => null;

        public string Display(IReadOnlyList<string> args)
        {
            return string.Join(" ", args);
        }

        public Task<AdbResult> RunAsync(
            IReadOnlyList<string> args,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            return Task.FromException<AdbResult>(
                new TimeoutException("adb timeout"));
        }

        public Task<string?> ReadVersionAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<string?>("fake-adb");
        }
    }
}
