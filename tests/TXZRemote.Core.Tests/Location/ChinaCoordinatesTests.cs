using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using Xunit;

namespace TXZRemote.Core.Tests.Location;

public sealed class ChinaCoordinatesTests
{
    private static readonly MockLocationCoordinate Shenzhen = new(22.5431, 114.0579);

    [Fact]
    public void OffsetsWgs84ToGcj02InsideMainlandChina()
    {
        var converted = ChinaCoordinates.Wgs84ToGcj02(Shenzhen);

        AssertClose(22.54038, converted.Latitude, 0.00005);
        AssertClose(114.06301, converted.Longitude, 0.00005);
    }

    [Fact]
    public void ConvertsGcj02BackToWgs84WithoutChangingSource()
    {
        var gcj = ChinaCoordinates.Wgs84ToGcj02(Shenzhen);
        var restored = ChinaCoordinates.Gcj02ToWgs84(gcj);

        AssertClose(Shenzhen.Latitude, restored.Latitude, 0.0000005);
        AssertClose(Shenzhen.Longitude, restored.Longitude, 0.0000005);
        Assert.Equal(new MockLocationCoordinate(22.5431, 114.0579), Shenzhen);
    }

    [Fact]
    public void KeepsCoordinatesOutsideChinaUnchanged()
    {
        var london = new MockLocationCoordinate(51.5074, -0.1278);

        Assert.Equal(london, ChinaCoordinates.Wgs84ToGcj02(london));
        Assert.Equal(london, ChinaCoordinates.Gcj02ToWgs84(london));
        Assert.True(ChinaCoordinates.IsOutOfChina(london.Latitude, london.Longitude));
    }

    [Fact]
    public void ConvertsBaiduMercatorCoordinatesToGcj02()
    {
        var converted = ChinaCoordinates.BaiduMercatorToGcj02(
            new BaiduMercatorCoordinate(12694539.33, 2569026.69)
        );

        AssertClose(22.60965, converted.Latitude, 0.00005);
        AssertClose(114.02924, converted.Longitude, 0.00005);
    }

    [Fact]
    public void ConvertsBd09ToGcj02()
    {
        var converted = ChinaCoordinates.Bd09ToGcj02(
            new MockLocationCoordinate(22.5431, 114.0579)
        );

        AssertClose(22.53741166, converted.Latitude, 0.0000001);
        AssertClose(114.05135741, converted.Longitude, 0.0000001);
    }

    private static void AssertClose(double expected, double actual, double tolerance)
    {
        Assert.InRange(actual, expected - tolerance, expected + tolerance);
    }
}
