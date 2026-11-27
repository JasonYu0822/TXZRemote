using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Location;

public sealed record BaiduMercatorCoordinate(double X, double Y);

public static class ChinaCoordinates
{
    private const double Pi = Math.PI;
    private const double Axis = 6378245;
    private const double Eccentricity = 0.006693421622965943;

    private static readonly double[] BaiduMercatorBands =
    [
        12890594.86,
        8362377.87,
        5591021,
        3481989.83,
        1678043.12,
        0
    ];

    private static readonly double[][] BaiduMercatorToLatLon =
    [
        [
            1.410526172116255e-8, 0.00000898305509648872, -1.9939833816331,
            200.9824383106796, -187.2403703815547, 91.6087516669843,
            -23.38765649603339, 2.57121317296198, -0.03801003308653, 17337981.2
        ],
        [
            -7.435856389565537e-9, 0.000008983055097726239, -0.78625201886289,
            96.32687599759846, -1.85204757529826, -59.36935905485877,
            47.40033549296737, -16.50741931063887, 2.28786674699375, 10260144.86
        ],
        [
            -3.030883460898826e-8, 0.00000898305509983578, 0.30071316287616,
            59.74293618442277, 7.357984074871, -25.38371002664745,
            13.45380521110908, -3.29883767235584, 0.32710905363475, 6856817.37
        ],
        [
            -1.981981304930552e-8, 0.000008983055099779535, 0.03278182852591,
            40.31678527705744, 0.65659298677277, -4.44255534477492,
            0.85341911805263, 0.12923347998204, -0.04625736007561, 4482777.06
        ],
        [
            3.09191371068437e-9, 0.000008983055096812155, 0.00006995724062,
            23.10934304144901, -0.00023663490511, -0.6321817810242,
            -0.00663494467273, 0.03430082397953, -0.00466043876332, 2555164.4
        ],
        [
            2.890871144776878e-9, 0.000008983055095805407, -3.068298e-8,
            7.47137025468032, -0.00000353937994, -0.02145144861037,
            -0.00001234426596, 0.00010322952773, -0.00000323890364, 826088.5
        ]
    ];

    public static bool IsOutOfChina(double latitude, double longitude)
    {
        return longitude < 72.004
            || longitude > 137.8347
            || latitude < 0.8293
            || latitude > 55.8271;
    }

    public static MockLocationCoordinate Wgs84ToGcj02(MockLocationCoordinate coordinate)
    {
        if (IsOutOfChina(coordinate.Latitude, coordinate.Longitude))
        {
            return coordinate;
        }

        var next = Offset(coordinate.Latitude, coordinate.Longitude);
        return coordinate with
        {
            Latitude = next.Latitude,
            Longitude = next.Longitude
        };
    }

    public static MockLocationCoordinate Gcj02ToWgs84(MockLocationCoordinate coordinate)
    {
        if (IsOutOfChina(coordinate.Latitude, coordinate.Longitude))
        {
            return coordinate;
        }

        var result = new MockLocationCoordinate(coordinate.Latitude, coordinate.Longitude);
        for (var index = 0; index < 2; index += 1)
        {
            var converted = Wgs84ToGcj02(result);
            result = new MockLocationCoordinate(
                coordinate.Latitude - (converted.Latitude - result.Latitude),
                coordinate.Longitude - (converted.Longitude - result.Longitude)
            );
        }

        return coordinate with
        {
            Latitude = result.Latitude,
            Longitude = result.Longitude
        };
    }

    public static MockLocationCoordinate BaiduMercatorToGcj02(
        BaiduMercatorCoordinate coordinate)
    {
        return Bd09ToGcj02(BaiduMercatorToBd09(coordinate));
    }

    public static MockLocationCoordinate Bd09ToGcj02(MockLocationCoordinate bd09)
    {
        var x = bd09.Longitude - 0.0065;
        var y = bd09.Latitude - 0.006;
        var angle = Pi * 3000 / 180;
        var radius = Math.Sqrt(x * x + y * y) - 0.00002 * Math.Sin(y * angle);
        var theta = Math.Atan2(y, x) - 0.000003 * Math.Cos(x * angle);

        return new MockLocationCoordinate(
            radius * Math.Sin(theta),
            radius * Math.Cos(theta)
        );
    }

    private static MockLocationCoordinate Offset(double latitude, double longitude)
    {
        var latitudeDelta = TransformLatitude(longitude - 105, latitude - 35);
        var longitudeDelta = TransformLongitude(longitude - 105, latitude - 35);
        var radianLatitude = latitude / 180 * Pi;
        var magic = Math.Sin(radianLatitude);
        magic = 1 - Eccentricity * magic * magic;
        var squareRootMagic = Math.Sqrt(magic);

        latitudeDelta =
            latitudeDelta * 180
            / (Axis * (1 - Eccentricity) / (magic * squareRootMagic) * Pi);
        longitudeDelta =
            longitudeDelta * 180
            / (Axis / squareRootMagic * Math.Cos(radianLatitude) * Pi);

        return new MockLocationCoordinate(
            latitude + latitudeDelta,
            longitude + longitudeDelta
        );
    }

    private static double TransformLatitude(double x, double y)
    {
        var value =
            -100
            + 2 * x
            + 3 * y
            + 0.2 * y * y
            + 0.1 * x * y
            + 0.2 * Math.Sqrt(Math.Abs(x));
        value += (20 * Math.Sin(6 * x * Pi) + 20 * Math.Sin(2 * x * Pi)) * 2 / 3;
        value += (20 * Math.Sin(y * Pi) + 40 * Math.Sin(y / 3 * Pi)) * 2 / 3;
        value +=
            (160 * Math.Sin(y / 12 * Pi) + 320 * Math.Sin(y * Pi / 30)) * 2 / 3;
        return value;
    }

    private static double TransformLongitude(double x, double y)
    {
        var value =
            300
            + x
            + 2 * y
            + 0.1 * x * x
            + 0.1 * x * y
            + 0.1 * Math.Sqrt(Math.Abs(x));
        value += (20 * Math.Sin(6 * x * Pi) + 20 * Math.Sin(2 * x * Pi)) * 2 / 3;
        value += (20 * Math.Sin(x * Pi) + 40 * Math.Sin(x / 3 * Pi)) * 2 / 3;
        value +=
            (150 * Math.Sin(x / 12 * Pi) + 300 * Math.Sin(x / 30 * Pi)) * 2 / 3;
        return value;
    }

    private static MockLocationCoordinate BaiduMercatorToBd09(
        BaiduMercatorCoordinate coordinate)
    {
        var absoluteX = Math.Abs(coordinate.X);
        var absoluteY = Math.Abs(coordinate.Y);
        var index = Array.FindIndex(BaiduMercatorBands, band => absoluteY >= band);
        var coefficients = BaiduMercatorToLatLon[index < 0 ? 0 : index];
        var ratio = absoluteY / coefficients[9];

        var longitude = coefficients[0] + coefficients[1] * absoluteX;
        var latitude =
            coefficients[2]
            + coefficients[3] * ratio
            + coefficients[4] * Math.Pow(ratio, 2)
            + coefficients[5] * Math.Pow(ratio, 3)
            + coefficients[6] * Math.Pow(ratio, 4)
            + coefficients[7] * Math.Pow(ratio, 5)
            + coefficients[8] * Math.Pow(ratio, 6);

        longitude *= coordinate.X < 0 ? -1 : 1;
        latitude *= coordinate.Y < 0 ? -1 : 1;
        return new MockLocationCoordinate(latitude, longitude);
    }
}
