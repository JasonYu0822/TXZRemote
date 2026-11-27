using System.Buffers.Binary;
using System.Text;
using TXZRemote.Core.Rf;
using Xunit;

namespace TXZRemote.Core.Tests.Rf;

public sealed class RfRecordCodecTests
{
    [Fact]
    public void ParsesLogicChecksHeaderAndProtobufFields()
    {
        var record = RfRecordCodec.Parse(BuildRf(new byte[] { 1, 2, 3, 4 }));

        Assert.Equal(1, record.Metadata.Version);
        Assert.Equal(5, record.Metadata.RecordType);
        Assert.Equal("ASR", RfRecordCodec.RecordTypeText(record.Metadata.RecordType));
        Assert.Equal(16_000, record.Metadata.SampleRate);
        Assert.Equal(42, record.Metadata.Uid);
        Assert.Equal("打开空调", Encoding.UTF8.GetString(record.Metadata.Result));
        Assert.Equal<byte>(new byte[] { 1, 2, 3, 4 }, record.Payload);
        Assert.True(record.Metadata.HasRecordTime);
        Assert.Equal(1_700_000_000_000UL, record.Metadata.RecordTime);
    }

    [Fact]
    public void DecryptsDesCbcPkcs7LogicChecksVector()
    {
        var source = RfRecordCodec.Parse(BuildRf(new byte[] { 1, 2, 3, 4 }));
        var encrypted = source with
        {
            Payload = new byte[] { 0xe7, 0xdb, 0x49, 0x80, 0xa4, 0x1c, 0x88, 0x82 }
        };

        Assert.Equal<byte>(new byte[] { 1, 2, 3, 4 }, RfRecordCodec.Decrypt(encrypted));
    }

    [Fact]
    public void BuildsSixteenBitMonoWavAndDecodesInOneCall()
    {
        var wav = RfRecordCodec.WavData(new byte[] { 1, 2, 3, 4 }, 16_000);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal((uint)16_000, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24, 4)));
        Assert.Equal((uint)4, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40, 4)));

        var source = RfRecordCodec.Parse(BuildRf(new byte[] { 1, 2, 3, 4 }));
        var encrypted = source with
        {
            Payload = new byte[] { 0xe7, 0xdb, 0x49, 0x80, 0xa4, 0x1c, 0x88, 0x82 }
        };
        var decoded = RfRecordCodec.Decode(
            BuildRf(encrypted.Payload),
            RfRecordCodec.DefaultUserKey
        );

        Assert.Equal<byte>(new byte[] { 1, 2, 3, 4 }, decoded.Pcm);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(decoded.Wav, 0, 4));
    }

    [Fact]
    public void RejectsIncompleteHeaders()
    {
        var emptyError = Assert.Throws<RfRecordException>(
            () => RfRecordCodec.Parse(Array.Empty<byte>())
        );
        Assert.Equal("RF 文件不完整，长度不足 30 字节", emptyError.Message);

        var shortError = Assert.Throws<RfRecordException>(
            () => RfRecordCodec.Parse(new byte[] { 0x4e, 0x4f })
        );
        Assert.Equal("RF 文件不完整，长度不足 30 字节", shortError.Message);
    }

    [Fact]
    public void RejectsUnknownProtobufWireType()
    {
        var malformedMetadata = new byte[] { 0x0b };
        var data = BuildHeader(malformedMetadata, Array.Empty<byte>());

        var error = Assert.Throws<RfRecordException>(() => RfRecordCodec.Parse(data));
        Assert.Equal("RF 元数据不是有效的 protobuf 数据", error.Message);
    }

    private static byte[] BuildRf(byte[] payload)
    {
        var result = Encoding.UTF8.GetBytes("打开空调");
        var metadata = new List<byte>();
        metadata.Add(0x08);
        metadata.AddRange(Varint(1_700_000_000_000UL));
        metadata.Add(0x18);
        metadata.AddRange(Varint(5));
        metadata.Add(0x20);
        metadata.AddRange(Varint(16_000));
        metadata.Add(0x28);
        metadata.AddRange(Varint(2));
        metadata.Add(0x32);
        metadata.AddRange(Varint((ulong)result.Length));
        metadata.AddRange(result);
        metadata.Add(0x38);
        metadata.AddRange(Varint(42));
        return BuildHeader(metadata.ToArray(), payload);
    }

    private static byte[] BuildHeader(byte[] metadata, byte[] payload)
    {
        var header = new byte[RfRecordCodec.HeaderLength];
        header[0] = (byte)'R';
        header[1] = (byte)'F';
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(2, 4), 1);
        BinaryPrimitives.WriteInt64BigEndian(
            header.AsSpan(6, 8),
            0x1122334455667788
        );
        BinaryPrimitives.WriteUInt32BigEndian(
            header.AsSpan(22, 4),
            (uint)metadata.Length
        );
        BinaryPrimitives.WriteUInt32BigEndian(
            header.AsSpan(26, 4),
            (uint)(RfRecordCodec.HeaderLength + metadata.Length + payload.Length)
        );

        var output = new byte[header.Length + metadata.Length + payload.Length];
        header.CopyTo(output, 0);
        metadata.CopyTo(output, header.Length);
        payload.CopyTo(output, header.Length + metadata.Length);
        return output;
    }

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>();
        do
        {
            var current = (byte)(value & 0x7f);
            value >>= 7;
            if (value != 0)
            {
                current |= 0x80;
            }

            bytes.Add(current);
        }
        while (value != 0);

        return bytes.ToArray();
    }
}
