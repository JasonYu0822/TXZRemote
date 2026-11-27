using QRCoder;

namespace TXZRemote.Infrastructure.Qr;

public sealed class QrCodeService
{
    public const int DefaultPixelsPerModule = 10;

    public static string BuildAdbPairingPayload(
        string serviceName,
        string password)
    {
        return $"WIFI:T:ADB;S:{serviceName};P:{password};;";
    }

    public byte[] CreatePng(
        string payload,
        int pixelsPerModule = DefaultPixelsPerModule,
        bool drawQuietZones = true)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new ArgumentException("二维码内容不能为空", nameof(payload));
        }

        if (pixelsPerModule <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pixelsPerModule),
                "二维码模块尺寸必须大于零"
            );
        }

        using var data = new QRCodeGenerator().CreateQrCode(
            payload,
            QRCodeGenerator.ECCLevel.M
        );
        return new PngByteQRCode(data).GetGraphic(
            pixelsPerModule,
            drawQuietZones
        );
    }

    public byte[] CreateAdbPairingPng(
        string serviceName,
        string password,
        int pixelsPerModule = DefaultPixelsPerModule,
        bool drawQuietZones = true)
    {
        return CreatePng(
            BuildAdbPairingPayload(serviceName, password),
            pixelsPerModule,
            drawQuietZones
        );
    }
}
