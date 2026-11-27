namespace TXZRemote.Core.Domain;

public enum MockLocationProvider
{
    Gps,
    Fused
}

public sealed record MockLocationCoordinate(double Latitude, double Longitude);

public sealed record MockLocationPlace(
    string Name,
    string Address,
    MockLocationCoordinate Coordinate);
