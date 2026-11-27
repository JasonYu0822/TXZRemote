using System.Buffers.Binary;
using TXZRemote.Core.Protocol;

namespace TXZRemote.Media.Interop;

public enum H264ByteStreamFormat
{
    Unknown,
    AnnexB,
    Avcc,
    AvcDecoderConfigurationRecord,
    RawNalUnit
}

public enum H264MftInputFormat
{
    AnnexB
}

public static class H264MftInputPolicy
{
    // Media Foundation's H.264 MFT consumes an elementary stream made of
    // Annex-B NAL units. scrcpy may deliver length-prefixed AVCC packets,
    // so AVCC is normalized before it reaches the MFT. This is intentionally
    // a policy, not an implicit fallback.
    public const H264MftInputFormat SelectedFormat =
        H264MftInputFormat.AnnexB;

    public static H264ByteStreamFormat SelectSourceFormat(
        ReadOnlySpan<byte> payload)
    {
        return H264Bitstream.DetectFormat(payload);
    }
}

public static class H264Bitstream
{
    public static H264ByteStreamFormat DetectFormat(
        ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return H264ByteStreamFormat.Unknown;
        }

        if (HasAnnexBStartCode(data))
        {
            return H264ByteStreamFormat.AnnexB;
        }

        if (TryParseAvcConfig(data, out _, out _))
        {
            return H264ByteStreamFormat.AvcDecoderConfigurationRecord;
        }

        if (TrySplitAvcc(data, out _))
        {
            return H264ByteStreamFormat.Avcc;
        }

        return H264ByteStreamFormat.RawNalUnit;
    }

    public static IReadOnlyList<byte[]> SplitNalUnits(
        ReadOnlySpan<byte> data)
    {
        var format = DetectFormat(data);
        return format switch
        {
            H264ByteStreamFormat.AnnexB =>
                ScrcpyProtocol.NalUnits(data).ToArray(),
            H264ByteStreamFormat.AvcDecoderConfigurationRecord =>
                SplitAvcConfig(data),
            H264ByteStreamFormat.Avcc =>
                SplitAvcc(data),
            H264ByteStreamFormat.RawNalUnit =>
                new[] { data.ToArray() },
            _ => Array.Empty<byte[]>()
        };
    }

    public static byte[] NormalizeToAnnexB(
        ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return Array.Empty<byte>();
        }

        var format = DetectFormat(data);
        if (format == H264ByteStreamFormat.AnnexB)
        {
            return data.ToArray();
        }

        var units = SplitNalUnits(data);
        if (units.Count == 0)
        {
            return data.ToArray();
        }

        return ToAnnexB(units);
    }

    public static byte[] BuildAnnexBConfig(
        ReadOnlySpan<byte> configPayload)
    {
        var avcUnits = ParseAvcConfigUnits(configPayload);
        if (avcUnits.Count > 0)
        {
            return ToAnnexB(avcUnits);
        }

        var units = SplitNalUnits(configPayload)
            .Where(unit => unit.Length > 0)
            .Where(unit => (unit[0] & 0x1f) is 7 or 8)
            .ToList();
        return units.Count == 0
            ? Array.Empty<byte>()
            : ToAnnexB(units);
    }

    public static bool HasParameterSets(
        ReadOnlySpan<byte> payload)
    {
        var avcUnits = ParseAvcConfigUnits(payload);
        if (avcUnits.Count > 0)
        {
            var hasAvcSps = false;
            var hasAvcPps = false;
            foreach (var unit in avcUnits)
            {
                if (unit.Length == 0)
                {
                    continue;
                }

                var type = unit[0] & 0x1f;
                hasAvcSps |= type == 7;
                hasAvcPps |= type == 8;
            }

            return hasAvcSps && hasAvcPps;
        }

        var units = SplitNalUnits(payload);
        var hasSps = false;
        var hasPps = false;
        foreach (var unit in units)
        {
            if (unit.Length == 0)
            {
                continue;
            }

            var type = unit[0] & 0x1f;
            hasSps |= type == 7;
            hasPps |= type == 8;
        }

        return hasSps && hasPps;
    }

    public static bool IsKeyFrame(ReadOnlySpan<byte> payload)
    {
        foreach (var unit in SplitNalUnits(payload))
        {
            if (unit.Length > 0 && (unit[0] & 0x1f) == 5)
            {
                return true;
            }
        }

        return false;
    }

    public static string Describe(ReadOnlySpan<byte> payload)
    {
        var format = DetectFormat(payload);
        return format switch
        {
            H264ByteStreamFormat.AnnexB => "annex-b",
            H264ByteStreamFormat.Avcc => "avcc",
            H264ByteStreamFormat.AvcDecoderConfigurationRecord =>
                "avcc-config",
            H264ByteStreamFormat.RawNalUnit => "raw-nal",
            _ => "empty"
        };
    }

    private static bool HasAnnexBStartCode(
        ReadOnlySpan<byte> data)
    {
        if (data.Length < 3)
        {
            return false;
        }

        if (data[0] == 0 && data[1] == 0 && data[2] == 1)
        {
            return true;
        }

        return data.Length >= 4 &&
               data[0] == 0 &&
               data[1] == 0 &&
               data[2] == 0 &&
               data[3] == 1;
    }

    private static bool TrySplitAvcc(
        ReadOnlySpan<byte> data,
        out IReadOnlyList<byte[]> units)
    {
        units = Array.Empty<byte[]>();
        if (data.Length < 4)
        {
            return false;
        }

        var result = new List<byte[]>();
        var offset = 0;
        while (offset < data.Length)
        {
            if (offset + 4 > data.Length)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(
                data.Slice(offset, 4));
            offset += 4;
            if (length == 0 ||
                length > (uint)(data.Length - offset))
            {
                return false;
            }

            result.Add(data.Slice(offset, (int)length).ToArray());
            offset += (int)length;
        }

        if (result.Count == 0)
        {
            return false;
        }

        units = result;
        return true;
    }

    private static IReadOnlyList<byte[]> SplitAvcc(
        ReadOnlySpan<byte> data)
    {
        return TrySplitAvcc(data, out var units)
            ? units
            : Array.Empty<byte[]>();
    }

    private static IReadOnlyList<byte[]> SplitAvcConfig(
        ReadOnlySpan<byte> data)
    {
        return TryParseAvcConfig(
            data,
            out var sps,
            out var pps)
            ? new[] { sps, pps }
            : Array.Empty<byte[]>();
    }

    private static IReadOnlyList<byte[]> ParseAvcConfigUnits(
        ReadOnlySpan<byte> data)
    {
        return TryParseAvcConfig(
            data,
            out var sps,
            out var pps)
            ? new[] { sps, pps }
            : Array.Empty<byte[]>();
    }

    private static bool TryParseAvcConfig(
        ReadOnlySpan<byte> data,
        out byte[] sps,
        out byte[] pps)
    {
        sps = Array.Empty<byte>();
        pps = Array.Empty<byte>();
        if (data.Length < 8 ||
            data[0] != 1 ||
            (data[5] & 0x1f) == 0)
        {
            return false;
        }

        var offset = 6;
        var spsCount = data[5] & 0x1f;
        var units = new List<byte[]>();
        for (var index = 0; index < spsCount; index++)
        {
            if (offset + 2 > data.Length)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(
                data.Slice(offset, 2));
            offset += 2;
            if (length < 4 || offset + length > data.Length)
            {
                return false;
            }

            units.Add(data.Slice(offset, length).ToArray());
            offset += length;
        }

        if (offset >= data.Length)
        {
            return false;
        }

        var ppsCount = data[offset++];
        for (var index = 0; index < ppsCount; index++)
        {
            if (offset + 2 > data.Length)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(
                data.Slice(offset, 2));
            offset += 2;
            if (length < 2 || offset + length > data.Length)
            {
                return false;
            }

            units.Add(data.Slice(offset, length).ToArray());
            offset += length;
        }

        if (units.Count < 2)
        {
            return false;
        }

        sps = units[0];
        pps = units[units.Count - 1];
        return true;
    }

    private static byte[] ToAnnexB(
        IReadOnlyList<byte[]> units)
    {
        var total = units.Sum(unit => 4 + unit.Length);
        var output = new byte[total];
        var offset = 0;
        foreach (var unit in units)
        {
            output[offset] = 0;
            output[offset + 1] = 0;
            output[offset + 2] = 0;
            output[offset + 3] = 1;
            offset += 4;
            unit.CopyTo(output, offset);
            offset += unit.Length;
        }

        return output;
    }
}
