using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;

namespace TXZRemote.Infrastructure.Location;

public sealed class GeocodeException : Exception
{
    public GeocodeException(string message)
        : base(message)
    {
    }
}

public sealed class GeocodeService
{
    private const string AmapReverseUrl = "https://www.amap.com/service/regeo";
    private const string AmapSearchUrl = "https://restapi.amap.com/v3/place/text";
    private const string BaiduSearchUrl = "https://map.baidu.com/";
    private const string PhotonBaseUrl = "https://photon.komoot.io";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36";

    private readonly HttpClient httpClient;
    private readonly string? amapKey;

    public GeocodeService(HttpClient httpClient, string? amapKey = null)
    {
        this.httpClient = httpClient;
        this.amapKey = (amapKey ??
            Environment.GetEnvironmentVariable("AMAP_WEB_KEY"))?.Trim();
    }

    public async Task<IReadOnlyList<MockLocationPlace>> SearchPlacesAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return [];
        }

        var errors = new List<string>();
        if (!string.IsNullOrEmpty(amapKey))
        {
            try
            {
                var places = Dedupe(await SearchWithAmapAsync(trimmed, cancellationToken));
                if (places.Count > 0)
                {
                    return places;
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                errors.Add($"高德 {ErrorText(error)}");
            }
        }

        try
        {
            var places = Dedupe(await SearchWithBaiduAsync(trimmed, cancellationToken));
            if (places.Count > 0)
            {
                return places;
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            errors.Add($"百度 {ErrorText(error)}");
        }

        try
        {
            return Dedupe(await SearchWithPhotonAsync(trimmed, cancellationToken));
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            errors.Add($"Photon {ErrorText(error)}");
            throw new GeocodeException(
                string.Concat(
                    "地点搜索服务不可用\n",
                    string.Join("\n", errors)
                )
            );
        }
    }

    public async Task<MockLocationPlace?> ReverseGeocodeAsync(
        MockLocationCoordinate coordinate,
        CancellationToken cancellationToken = default)
    {
        if (!MockLocationModel.IsValidCoordinate(coordinate))
        {
            return null;
        }

        try
        {
            var place = await ReverseWithAmapAsync(coordinate, cancellationToken);
            if (place is not null)
            {
                return place;
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }

        try
        {
            var place = await ReverseWithPhotonAsync(coordinate, cancellationToken);
            if (place is not null)
            {
                return place;
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
        }

        return new MockLocationPlace(
            "地图选点",
            MockLocationModel.FormatCoordinate(coordinate),
            coordinate
        );
    }

    private async Task<List<MockLocationPlace>> SearchWithAmapAsync(
        string query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(amapKey))
        {
            return [];
        }

        var url = new UriBuilder(AmapSearchUrl);
        url.Query = string.Join(
            "&",
            Query("key", amapKey),
            Query("keywords", query),
            Query("offset", "12"),
            Query("page", "1"),
            Query("extensions", "base")
        );
        using var document = await FetchJsonAsync(
            url.Uri,
            "https://www.amap.com/",
            cancellationToken
        );
        if (!document.RootElement.TryGetProperty("status", out var status)
            || status.ValueKind != JsonValueKind.String
            || status.GetString() != "1"
            || !document.RootElement.TryGetProperty("pois", out var pois)
            || pois.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var places = new List<MockLocationPlace>();
        foreach (var poi in pois.EnumerateArray())
        {
            var location = GetString(poi, "location")?.Split(',');
            if (location is null || location.Length < 2
                || !double.TryParse(
                    location[0],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var longitude)
                || !double.TryParse(
                    location[1],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var latitude)
                || !MockLocationModel.IsValidCoordinate(
                    new MockLocationCoordinate(latitude, longitude)
                ))
            {
                continue;
            }

            var address = GetStringOrStringArray(poi, "address");
            var name = FirstNonEmpty(
                GetString(poi, "name")?.Trim(),
                "未命名地点"
            );
            var coordinate = ChinaCoordinates.Gcj02ToWgs84(
                new MockLocationCoordinate(latitude, longitude)
            );
            var formattedAddress = CompactParts(
                GetString(poi, "pname"),
                GetString(poi, "cityname"),
                GetString(poi, "adname"),
                address
            );
            places.Add(
                new MockLocationPlace(
                    name,
                    formattedAddress.Length == 0
                        ? MockLocationModel.FormatCoordinate(coordinate)
                        : formattedAddress,
                    coordinate
                )
            );
        }

        return places;
    }

    private async Task<List<MockLocationPlace>> SearchWithBaiduAsync(
        string query,
        CancellationToken cancellationToken)
    {
        var url = new UriBuilder(BaiduSearchUrl);
        url.Query = string.Join(
            "&",
            Query("qt", "s"),
            Query("wd", query),
            Query("rn", "12"),
            Query("ie", "utf-8"),
            Query("oue", "1"),
            Query("fromproduct", "jsapi"),
            Query("res", "api")
        );
        using var document = await FetchJsonAsync(
            url.Uri,
            "https://map.baidu.com/",
            cancellationToken
        );
        if (!document.RootElement.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var places = new List<MockLocationPlace>();
        foreach (var poi in content.EnumerateArray())
        {
            if (!TryDouble(poi, "x", out var rawX)
                || !TryDouble(poi, "y", out var rawY)
                || !double.IsFinite(rawX)
                || !double.IsFinite(rawY))
            {
                continue;
            }

            var mapCoordinate = ChinaCoordinates.BaiduMercatorToGcj02(
                new BaiduMercatorCoordinate(rawX / 100, rawY / 100)
            );
            var coordinate = ChinaCoordinates.Gcj02ToWgs84(mapCoordinate);
            if (!MockLocationModel.IsValidCoordinate(coordinate))
            {
                continue;
            }

            var name = GetString(poi, "name")?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var rawAddress = GetString(poi, "addr")?.Replace(';', ' ');
            rawAddress = rawAddress?.Trim();
            var address =
                !string.IsNullOrEmpty(rawAddress)
                && rawAddress.IndexOfAny(new[] { '省', '市', '区', '县' }) >= 0
                    ? rawAddress
                    : CompactParts(GetString(poi, "area_name"), rawAddress);
            places.Add(
                new MockLocationPlace(
                    name,
                    string.IsNullOrEmpty(address)
                        ? MockLocationModel.FormatCoordinate(coordinate)
                        : address,
                    coordinate
                )
            );
        }

        return places;
    }

    private async Task<List<MockLocationPlace>> SearchWithPhotonAsync(
        string query,
        CancellationToken cancellationToken)
    {
        var url = new UriBuilder($"{PhotonBaseUrl}/api/");
        url.Query = string.Join(
            "&",
            Query("q", query),
            Query("limit", "12")
        );
        using var document = await FetchJsonAsync(
            url.Uri,
            null,
            cancellationToken
        );
        return ReadPhotonPlaces(document.RootElement, reverse: false);
    }

    private async Task<MockLocationPlace?> ReverseWithAmapAsync(
        MockLocationCoordinate coordinate,
        CancellationToken cancellationToken)
    {
        var mapCoordinate = ChinaCoordinates.Wgs84ToGcj02(coordinate);
        var url = new UriBuilder(AmapReverseUrl);
        url.Query = string.Join(
            "&",
            Query(
                "longitude",
                mapCoordinate.Longitude.ToString("F7", CultureInfo.InvariantCulture)
            ),
            Query(
                "latitude",
                mapCoordinate.Latitude.ToString("F7", CultureInfo.InvariantCulture)
            )
        );
        using var document = await FetchJsonAsync(
            url.Uri,
            "https://www.amap.com/",
            cancellationToken
        );
        if (!document.RootElement.TryGetProperty("status", out var status)
            || status.ValueKind != JsonValueKind.String
            || status.GetString() != "1"
            || !document.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.String
            || result.GetString() != "true")
        {
            return null;
        }

        var road = ReadRoadName(data);
        var name =
            FirstNonEmpty(
                road,
                GetString(data, "district"),
                GetString(data, "city"),
                "地图选点"
            );
        var address = CompactParts(
            GetString(data, "province"),
            GetString(data, "city"),
            GetString(data, "district"),
            road,
            GetString(data, "hn"),
            GetString(data, "pos")
        );
        return new MockLocationPlace(
            name,
            address.Length == 0
                ? MockLocationModel.FormatCoordinate(coordinate)
                : address,
            coordinate
        );
    }

    private async Task<MockLocationPlace?> ReverseWithPhotonAsync(
        MockLocationCoordinate coordinate,
        CancellationToken cancellationToken)
    {
        var url = new UriBuilder($"{PhotonBaseUrl}/reverse");
        url.Query = string.Join(
            "&",
            Query(
                "lon",
                coordinate.Longitude.ToString(CultureInfo.InvariantCulture)
            ),
            Query(
                "lat",
                coordinate.Latitude.ToString(CultureInfo.InvariantCulture)
            )
        );
        using var document = await FetchJsonAsync(
            url.Uri,
            null,
            cancellationToken
        );
        if (!document.RootElement.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array
            || features.GetArrayLength() == 0)
        {
            return null;
        }

        return FromPhoton(features[0], reverse: true);
    }

    private async Task<JsonDocument> FetchJsonAsync(
        Uri uri,
        string? referer,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (referer is not null)
        {
            request.Headers.TryAddWithoutValidation("Referer", referer);
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken
        );
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeoutSource.Token
        ).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"HTTP {(int)response.StatusCode}"
            );
        }

        await using var stream = await response.Content
            .ReadAsStreamAsync(timeoutSource.Token)
            .ConfigureAwait(false);
        return await JsonDocument.ParseAsync(
            stream,
            cancellationToken: timeoutSource.Token
        ).ConfigureAwait(false);
    }

    private static List<MockLocationPlace> ReadPhotonPlaces(
        JsonElement root,
        bool reverse)
    {
        if (!root.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var places = new List<MockLocationPlace>();
        foreach (var feature in features.EnumerateArray())
        {
            var place = FromPhoton(feature, reverse);
            if (place is not null)
            {
                places.Add(place);
            }
        }

        return places;
    }

    private static MockLocationPlace? FromPhoton(
        JsonElement feature,
        bool reverse)
    {
        if (!feature.TryGetProperty("geometry", out var geometry)
            || geometry.ValueKind != JsonValueKind.Object
            || !geometry.TryGetProperty("coordinates", out var coordinates)
            || coordinates.ValueKind != JsonValueKind.Array
            || coordinates.GetArrayLength() < 2
            || !TryDouble(coordinates[0], out var longitude)
            || !TryDouble(coordinates[1], out var latitude)
            || !MockLocationModel.IsValidCoordinate(
                new MockLocationCoordinate(latitude, longitude)
            ))
        {
            return null;
        }

        var properties = feature.TryGetProperty("properties", out var propertyValue)
            && propertyValue.ValueKind == JsonValueKind.Object
                ? propertyValue
                : default;
        var administrative = CompactParts(
            GetString(properties, "country"),
            GetString(properties, "state"),
            GetString(properties, "city") ?? GetString(properties, "county"),
            GetString(properties, "district")
        );
        var street = CompactParts(
            GetString(properties, "street"),
            GetString(properties, "housenumber")
        );
        var district = GetString(properties, "district")?.Trim();
        var name = FirstNonEmpty(
            GetString(properties, "name")?.Trim(),
            street,
            district,
            reverse ? "地图选点" : "未命名地点"
        );
        return new MockLocationPlace(
            name,
            CompactParts(administrative, street) is { Length: > 0 } address
                ? address
                : MockLocationModel.FormatCoordinate(
                    new MockLocationCoordinate(latitude, longitude)
                ),
            new MockLocationCoordinate(latitude, longitude)
        );
    }

    private static string? ReadRoadName(JsonElement data)
    {
        if (!data.TryGetProperty("road_list", out var roads)
            || roads.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var road in roads.EnumerateArray())
        {
            var name = GetString(road, "name")?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }

        return null;
    }

    private static List<MockLocationPlace> Dedupe(
        IEnumerable<MockLocationPlace> places)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<MockLocationPlace>();
        foreach (var place in places)
        {
            var key = $"{place.Name}|{place.Address}";
            if (seen.Add(key))
            {
                output.Add(place);
            }
        }

        return output;
    }

    private static string CompactParts(params string?[] parts)
    {
        var output = new List<string>();
        foreach (var part in parts)
        {
            var value = part?.Trim();
            if (string.IsNullOrEmpty(value) || output.Contains(value))
            {
                continue;
            }

            output.Add(value);
        }

        return string.Join(" ", output);
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        return values
            .Select(value => value?.Trim())
            .FirstOrDefault(value => !string.IsNullOrEmpty(value))
            ?? string.Empty;
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    private static string? GetStringOrStringArray(
        JsonElement element,
        string name)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var result = new System.Text.StringBuilder();
        foreach (var part in value.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.String)
            {
                result.Append(part.GetString());
            }
        }

        return result.ToString();
    }

    private static bool TryDouble(JsonElement element, string name, out double value)
    {
        value = 0;
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(name, out var property))
        {
            return false;
        }

        return TryDouble(property, out value);
    }

    private static bool TryDouble(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetDouble(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return double.TryParse(
                element.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value
            );
        }

        value = 0;
        return false;
    }

    private static string Query(string name, string value)
    {
        return string.Concat(
            Uri.EscapeDataString(name),
            "=",
            Uri.EscapeDataString(value)
        );
    }

    private static string ErrorText(Exception error)
    {
        return string.IsNullOrWhiteSpace(error.Message)
            ? "未知错误"
            : error.Message;
    }
}
