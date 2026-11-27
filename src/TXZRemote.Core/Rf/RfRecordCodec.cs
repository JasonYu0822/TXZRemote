using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TXZRemote.Core.Rf;

public sealed class RfRecordException : Exception
{
    public RfRecordException(string message)
        : base(message)
    {
    }
}

public sealed record RfRecordMetadata(
    int Version,
    long Crc,
    int RecordDataSize,
    int TotalSize,
    ulong RecordTime,
    bool HasRecordTime,
    int RecordType,
    int SampleRate,
    int SignalType,
    byte[] Result,
    int Uid,
    int? FilterNoiseType);

public sealed record RfRecord(
    string SourceName,
    RfRecordMetadata Metadata,
    byte[] Payload);

public sealed record RfDecodedRecord(
    RfRecord Record,
    byte[] Pcm,
    byte[] Wav);

public static class RfRecordCodec
{
    public const int HeaderLength = 30;
    public const string DefaultUserKey = "AHzVgmaqV";
    public const int RF_HEADER_LENGTH = HeaderLength;
    public const string RF_DEFAULT_USER_KEY = DefaultUserKey;

    private const string InvalidMetadataMessage = "RF 元数据不是有效的 protobuf 数据";

    public static string RecordTypeText(int recordType)
    {
        return recordType switch
        {
            1 => "WAKEUP_KW",
            2 => "WAKEUP_CMD",
            3 => "CLICK",
            4 => "TRIGGER_KW",
            5 => "ASR",
            6 => "TIME",
            _ => "未知"
        };
    }

    public static string SignalTypeText(int signalType)
    {
        return signalType switch
        {
            0 => "ZERO",
            1 => "REFER",
            2 => "AEC",
            3 => "INNER",
            5 => "RAW",
            _ => "未知"
        };
    }

    public static RfRecord Parse(ReadOnlySpan<byte> data, string sourceName = "")
    {
        if (data.Length < HeaderLength)
        {
            throw new RfRecordException("RF 文件不完整，长度不足 30 字节");
        }

        if (data[0] != 0x52 || data[1] != 0x46)
        {
            throw new RfRecordException("文件头缺少 RF 标记，无法识别录音");
        }

        var version = BinaryPrimitives.ReadInt32BigEndian(data[2..6]);
        var crc = BinaryPrimitives.ReadInt64BigEndian(data[6..14]);
        var recordDataSizeValue = BinaryPrimitives.ReadUInt32BigEndian(data[22..26]);
        var totalSizeValue = BinaryPrimitives.ReadUInt32BigEndian(data[26..30]);
        if (recordDataSizeValue > int.MaxValue || totalSizeValue > int.MaxValue)
        {
            throw new RfRecordException("RF 文件头中的长度字段无效");
        }

        var recordDataSize = (int)recordDataSizeValue;
        var totalSize = (int)totalSizeValue;
        var payloadStart = HeaderLength + (long)recordDataSize;
        if (payloadStart > data.Length || totalSize < payloadStart)
        {
            throw new RfRecordException("RF 文件头中的长度字段无效");
        }

        var recordData = data.Slice(HeaderLength, recordDataSize);
        var metadata = ParseMetadata(
            recordData,
            version,
            crc,
            recordDataSize,
            totalSize
        );

        var declaredLength = totalSize - payloadStart;
        var availableLength = data.Length - payloadStart;
        var payloadLength = (int)Math.Min(declaredLength, availableLength);
        var payload = data
            .Slice((int)payloadStart, payloadLength)
            .ToArray();

        return new RfRecord(sourceName, metadata, payload);
    }

    public static string RfMd5Hex(string value)
    {
        var digest = MD5.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    public static byte[] DesCbcDecryptPkcs7(
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> iv)
    {
        if (ciphertext.Length == 0 || ciphertext.Length % 8 != 0)
        {
            throw new RfRecordException("RF 音频数据长度不是 DES 块大小的整数倍");
        }

        if (key.Length != 8 || iv.Length != 8)
        {
            throw new RfRecordException("RF 音频解密参数无效");
        }

        return DesCbc.DecryptPkcs7(ciphertext, key, iv);
    }

    public static byte[] Decrypt(
        RfRecord record,
        string userKey = DefaultUserKey)
    {
        var keyMaterial = string.Concat(
            record.Metadata.Uid.ToString(CultureInfo.InvariantCulture),
            record.Metadata.Crc.ToString(CultureInfo.InvariantCulture),
            userKey
        );
        var key = Encoding.ASCII.GetBytes(RfMd5Hex(keyMaterial)[..8]);
        var iv = Encoding.ASCII.GetBytes("12345678");
        return DesCbcDecryptPkcs7(record.Payload, key, iv);
    }

    public static byte[] WavData(ReadOnlySpan<byte> pcm, int sampleRate)
    {
        var rate = Math.Max(1, sampleRate);
        const int channels = 1;
        const int bitsPerSample = 16;
        const int blockAlign = channels * bitsPerSample / 8;
        var byteRate = rate * blockAlign;

        var output = new byte[44 + pcm.Length];
        var span = output.AsSpan();
        Encoding.ASCII.GetBytes("RIFF").AsSpan().CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], (uint)(36 + pcm.Length));
        Encoding.ASCII.GetBytes("WAVE").AsSpan().CopyTo(span[8..12]);
        Encoding.ASCII.GetBytes("fmt ").AsSpan().CopyTo(span[12..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..22], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..24], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..28], (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..32], (uint)byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..34], (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..36], (ushort)bitsPerSample);
        Encoding.ASCII.GetBytes("data").AsSpan().CopyTo(span[36..40]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..44], (uint)pcm.Length);
        pcm.CopyTo(span[44..]);
        return output;
    }

    public static RfDecodedRecord Decode(
        ReadOnlySpan<byte> data,
        string userKey = DefaultUserKey,
        string sourceName = "")
    {
        var record = Parse(data, sourceName);
        var pcm = Decrypt(record, userKey);
        return new RfDecodedRecord(
            record,
            pcm,
            WavData(pcm, record.Metadata.SampleRate)
        );
    }

    public static string RecordTimeText(RfRecordMetadata metadata)
    {
        if (!metadata.HasRecordTime || metadata.RecordTime == 0)
        {
            return "未记录";
        }

        var milliseconds = metadata.RecordTime / 1_000UL;
        if (milliseconds > long.MaxValue)
        {
            return "未记录";
        }

        return DateTimeOffset
            .FromUnixTimeMilliseconds((long)milliseconds)
            .ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    private static RfRecordMetadata ParseMetadata(
        ReadOnlySpan<byte> data,
        int version,
        long crc,
        int recordDataSize,
        int totalSize)
    {
        ulong recordTime = 0;
        var hasRecordTime = false;
        var recordType = 0;
        var sampleRate = 16_000;
        var signalType = 0;
        var result = Array.Empty<byte>();
        var uid = 0;
        int? filterNoiseType = null;
        var cursor = 0;

        while (cursor < data.Length)
        {
            if (!TryReadVarint(data, ref cursor, out var tag))
            {
                throw new RfRecordException(InvalidMetadataMessage);
            }

            var fieldBig = tag >> 3;
            if (fieldBig > int.MaxValue)
            {
                throw new RfRecordException(InvalidMetadataMessage);
            }

            var field = (int)fieldBig;
            var wireType = (int)(tag & 0x07);
            switch (wireType)
            {
                case 0:
                {
                    if (!TryReadVarint(data, ref cursor, out var value))
                    {
                        throw new RfRecordException(InvalidMetadataMessage);
                    }

                    switch (field)
                    {
                        case 1:
                            recordTime = value;
                            hasRecordTime = true;
                            break;
                        case 3:
                            recordType = unchecked((int)value);
                            break;
                        case 4:
                            sampleRate = unchecked((int)value);
                            break;
                        case 5:
                            signalType = unchecked((int)value);
                            break;
                        case 7:
                            uid = unchecked((int)value);
                            break;
                        case 8:
                            filterNoiseType = unchecked((int)value);
                            break;
                    }

                    break;
                }
                case 2:
                {
                    if (!TryReadVarint(data, ref cursor, out var lengthValue)
                        || lengthValue > int.MaxValue
                        || lengthValue > (ulong)(data.Length - cursor))
                    {
                        throw new RfRecordException(InvalidMetadataMessage);
                    }

                    var length = (int)lengthValue;
                    if (field == 6)
                    {
                        result = data.Slice(cursor, length).ToArray();
                    }

                    cursor += length;
                    break;
                }
                case 1:
                    if (data.Length - cursor < 8)
                    {
                        throw new RfRecordException(InvalidMetadataMessage);
                    }

                    cursor += 8;
                    break;
                case 5:
                    if (data.Length - cursor < 4)
                    {
                        throw new RfRecordException(InvalidMetadataMessage);
                    }

                    cursor += 4;
                    break;
                default:
                    throw new RfRecordException(InvalidMetadataMessage);
            }
        }

        return new RfRecordMetadata(
            version,
            crc,
            recordDataSize,
            totalSize,
            recordTime,
            hasRecordTime,
            recordType,
            sampleRate,
            signalType,
            result,
            uid,
            filterNoiseType
        );
    }

    private static bool TryReadVarint(
        ReadOnlySpan<byte> data,
        ref int cursor,
        out ulong value)
    {
        value = 0;
        var shift = 0;
        while (cursor < data.Length && shift < 64)
        {
            var current = data[cursor];
            cursor += 1;
            value |= (ulong)(current & 0x7f) << shift;
            if ((current & 0x80) == 0)
            {
                return true;
            }

            shift += 7;
        }

        return false;
    }
}
