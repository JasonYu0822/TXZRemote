using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace TXZRemote.Core.Protocol;

public readonly record struct ScrcpyPacketHeader(
    bool IsSession,
    bool IsConfig,
    bool IsKeyFrame,
    long PresentationTime,
    uint PayloadLength,
    uint Width,
    uint Height);

public sealed record H264ParameterSetPair(byte[] Sps, byte[] Pps);

public static class ScrcpyProtocol
{
    public const string ServerVersion = "5.0.1";
    public const uint H264CodecId = 0x68323634;
    public const uint H264CodecID = H264CodecId;

    private const ulong PacketFlagConfig = 1UL << 62;
    private const ulong PacketFlagKeyFrame = 1UL << 61;
    private const ulong PacketPtsMask = PacketFlagKeyFrame - 1UL;

    public static string SocketName(int scid)
    {
        return $"scrcpy_{ScidHex(scid)}";
    }

    public static string RemoteJarPath(int scid)
    {
        return $"/data/local/tmp/txz-scrcpy-{ScidHex(scid)}.jar";
    }

    public static string RemotePidPath(int scid)
    {
        return $"/data/local/tmp/txz-scrcpy-{ScidHex(scid)}.pid";
    }

    public static string RemotePIDPath(int scid)
    {
        return RemotePidPath(scid);
    }

    public static int NewScid()
    {
        Span<byte> bytes = stackalloc byte[4];
        while (true)
        {
            RandomNumberGenerator.Fill(bytes);
            var scid = (int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes) & 0x7fff_ffffU);
            if (scid > 0)
            {
                return scid;
            }
        }
    }

    public static string[] ServerArguments(
        int scid,
        bool control,
        int maxSize = 1920,
        int maxFps = 60,
        int bitRate = 8_000_000)
    {
        var size = Math.Max(240, maxSize);
        var fps = Math.Max(1, maxFps);
        var rate = Math.Max(1, bitRate);
        return
        [
            $"scid={ScidHex(scid)}",
            "log_level=warn",
            "tunnel_forward=true",
            "video=true",
            "audio=false",
            $"control={(control ? "true" : "false")}",
            "video_codec=h264",
            $"max_size={size.ToString(CultureInfo.InvariantCulture)}",
            $"max_fps={fps.ToString(CultureInfo.InvariantCulture)}",
            $"video_bit_rate={rate.ToString(CultureInfo.InvariantCulture)}",
            "cleanup=true",
            "power_on=false",
            "clipboard_autosync=false"
        ];
    }

    public static string ServerArgumentString(
        int scid,
        bool control,
        int maxSize = 1920,
        int maxFps = 60,
        int bitRate = 8_000_000)
    {
        return string.Join(
            " ",
            ServerArguments(scid, control, maxSize, maxFps, bitRate));
    }

    public static ScrcpyPacketHeader? ParsePacketHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return null;
        }

        if ((data[0] & 0x80) != 0)
        {
            var width = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
            var height = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
            if (width == 0 || height == 0)
            {
                return null;
            }

            return new ScrcpyPacketHeader(
                IsSession: true,
                IsConfig: false,
                IsKeyFrame: false,
                PresentationTime: 0,
                PayloadLength: 0,
                Width: width,
                Height: height);
        }

        var flagsAndTime = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(0, 8));
        var payloadLength = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4));
        if (payloadLength == 0)
        {
            return null;
        }

        return new ScrcpyPacketHeader(
            IsSession: false,
            IsConfig: (flagsAndTime & PacketFlagConfig) != 0,
            IsKeyFrame: (flagsAndTime & PacketFlagKeyFrame) != 0,
            PresentationTime: (long)(flagsAndTime & PacketPtsMask),
            PayloadLength: payloadLength,
            Width: 0,
            Height: 0);
    }

    public static IReadOnlyList<byte[]> NalUnits(ReadOnlySpan<byte> data)
    {
        var units = new List<byte[]>();
        var cursor = 0;

        while (cursor < data.Length)
        {
            var codeLength = 0;
            while (cursor < data.Length &&
                   (codeLength = StartCodeLength(data, cursor)) == 0)
            {
                cursor++;
            }

            if (cursor >= data.Length)
            {
                break;
            }

            var start = cursor + codeLength;
            var next = start;
            while (next < data.Length && StartCodeLength(data, next) == 0)
            {
                next++;
            }

            var end = next;
            while (end > start && data[end - 1] == 0)
            {
                end--;
            }

            if (end > start)
            {
                units.Add(data.Slice(start, end - start).ToArray());
            }

            cursor = next;
        }

        return units;
    }

    public static byte[] LengthPrefixed(IEnumerable<byte[]> units)
    {
        var list = units.ToList();
        var total = list.Sum(unit => 4 + unit.Length);
        var output = new byte[total];
        var offset = 0;
        foreach (var unit in list)
        {
            BinaryPrimitives.WriteUInt32BigEndian(
                output.AsSpan(offset, 4),
                (uint)unit.Length);
            offset += 4;
            unit.CopyTo(output, offset);
            offset += unit.Length;
        }

        return output;
    }

    public static H264ParameterSetPair? H264ParameterSets(
        ReadOnlySpan<byte> payload)
    {
        byte[]? sps = null;
        byte[]? pps = null;
        foreach (var unit in NalUnits(payload))
        {
            if (unit.Length == 0)
            {
                continue;
            }

            var type = unit[0] & 0x1f;
            if (type == 7)
            {
                sps = unit;
            }
            else if (type == 8)
            {
                pps = unit;
            }
        }

        return sps is not null && pps is not null
            ? new H264ParameterSetPair(sps, pps)
            : null;
    }

    private static string ScidHex(int scid)
    {
        return unchecked((uint)scid).ToString("x8", CultureInfo.InvariantCulture);
    }

    private static int StartCodeLength(ReadOnlySpan<byte> data, int index)
    {
        if (index + 3 > data.Length)
        {
            return 0;
        }

        if (index + 4 <= data.Length &&
            data[index] == 0 &&
            data[index + 1] == 0 &&
            data[index + 2] == 0 &&
            data[index + 3] == 1)
        {
            return 4;
        }

        if (data[index] == 0 &&
            data[index + 1] == 0 &&
            data[index + 2] == 1)
        {
            return 3;
        }

        return 0;
    }
}
