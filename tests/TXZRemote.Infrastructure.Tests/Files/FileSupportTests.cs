using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using TXZRemote.Infrastructure.Files;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Files;

public sealed class FileSupportTests
{
    [Fact]
    public void FormatsTimestampAndFindsUniqueArchiveNames()
    {
        Assert.Equal(
            "20240102_030405",
            FileSupport.Timestamp(new DateTime(2024, 1, 2, 3, 4, 5))
        );

        var directory = CreateTemporaryDirectory();
        try
        {
            var first = FileSupport.UniqueArchivePath(
                directory,
                "txz_log",
                new DateTime(2024, 1, 2, 3, 4, 5)
            );
            File.WriteAllBytes(first, new byte[] { 1 });
            var second = FileSupport.UniqueArchivePath(
                directory,
                "txz_log",
                new DateTime(2024, 1, 2, 3, 4, 5)
            );

            Assert.EndsWith("txz_log_20240102_030405.zip", first);
            Assert.EndsWith("txz_log_20240102_030405_2.zip", second);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ValidatesPngMagic()
    {
        var png = new byte[]
        {
            0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00
        };

        Assert.True(FileSupport.IsPng(png));
        FileSupport.EnsurePng(png);
        Assert.False(FileSupport.IsPng(new byte[] { 1, 2, 3 }));
        Assert.Throws<InvalidDataException>(
            () => FileSupport.EnsurePng(new byte[] { 1, 2, 3 })
        );
    }

    [Fact]
    public async Task ZipsDirectoryWithStableEntryNames()
    {
        var root = CreateTemporaryDirectory();
        var source = Path.Combine(root, "txz");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "a");
        await File.WriteAllTextAsync(
            Path.Combine(source, "nested", "b.txt"),
            "b"
        );
        var archive = Path.Combine(root, "output.zip");
        try
        {
            await FileSupport.ZipDirectoryAsync(source, archive);

            using (var zip = ZipFile.OpenRead(archive))
            {
                Assert.Contains(zip.Entries, entry => entry.FullName == "txz/a.txt");
                Assert.Contains(zip.Entries, entry => entry.FullName == "txz/nested/b.txt");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WritesRfPayloadAsWav()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var output = Path.Combine(root, "decoded.wav");
            await FileSupport.WriteRfWavAsync(BuildRf(), output);

            var wav = await File.ReadAllBytesAsync(output);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Equal(
                (uint)16_000,
                BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24, 4))
            );
            Assert.Equal(
                (uint)4,
                BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40, 4))
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"txz-infra-tests-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(path);
        return path;
    }

    private static byte[] BuildRf()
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

        var header = new byte[30];
        header[0] = (byte)'R';
        header[1] = (byte)'F';
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(2, 4), 1);
        BinaryPrimitives.WriteInt64BigEndian(
            header.AsSpan(6, 8),
            0x1122334455667788
        );
        BinaryPrimitives.WriteUInt32BigEndian(
            header.AsSpan(22, 4),
            (uint)metadata.Count
        );
        BinaryPrimitives.WriteUInt32BigEndian(
            header.AsSpan(26, 4),
            (uint)(30 + metadata.Count + 8)
        );

        var output = new byte[30 + metadata.Count + 8];
        header.CopyTo(output, 0);
        metadata.CopyTo(output, 30);
        new byte[]
        {
            0xe7, 0xdb, 0x49, 0x80, 0xa4, 0x1c, 0x88, 0x82
        }.CopyTo(output, 30 + metadata.Count);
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
