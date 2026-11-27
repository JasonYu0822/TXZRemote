using TXZRemote.Infrastructure.Pairing;
using TXZRemote.Infrastructure.Tests;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Pairing;

public sealed class PairingServiceTests
{
    [Fact]
    public void StartQrPairingBuildsExactPayloadAndWaits()
    {
        var fake = new FakeAdbRunner();
        var service = new PairingService(
            fake,
            new PairingOptions
            {
                ServiceNameFactory = () => "abcDEF1234",
                PasswordFactory = () => "0123456789"
            });

        var request = Assert.IsType<QrPairingRequest>(service.StartQrPairing());

        Assert.Equal("abcDEF1234", request.Payload.ServiceName);
        Assert.Equal("0123456789", request.Payload.Password);
        Assert.Equal(
            "WIFI:T:ADB;S:abcDEF1234;P:0123456789;;",
            request.Payload.StringValue);
        Assert.Equal(QrPairingPhase.Waiting, service.QrState.Phase);
        Assert.True(service.Snapshot().QrRunning);
        Assert.Same(request.Payload, service.QrPayload);
    }

    [Fact]
    public void DefaultQrPayloadUsesExpectedLengthsAndAlphabets()
    {
        var service = new PairingService(new FakeAdbRunner());

        var request = Assert.IsType<QrPairingRequest>(service.StartQrPairing());

        Assert.Matches("^[A-Za-z0-9]{10}$", request.Payload.ServiceName);
        Assert.Matches("^[0-9]{10}$", request.Payload.Password);
        Assert.Equal(
            $"WIFI:T:ADB;S:{request.Payload.ServiceName};P:{request.Payload.Password};;",
            request.Payload.StringValue);
    }

    [Fact]
    public async Task FindMdnsFiltersInstanceTypeAndMatchingIp()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => FakeAdbRunner.Success(
                "wrong-instance\t_adb-tls-connect._tcp\t192.168.1.99:4444\n" +
                "wanted-instance\t_adb-tls-connect._tcp\t192.168.1.10:5555\n")
        };
        var service = new PairingService(
            fake,
            new PairingOptions
            {
                ServiceNameFactory = () => "pair-device",
                PasswordFactory = () => "0123456789"
            });

        Assert.Equal(
            "192.168.1.10:5555",
            await service.FindMdnsServiceAsync(
                null,
                "_adb-tls-connect._tcp",
                "192.168.1.10"));
        Assert.Equal(
            "192.168.1.10:5555",
            await service.FindMdnsServiceAsync(
                "wanted-instance",
                "_adb-tls-connect._tcp",
                null));
    }

    [Fact]
    public async Task RunsQrPairingAndOnlyConnectsToSameIp()
    {
        var mdnsCalls = 0;
        var fake = new FakeAdbRunner
        {
            Handler = args =>
            {
                if (args[0] == "mdns")
                {
                    mdnsCalls += 1;
                    return mdnsCalls == 1
                        ? FakeAdbRunner.Success(
                            "pair-device\t_adb-tls-pairing._tcp\t192.168.1.10:41000\n")
                        : FakeAdbRunner.Success(
                            "other-device\t_adb-tls-connect._tcp\t192.168.1.11:5555\n" +
                            "pair-device\t_adb-tls-connect._tcp\t192.168.1.10:5555\n");
                }

                return args[0] switch
                {
                    "pair" => FakeAdbRunner.Success("Successfully paired"),
                    "connect" => FakeAdbRunner.Success("connected to 192.168.1.10:5555"),
                    _ => FakeAdbRunner.Success(string.Empty)
                };
            }
        };
        var service = new PairingService(
            fake,
            new PairingOptions
            {
                ServiceNameFactory = () => "pair-device",
                PasswordFactory = () => "0123456789"
            });
        var refreshCount = 0;
        service.RefreshRequested += () => refreshCount += 1;
        var request = Assert.IsType<QrPairingRequest>(service.StartQrPairing());

        await service.RunQrPairingAsync(request);

        Assert.Equal(QrPairingPhase.Connected, service.QrState.Phase);
        Assert.Equal("192.168.1.10", service.ConnectHost);
        Assert.Equal("5555", service.ConnectPort);
        Assert.Equal(1, refreshCount);
        Assert.Equal(
            new[] { "mdns", "services" },
            fake.Calls[0].Args);
        Assert.Equal(
            new[] { "pair", "192.168.1.10:41000", request.Payload.Password },
            fake.Calls[1].Args);
        Assert.Equal(
            new[] { "mdns", "services" },
            fake.Calls[2].Args);
        Assert.Equal(
            new[] { "connect", "192.168.1.10:5555" },
            fake.Calls[3].Args);
    }

    [Fact]
    public async Task QrPairFailureStopsBeforeConnect()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => args[0] == "mdns"
                ? FakeAdbRunner.Success(
                    "pair-device\t_adb-tls-pairing._tcp\t192.168.1.10:41000\n")
                : FakeAdbRunner.Failure("pair rejected")
        };
        var service = new PairingService(
            fake,
            new PairingOptions
            {
                ServiceNameFactory = () => "pair-device",
                PasswordFactory = () => "0123456789"
            });
        var request = Assert.IsType<QrPairingRequest>(service.StartQrPairing());

        await service.RunQrPairingAsync(request);

        Assert.Equal(QrPairingPhase.Failed, service.QrState.Phase);
        Assert.Contains("配对未完成", service.QrState.Message ?? string.Empty);
        Assert.DoesNotContain(
            "connect",
            fake.Calls.Select(call => call.Args[0]));
    }

    [Fact]
    public async Task CancelInvalidatesOldQrGeneration()
    {
        var fake = new FakeAdbRunner();
        var service = new PairingService(fake);
        var request = Assert.IsType<QrPairingRequest>(service.StartQrPairing());

        service.CancelQrPairing();
        await service.RunQrPairingAsync(request);

        Assert.Equal(QrPairingPhase.Idle, service.QrState.Phase);
        Assert.Empty(fake.Calls);
        Assert.Null(service.QrPayload);
    }

    [Fact]
    public async Task ManualPairAndConnectUseArgumentsAndRememberEndpoint()
    {
        var fake = new FakeAdbRunner
        {
            Handler = args => args[0] switch
            {
                "pair" => FakeAdbRunner.Success("Successfully paired"),
                "connect" => FakeAdbRunner.Success("already connected"),
                _ => FakeAdbRunner.Success(string.Empty)
            }
        };
        var service = new PairingService(fake);
        service.SetField(PairingField.PairHost, "192.168.1.20");
        service.SetField(PairingField.PairPort, "41000");
        service.SetField(PairingField.PairCode, "123456");
        service.SetField(PairingField.ConnectPort, "5555");

        var pair = await service.PairAsync();
        var connect = await service.ConnectAsync();

        Assert.True(pair.Succeeded);
        Assert.Equal("192.168.1.20", service.ConnectHost);
        Assert.True(connect.Succeeded);
        Assert.Equal("5555", service.ConnectPort);
        Assert.Equal(
            new[] { "pair", "192.168.1.20:41000", "123456" },
            fake.Calls[0].Args);
        Assert.Equal(
            new[] { "connect", "192.168.1.20:5555" },
            fake.Calls[1].Args);
    }
}
