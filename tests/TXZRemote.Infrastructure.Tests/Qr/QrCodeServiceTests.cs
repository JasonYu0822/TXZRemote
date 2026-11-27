using System.Buffers.Binary;
using TXZRemote.Infrastructure.Files;
using TXZRemote.Infrastructure.Qr;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Qr;

public sealed class QrCodeServiceTests
{
    [Fact]
    public void BuildsExactAdbPairingPayload()
    {
        Assert.Equal(
            "WIFI:T:ADB;S:Abc1234567;P:0123456789;;",
            QrCodeService.BuildAdbPairingPayload(
                "Abc1234567",
                "0123456789"
            )
        );
    }

    [Fact]
    public void GeneratesSquarePngWithValidMagicAndSize()
    {
        var service = new QrCodeService();
        var png = service.CreateAdbPairingPng(
            "Abc1234567",
            "0123456789",
            pixelsPerModule: 6
        );

        Assert.True(FileSupport.IsPng(png));
        Assert.True(
            png.AsSpan(0, 8).SequenceEqual(
                new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }
            )
        );
        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        Assert.True(width > 0);
        Assert.Equal(width, height);

        FileSupport.EnsurePng(png);
    }

    [Fact]
    public void RejectsEmptyPayloadAndInvalidScale()
    {
        var service = new QrCodeService();

        Assert.Throws<ArgumentException>(
            () =>
            {
                _ = service.CreatePng(" ");
            }
        );
        Assert.Throws<ArgumentOutOfRangeException>(
            () =>
            {
                _ = service.CreatePng("content", 0);
            }
        );
    }
}
