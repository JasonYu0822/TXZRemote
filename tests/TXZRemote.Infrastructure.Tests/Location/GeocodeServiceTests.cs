using System.Net;
using System.Text;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using TXZRemote.Infrastructure.Location;
using Xunit;

namespace TXZRemote.Infrastructure.Tests.Location;

public sealed class GeocodeServiceTests
{
    [Fact]
    public async Task SearchUsesAmapWhenKeyIsConfigured()
    {
        var handler = new StubHandler(request =>
        {
            Assert.Contains("key=test-key", request.RequestUri!.Query);
            return Json(
                """
                {"status":"1","pois":[{"name":"深圳北站","address":"龙华区","pname":"广东省","cityname":"深圳市","adname":"龙华区","location":"114.02924,22.60965"}]}
                """
            );
        });
        var service = new GeocodeService(new HttpClient(handler), "test-key");

        var places = await service.SearchPlacesAsync("深圳北站");

        var place = Assert.Single(places);
        Assert.Equal("深圳北站", place.Name);
        Assert.Contains("广东省", place.Address);
        Assert.InRange(place.Coordinate.Latitude, 22.60, 22.62);
        Assert.InRange(place.Coordinate.Longitude, 114.02, 114.04);
    }

    [Fact]
    public async Task SearchFallsBackFromBaiduToPhoton()
    {
        var requests = new List<Uri>();
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!);
            return request.RequestUri!.Host == "map.baidu.com"
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : Json(
                    """
                    {"features":[{"geometry":{"coordinates":[114.0579,22.5431]},"properties":{"name":"深圳湾","city":"深圳市","district":"南山区"}}]}
                    """
                );
        });
        var service = new GeocodeService(new HttpClient(handler), string.Empty);

        var places = await service.SearchPlacesAsync("深圳湾");

        Assert.Equal(2, requests.Count);
        Assert.Equal("photon.komoot.io", requests[1].Host);
        var place = Assert.Single(places);
        Assert.Equal("深圳湾", place.Name);
        Assert.Equal(new MockLocationCoordinate(22.5431, 114.0579), place.Coordinate);
    }

    [Fact]
    public async Task SearchUsesBaiduMercatorAndKeepsAddressFallback()
    {
        var handler = new StubHandler(_ => Json(
            """
            {"content":[{"name":"深圳北站","addr":"民治街道","area_name":"广东省深圳市","x":1269453933,"y":256902669}]}
            """
        ));
        var service = new GeocodeService(new HttpClient(handler), string.Empty);

        var place = Assert.Single(await service.SearchPlacesAsync("深圳北站"));

        Assert.Equal("深圳北站", place.Name);
        Assert.Contains("深圳市", place.Address);
        Assert.InRange(place.Coordinate.Latitude, 22.60, 22.62);
        Assert.InRange(place.Coordinate.Longitude, 114.02, 114.04);
    }

    [Fact]
    public async Task ReverseUsesAmapAndKeepsInputWgs84()
    {
        var coordinate = new MockLocationCoordinate(22.5431, 114.0579);
        var handler = new StubHandler(_ => Json(
            """
            {"status":"1","data":{"result":"true","province":"广东省","city":"深圳市","district":"南山区","road_list":[{"name":"科技园路"}],"hn":"1号","pos":"附近"}}
            """
        ));
        var service = new GeocodeService(new HttpClient(handler), string.Empty);

        var place = await service.ReverseGeocodeAsync(coordinate);

        Assert.NotNull(place);
        Assert.Equal("科技园路", place!.Name);
        Assert.Contains("深圳市", place.Address);
        Assert.Equal(coordinate, place.Coordinate);
    }

    [Fact]
    public async Task ReverseReturnsProvisionalCoordinateWhenServicesFail()
    {
        var coordinate = new MockLocationCoordinate(22.5431, 114.0579);
        var handler = new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var service = new GeocodeService(new HttpClient(handler), string.Empty);

        var place = await service.ReverseGeocodeAsync(coordinate);

        Assert.NotNull(place);
        Assert.Equal("地图选点", place!.Name);
        Assert.Equal(
            MockLocationModel.FormatCoordinate(coordinate),
            place.Address
        );
        Assert.Equal(coordinate, place.Coordinate);
    }

    [Fact]
    public async Task InvalidCoordinateDoesNotPerformHttpRequest()
    {
        var handler = new StubHandler(_ =>
            throw new InvalidOperationException("HTTP should not be called"));
        var service = new GeocodeService(new HttpClient(handler), string.Empty);

        var place = await service.ReverseGeocodeAsync(
            new MockLocationCoordinate(91, 0)
        );

        Assert.Null(place);
        Assert.Equal(0, handler.RequestCount);
    }

    private static HttpResponseMessage Json(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json"
            )
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> handler;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            this.handler = handler;
        }

        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount += 1;
            return Task.FromResult(handler(request));
        }
    }
}
