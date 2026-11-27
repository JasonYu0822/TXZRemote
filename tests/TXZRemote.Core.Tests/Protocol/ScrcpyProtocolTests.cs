using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;
using Xunit;

namespace TXZRemote.Core.Tests.Protocol;

public sealed class ScrcpyProtocolTests
{
    [Fact]
    public void ParsesMediaAndSessionHeaders()
    {
        var media = ScrcpyProtocol.ParsePacketHeader(
            new byte[] { 0x20, 0, 0, 0, 0, 0, 0, 0x64, 0, 0, 0, 0x2a });
        Assert.NotNull(media);
        Assert.False(media.Value.IsSession);
        Assert.True(media.Value.IsKeyFrame);
        Assert.Equal(42u, media.Value.PayloadLength);

        var session = ScrcpyProtocol.ParsePacketHeader(
            new byte[] { 0x80, 0, 0, 0, 0, 0, 4, 0x38, 0, 0, 7, 0x80 });
        Assert.NotNull(session);
        Assert.True(session.Value.IsSession);
        Assert.Equal(1080u, session.Value.Width);
        Assert.Equal(1920u, session.Value.Height);
    }

    [Fact]
    public void ParsesConfigFlagPtsMaskAndRejectsInvalidHeaders()
    {
        var configAndKey = ScrcpyProtocol.ParsePacketHeader(
            new byte[] { 0x60, 0, 0, 0, 0, 0, 0, 0x7b, 0, 0, 0, 0x01 });
        Assert.NotNull(configAndKey);
        Assert.True(configAndKey.Value.IsConfig);
        Assert.True(configAndKey.Value.IsKeyFrame);
        Assert.Equal(0x7bL, configAndKey.Value.PresentationTime);

        Assert.Null(ScrcpyProtocol.ParsePacketHeader(new byte[11]));
        Assert.Null(ScrcpyProtocol.ParsePacketHeader(
            new byte[] { 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 }));
        Assert.Null(ScrcpyProtocol.ParsePacketHeader(
            new byte[] { 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
    }

    [Fact]
    public void SplitsAnnexBAndConvertsToAvccLengthPrefixes()
    {
        var units = ScrcpyProtocol.NalUnits(
            new byte[]
            {
                0, 0, 0, 1, 0x67, 1, 2,
                0, 0, 1, 0x68, 3, 4, 0
            });
        Assert.Equal(2, units.Count);
        Assert.Equal(new byte[] { 0x67, 1, 2 }, units[0]);
        Assert.Equal(new byte[] { 0x68, 3, 4 }, units[1]);

        Assert.Equal(
            new byte[]
            {
                0, 0, 0, 2, 0x65, 1,
                0, 0, 0, 3, 0x41, 2, 3
            },
            ScrcpyProtocol.LengthPrefixed(
                new[]
                {
                    new byte[] { 0x65, 1 },
                    new byte[] { 0x41, 2, 3 }
                }));

        var parameterSets = ScrcpyProtocol.H264ParameterSets(
            new byte[] { 0, 0, 0, 1, 0x67, 1, 0, 0, 1, 0x68, 2 });
        Assert.NotNull(parameterSets);
        Assert.Equal(new byte[] { 0x67, 1 }, parameterSets!.Sps);
        Assert.Equal(new byte[] { 0x68, 2 }, parameterSets.Pps);
    }

    [Fact]
    public void HandlesNalBoundaryCases()
    {
        Assert.Empty(ScrcpyProtocol.NalUnits(new byte[] { 0x67, 0, 0, 0 }));
        Assert.Empty(ScrcpyProtocol.LengthPrefixed(Array.Empty<byte[]>()));

        var units = ScrcpyProtocol.NalUnits(
            new byte[] { 0, 0, 0, 0, 0, 0, 1, 0x65, 0, 0 });
        Assert.Single(units);
        Assert.Equal(new byte[] { 0x65 }, units[0]);

        Assert.Null(ScrcpyProtocol.H264ParameterSets(
            new byte[] { 0, 0, 1, 0x67, 2, 3 }));
    }

    [Fact]
    public void BuildsTheServerCommandAndScidPaths()
    {
        Assert.Equal("5.0.1", ScrcpyProtocol.ServerVersion);
        Assert.Equal(0x68323634u, ScrcpyProtocol.H264CodecId);
        Assert.Equal("scrcpy_1234abcd", ScrcpyProtocol.SocketName(0x1234abcd));
        Assert.Equal(
            "/data/local/tmp/txz-scrcpy-1234abcd.jar",
            ScrcpyProtocol.RemoteJarPath(0x1234abcd));
        Assert.Equal(
            "/data/local/tmp/txz-scrcpy-1234abcd.pid",
            ScrcpyProtocol.RemotePidPath(0x1234abcd));

        var args = ScrcpyProtocol.ServerArguments(0x1234abcd, false);
        Assert.Equal(
            new[]
            {
                "scid=1234abcd",
                "log_level=warn",
                "tunnel_forward=true",
                "video=true",
                "audio=false",
                "control=false",
                "video_codec=h264",
                "max_size=1920",
                "max_fps=60",
                "video_bit_rate=8000000",
                "cleanup=true",
                "power_on=false",
                "clipboard_autosync=false"
            },
            args);
        Assert.Contains("control=true", ScrcpyProtocol.ServerArguments(1, true, 1280, 30, 4_000_000));
        Assert.Contains("max_size=240", ScrcpyProtocol.ServerArguments(1, false, 1));
        Assert.Equal(string.Join(" ", args), ScrcpyProtocol.ServerArgumentString(0x1234abcd, false));
    }

    [Fact]
    public void MatchesTouchScrollKeycodeTextAndBackVectors()
    {
        var touch = ScrcpyControlProtocol.TouchMessage(
            new TouchInput(
                TouchAction.Down,
                0xffff_ffff_ffff_ffffUL,
                100,
                200,
                1080,
                1920));
        Assert.Equal(32, touch.Length);
        Assert.Equal(2, touch[0]);
        Assert.Equal(
            "00FFFFFFFFFFFFFFFF00000064000000C8",
            Convert.ToHexString(touch.AsSpan(1, 17)));

        var scroll = ScrcpyControlProtocol.ScrollMessage(
            new ScrollInput(260, 1026, 1080, 1920, 0, -16));
        Assert.Equal(21, scroll.Length);
        Assert.Equal("00008000", Convert.ToHexString(scroll.AsSpan(13, 4)));

        Assert.Equal(
            "0001000000420000000500000041",
            Convert.ToHexString(
                ScrcpyControlProtocol.KeycodeMessage(
                    new KeycodeInput(KeyAction.Up, 66, 5, 0x41))));
        Assert.Equal(
            "0100000006E68993E5BC80",
            Convert.ToHexString(ScrcpyControlProtocol.TextMessage("打开")));
        Assert.Equal(new byte[] { 4, 1 }, ScrcpyControlProtocol.BackMessage(KeyAction.Up));
    }

    [Fact]
    public void ClampsControlFieldsAndTruncatesUtf8AtCodePointBoundaries()
    {
        var scroll = ScrcpyControlProtocol.ScrollMessage(
            new ScrollInput(0, 0, 1, 1, 16, -16));
        Assert.Equal("7FFF8000", Convert.ToHexString(scroll.AsSpan(13, 4)));

        var touch = ScrcpyControlProtocol.TouchMessage(
            new TouchInput(
                TouchAction.Move,
                1,
                double.PositiveInfinity,
                double.NegativeInfinity,
                0x1_0000,
                -1));
        Assert.Equal(int.MaxValue, ReadInt32BigEndian(touch, 10));
        Assert.Equal(int.MinValue, ReadInt32BigEndian(touch, 14));

        var exact = ScrcpyControlProtocol.TextMessage(new string('a', 300));
        Assert.Equal(300u, ReadUInt32BigEndian(exact, 1));
        Assert.Equal(305, exact.Length);

        var splitEmoji = ScrcpyControlProtocol.TextMessage(
            new string('a', 299) + "😀");
        Assert.Equal(299u, ReadUInt32BigEndian(splitEmoji, 1));
        Assert.Equal(new string('a', 299), DecodeText(splitEmoji));

        var partialEmoji = ScrcpyControlProtocol.TextMessage(
            new string('a', 298) + "😀");
        Assert.Equal(298u, ReadUInt32BigEndian(partialEmoji, 1));
        Assert.Equal(303, partialEmoji.Length);
    }

    [Fact]
    public void MapsGeometryAndWebKeyboardEvents()
    {
        var mapped = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(500, 300),
            new VideoSize(1000, 600),
            new VideoSize(1080, 1920));
        Assert.NotNull(mapped);
        Assert.Equal(540d, Math.Round(mapped.Value.X));
        Assert.Equal(960d, Math.Round(mapped.Value.Y));

        Assert.Null(
            ScrcpyGeometry.DevicePoint(
                new ScrcpyPoint(50, 300),
                new VideoSize(1000, 600),
                new VideoSize(1080, 1920)));

        var clamped = ScrcpyGeometry.DevicePoint(
            new ScrcpyPoint(1200, 700),
            new VideoSize(1000, 600),
            new VideoSize(1080, 1920),
            clampingToVideo: true);
        Assert.NotNull(clamped);
        Assert.Equal(new ScrcpyPoint(1079, 1919), clamped.Value);
        Assert.Null(ScrcpyGeometry.VideoRect(
            new VideoSize(0, 600),
            new VideoSize(1080, 1920)));

        Assert.Equal<int?>(4, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "Escape")));
        Assert.Equal<int?>(67, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "Backspace")));
        Assert.Equal<int?>(19, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "ArrowUp")));
        Assert.Equal<int?>(142, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "F12")));
        Assert.Equal<int?>(135, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(KeyCode: 116)));
        Assert.Null(ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "KeyA")));
        Assert.Equal<int?>(4, ScrcpyKeyboard.WebKeyboardToAndroidKeycode(
            new WebKeyboardInput(Code: "Escape", KeyCode: 116)));
        Assert.Equal<RemoteKeyId?>(
            RemoteKeyId.Home,
            ScrcpyKeyboard.WebKeyboardToRemoteKey(
                new WebKeyboardInput(Code: "Home")));
        Assert.Equal<RemoteKeyId?>(
            RemoteKeyId.MediaPlayPause,
            ScrcpyKeyboard.WebKeyboardToRemoteKey(
                new WebKeyboardInput(Code: "MediaPlayPause")));
        Assert.Null(ScrcpyKeyboard.WebKeyboardToRemoteKey(
            new WebKeyboardInput(Code: "KeyA")));
    }

    private static string DecodeText(byte[] message)
    {
        var length = (int)ReadUInt32BigEndian(message, 1);
        return System.Text.Encoding.UTF8.GetString(message, 5, length);
    }

    private static uint ReadUInt32BigEndian(byte[] data, int offset)
    {
        return ((uint)data[offset] << 24) |
               ((uint)data[offset + 1] << 16) |
               ((uint)data[offset + 2] << 8) |
               data[offset + 3];
    }

    private static int ReadInt32BigEndian(byte[] data, int offset)
    {
        return unchecked((int)ReadUInt32BigEndian(data, offset));
    }
}
