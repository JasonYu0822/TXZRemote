using TXZRemote.Core.Tts;
using Xunit;

namespace TXZRemote.Core.Tests.Tts;

public sealed class EdgeTokenTests
{
    [Fact]
    public void MatchesTheThreeLogicChecksVectors()
    {
        Assert.Equal(
            "52BC7A17B50DFEC9-28C4394775C8751CD2F6859C030C06DB1489ACAB3B3A7651831FC26895177ED6",
            EdgeToken.Value(0L));
        Assert.Equal(
            "2CD23A2CA0B2595A-F3C846C370E05F9CC83ACC5F995C5F5D87A4D0F14CE8936A0F902E64099E38A2",
            EdgeToken.Value(1_700_000_000L));
        Assert.Equal(
            "C4CCAE68AFC68D7B-D52D8B66E2ED15BD2476AC6D620EC16F20E3156DE3BE31CD3D4E4811DA7A2F64",
            EdgeToken.Value(1_762_800_000L));
    }

    [Fact]
    public void UsesFiveMinuteWindowsAndTheWindowsEpochOffset()
    {
        var zero = EdgeToken.SaltString(0);
        Assert.StartsWith("116444736000000000", zero);
        Assert.EndsWith(EdgeToken.TrustedClientToken, zero);
        Assert.Equal(zero, EdgeToken.SaltString(299));
        Assert.NotEqual(EdgeToken.SaltString(299), EdgeToken.SaltString(300));
        Assert.Equal(zero, EdgeToken.SaltString(0.9));
        Assert.Equal(EdgeToken.Value(0L), EdgeToken.Value(0.9));
    }

    [Fact]
    public void EmitsTheExpectedTokenShapeAndStableClientMetadata()
    {
        var token = EdgeToken.Value(0L);
        Assert.Equal("2-143.0.3650.75", EdgeToken.ClientVersion);
        Assert.Equal(81, token.Length);
        Assert.Equal('-', token[16]);
        Assert.All(token.Where((_, index) => index != 16), character =>
            Assert.True(char.IsAsciiHexDigit(character)));
    }
}
