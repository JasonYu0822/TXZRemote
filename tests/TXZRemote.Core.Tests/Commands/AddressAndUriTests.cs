using TXZRemote.Core.Commands;
using Xunit;

namespace TXZRemote.Core.Tests.Commands;

public sealed class AddressAndUriTests
{
    [Fact]
    public void NormalizesIpv4PastedEndpointsInvalidPortsAndIpv6()
    {
        Assert.Equal(
            "192.168.41.131:42455",
            AdbEndpoint.MakeAddress("192.168.41.131", "42455"));
        Assert.Equal(
            "192.168.41.131:42455",
            AdbEndpoint.MakeAddress("192.168.41.131:42455", "42455"));
        Assert.Null(AdbEndpoint.MakeAddress("192.168.41.131", "0"));
        Assert.Null(AdbEndpoint.MakeAddress("192.168.41.131", "65536"));
        Assert.Null(AdbEndpoint.MakeAddress("192.168.41.131", "abc"));
        Assert.Equal(
            "[fe80::1]:42455",
            AdbEndpoint.MakeAddress("fe80::1", "42455"));

        Assert.Equal(
            new ParsedEndpoint("192.168.41.131", 42455),
            AdbEndpoint.Parse("192.168.41.131:42455"));
        Assert.Equal(
            new ParsedEndpoint("fe80::1", 42455),
            AdbEndpoint.Parse("[fe80::1]:42455"));
        Assert.Equal("192.168.41.131", AdbEndpoint.HostPart("192.168.41.131:42455"));
        Assert.True(AdbCommandBuilder.AdbOutputIndicatesFailure(
            "ERROR: failed to connect"));
        Assert.False(AdbCommandBuilder.AdbOutputIndicatesFailure("all good"));
    }

    [Fact]
    public void ComposesDataUrisWithoutDuplicatingQuerySeparators()
    {
        const string baseUri = "txznet://com.txznet.txz/comm.asr.startWithRawText";
        Assert.Equal(
            $"{baseUri}?打开空调",
            AdbCommandBuilder.MakeDataUri(baseUri, "打开空调", false));
        Assert.Equal(
            "txznet://host/path?a=1&打开空调",
            AdbCommandBuilder.MakeDataUri("txznet://host/path?a=1", "打开空调", false));
        Assert.Equal(
            "txznet://host/path?打开空调",
            AdbCommandBuilder.MakeDataUri("txznet://host/path?", "打开空调", false));
        Assert.Equal(
            "txznet://host/path?打开空调#frag",
            AdbCommandBuilder.MakeDataUri("txznet://host/path#frag", "打开空调", false));
        Assert.Equal(
            "txznet://host/path?a=1&打开空调#frag",
            AdbCommandBuilder.MakeDataUri(
                "txznet://host/path?a=1#frag",
                "打开空调",
                false));
        Assert.Equal(
            "%E6%89%93%E5%BC%80%E7%A9%BA%E8%B0%83",
            AdbCommandBuilder.PercentEncode("打开空调"));
    }
}
