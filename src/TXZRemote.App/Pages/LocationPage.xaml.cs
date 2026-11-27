using System.ComponentModel;
using BruTile;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Manipulations;
using Mapsui.Projections;
using Mapsui.Tiling.Layers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using Windows.Foundation;
using Windows.System;

namespace TXZRemote.App.Pages;

public sealed partial class LocationPage : Page
{
    private const string AmapTileUrl =
        "https://webrd0{s}.is.autonavi.com/appmaptile" +
        "?lang=zh_cn&size=1&scale=1&style=8&x={x}&y={y}&z={z}";
    private const string TileUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36";
    private const double SelectedPlaceSpanMeters = 4_000;
    private const double MarkerWidth = 32;
    private const double MarkerAnchorOffset = 39;

    private readonly CancellationTokenSource mapCancellation = new();
    private readonly HttpClient tileHttpClient;

    private Map? map;
    private AppSession? session;
    private MPoint? markerWorld;
    private bool initialViewApplied;
    private bool updatingToggle;
    private bool segmentsReady;
    private bool markerDragging;
    private bool markerMoved;
    private uint markerPointerId;
    private Point markerPressPoint;
    private bool pageClosed;

    public LocationPage()
    {
        InitializeComponent();
        tileHttpClient = new HttpClient(
            new LifetimeCancellationHandler(mapCancellation.Token))
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        InitializeMap();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Unloaded += LocationPage_Unloaded;
    }

    public LocationPageViewModel ViewModel { get; } = new();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            session = context.Session;
            ViewModel.Attach(context.Session);
            DeviceContext.Attach(context.Session);
            SyncPageState();
            UpdateMarkerFromSelection(recenter: false);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Detach();
        DisposeMap();
        base.OnNavigatedFrom(e);
    }

    private void InitializeMap()
    {
        var schema = new GlobalSphericalMercator(
            format: "png",
            yAxis: YAxis.OSM,
            minZoomLevel: 0,
            maxZoomLevel: 18,
            name: "高德地图");
        var tileSource = new HttpTileSource(
            schema,
            AmapTileUrl,
            serverNodes: ["1", "2", "3", "4"],
            apiKey: null,
            name: "高德地图",
            persistentCache: null,
            attribution: new Attribution("© 高德地图", "https://www.amap.com/"),
            configureHttpRequestMessage: request =>
            {
                request.Headers.TryAddWithoutValidation("User-Agent", TileUserAgent);
                request.Headers.TryAddWithoutValidation("Referer", "https://www.amap.com/");
            });
        var tileLayer = new TileLayer(
            tileSource,
            httpClient: tileHttpClient)
        {
            Name = "高德地图"
        };

        map = new Map
        {
            CRS = "EPSG:3857",
            BackColor = new Mapsui.Styles.Color(249, 249, 249, 255)
        };
        map.Layers.Add(tileLayer);
        map.Navigator.RotationLock = true;

        MapView.MaxTapGestureMovement = 3;
        MapView.Map = map;
        MapView.MapTapped += MapView_MapTapped;
        MapView.Loaded += MapView_Loaded;
        MapView.SizeChanged += MapView_SizeChanged;
        map.Navigator.ViewportChanged += Navigator_ViewportChanged;
    }

    private void ViewModel_PropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (pageClosed)
        {
            return;
        }

        if (e.PropertyName == nameof(LocationPageViewModel.SelectedPlace))
        {
            UpdateMarkerFromSelection(recenter: true);
        }

        if (e.PropertyName != nameof(LocationPageViewModel.MapCenter))
        {
            SyncPageState();
        }
    }

    private void SyncPageState()
    {
        updatingToggle = true;
        try
        {
            var activeOrPending = ViewModel.IsActive || ViewModel.IsCleanupPending;
            if (LocationToggle.IsOn != activeOrPending)
            {
                LocationToggle.IsOn = activeOrPending;
            }
            LocationToggle.IsEnabled = ViewModel.CanToggle;
        }
        finally
        {
            updatingToggle = false;
        }

        ToolTipService.SetToolTip(LocationToggle, ViewModel.ToggleTitle);
        var providerEnabled =
            !ViewModel.IsActive && !ViewModel.IsCleanupPending;
        ProviderSelector.IsEnabled = providerEnabled;
        ProviderSelector.Opacity = providerEnabled ? 1 : 0.55;
        RetryRestoreButton.IsEnabled =
            session is { IsBusy: false } && ViewModel.HasTarget;
        DeviceBlockingText.Visibility =
            ViewModel.HasDeviceBlockingReason && !ViewModel.HasErrorText
                ? Visibility.Visible
                : Visibility.Collapsed;
        SyncProviderSegments();
    }

    private void SyncProviderSegments()
    {
        segmentsReady = false;
        try
        {
            ProviderSelector.SelectedIndex = ViewModel.ProviderIndex == 1 ? 1 : 0;
        }
        finally
        {
            segmentsReady = true;
        }

    }

    private void MapView_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyInitialMapView();
    }

    private void MapView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (MapView.ActualWidth <= 0 || MapView.ActualHeight <= 0)
        {
            return;
        }

        if (!initialViewApplied)
        {
            DispatcherQueue.TryEnqueue(ApplyInitialMapView);
            return;
        }

        UpdateMarkerPosition();
    }

    private void ApplyInitialMapView()
    {
        if (map is null || initialViewApplied
            || MapView.ActualWidth <= 0 || MapView.ActualHeight <= 0)
        {
            return;
        }

        var viewport = map.Navigator.Viewport;
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            map.Navigator.SetSize(
                MapView.ActualWidth,
                MapView.ActualHeight);
        }

        initialViewApplied = true;
        if (ViewModel.SelectedPlace is { } place)
        {
            CenterOnPlace(place.Coordinate);
        }
        else
        {
            ShowChina();
        }

        UpdateMarkerFromSelection(recenter: false);
        MapView.ForceUpdate();
    }

    private void ShowChina()
    {
        if (map is null)
        {
            return;
        }

        var southwest = SphericalMercator.FromLonLat(73, 18);
        var northeast = SphericalMercator.FromLonLat(135, 54);
        map.Navigator.ZoomToBox(
            new MRect(
                southwest.Item1,
                southwest.Item2,
                northeast.Item1,
                northeast.Item2),
            MBoxFit.Fit,
            duration: 0);
    }

    private void CenterOnPlace(MockLocationCoordinate coordinate)
    {
        var gcj = ChinaCoordinates.Wgs84ToGcj02(coordinate);
        var world = SphericalMercator.FromLonLat(
            gcj.Longitude,
            gcj.Latitude);
        map?.Navigator.ZoomToBox(
            new MRect(
                world.Item1 - SelectedPlaceSpanMeters,
                world.Item2 - SelectedPlaceSpanMeters,
                world.Item1 + SelectedPlaceSpanMeters,
                world.Item2 + SelectedPlaceSpanMeters),
            MBoxFit.Fit,
            duration: 0);
    }

    private void Navigator_ViewportChanged(
        object? sender,
        ViewportChangedEventArgs e)
    {
        if (pageClosed || map is null)
        {
            return;
        }

        UpdateMarkerPosition();
        var viewport = map.Navigator.Viewport;
        if (!viewport.HasSize())
        {
            return;
        }

        var lonLat = SphericalMercator.ToLonLat(
            viewport.CenterX,
            viewport.CenterY);
        var wgs = ChinaCoordinates.Gcj02ToWgs84(
            new MockLocationCoordinate(lonLat.Item2, lonLat.Item1));
        if (MockLocationModel.IsValidCoordinate(wgs))
        {
            ViewModel.SetMapCenter(wgs);
        }
    }

    private void UpdateMarkerFromSelection(bool recenter)
    {
        if (ViewModel.SelectedPlace is not { } place)
        {
            markerWorld = null;
            MapMarker.Visibility = Visibility.Collapsed;
            return;
        }

        var gcj = ChinaCoordinates.Wgs84ToGcj02(place.Coordinate);
        var world = SphericalMercator.FromLonLat(
            gcj.Longitude,
            gcj.Latitude);
        markerWorld = new MPoint(world.Item1, world.Item2);
        MapMarker.Visibility = initialViewApplied
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (recenter && initialViewApplied)
        {
            CenterOnPlace(place.Coordinate);
        }
        UpdateMarkerPosition();
    }

    private void UpdateMarkerPosition()
    {
        if (map is null || markerWorld is null || !initialViewApplied)
        {
            return;
        }

        var viewport = map.Navigator.Viewport;
        if (!viewport.HasSize())
        {
            return;
        }

        var screen = viewport.WorldToScreen(markerWorld);
        Canvas.SetLeft(MapMarker, screen.X - MarkerWidth / 2);
        Canvas.SetTop(MapMarker, screen.Y - MarkerAnchorOffset);
    }

    private void MapView_MapTapped(object? sender, MapEventArgs e)
    {
        if (e.GestureType != GestureType.SingleTap || pageClosed)
        {
            return;
        }

        var lonLat = SphericalMercator.ToLonLat(
            e.WorldPosition.X,
            e.WorldPosition.Y);
        var coordinate = ViewModel.HandleMapTapped(
            lonLat.Item2,
            lonLat.Item1);
        e.Handled = coordinate is not null;
    }

    private void MapMarker_PointerPressed(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (pageClosed || markerDragging)
        {
            return;
        }

        var pointer = e.GetCurrentPoint(MapMarker);
        if (pointer.Properties.IsRightButtonPressed)
        {
            return;
        }

        markerDragging = true;
        markerMoved = false;
        markerPointerId = e.Pointer.PointerId;
        markerPressPoint = e.GetCurrentPoint(MapHost).Position;
        MapMarker.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void MapMarker_PointerMoved(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!markerDragging || e.Pointer.PointerId != markerPointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MapHost).Position;
        var dx = point.X - markerPressPoint.X;
        var dy = point.Y - markerPressPoint.Y;
        if (Math.Abs(dx) > 3 || Math.Abs(dy) > 3)
        {
            markerMoved = true;
        }

        SetMarkerScreenPosition(point);
        e.Handled = true;
    }

    private void MapMarker_PointerReleased(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!markerDragging || e.Pointer.PointerId != markerPointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MapHost).Position;
        var moved = markerMoved;
        markerDragging = false;
        MapMarker.ReleasePointerCaptures();
        if (moved)
        {
            SetMarkerScreenPosition(point);
            PickAtScreen(point);
        }
        else
        {
            UpdateMarkerPosition();
        }

        e.Handled = true;
    }

    private void MapMarker_PointerCanceled(
        object sender,
        PointerRoutedEventArgs e)
    {
        CancelMarkerDrag();
    }

    private void MapMarker_PointerCaptureLost(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (markerDragging)
        {
            CancelMarkerDrag();
        }
    }

    private void CancelMarkerDrag()
    {
        markerDragging = false;
        markerMoved = false;
        MapMarker.ReleasePointerCaptures();
        UpdateMarkerPosition();
    }

    private void SetMarkerScreenPosition(Point point)
    {
        var x = Math.Clamp(point.X, 0, Math.Max(0, MapHost.ActualWidth));
        var y = Math.Clamp(point.Y, 0, Math.Max(0, MapHost.ActualHeight));
        Canvas.SetLeft(MapMarker, x - MarkerWidth / 2);
        Canvas.SetTop(MapMarker, y - MarkerAnchorOffset);
    }

    private void PickAtScreen(Point point)
    {
        if (map is null || pageClosed)
        {
            return;
        }

        var viewport = map.Navigator.Viewport;
        if (!viewport.HasSize())
        {
            return;
        }

        point.X = Math.Clamp(point.X, 0, MapHost.ActualWidth);
        point.Y = Math.Clamp(point.Y, 0, MapHost.ActualHeight);
        var world = viewport.ScreenToWorld(
            new ScreenPosition(point.X, point.Y));
        var lonLat = SphericalMercator.ToLonLat(world.X, world.Y);
        var coordinate = ViewModel.HandleMapTapped(
            lonLat.Item2,
            lonLat.Item1);
        if (coordinate is null)
        {
            UpdateMarkerPosition();
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        await RunSearchAsync();
    }

    private async void SearchBox_KeyDown(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        await RunSearchAsync();
    }

    private async Task RunSearchAsync()
    {
        ViewModel.ClearLocalError();
        await ViewModel.SearchAsync();
    }

    private async void SearchResult_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: MockLocationPlace place
            })
        {
            ViewModel.ClearLocalError();
            await ViewModel.SelectPlaceAsync(place);
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ApplyAsync();
        SyncPageState();
    }

    private async void RetryRestore_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RetryRestoreAsync();
        SyncPageState();
    }

    private async void LocationToggle_Toggled(
        object sender,
        RoutedEventArgs e)
    {
        if (updatingToggle)
        {
            return;
        }

        if (!ViewModel.CanToggle)
        {
            SyncPageState();
            return;
        }

        await ViewModel.ToggleAsync();
        SyncPageState();
    }

    private void ProviderSelector_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!segmentsReady)
        {
            return;
        }

        ViewModel.ProviderIndex = ProviderSelector.SelectedIndex == 1 ? 1 : 0;
    }

    private void AccuracyBox_TextChanged(
        object sender,
        TextChangedEventArgs e)
    {
        ViewModel.ClearLocalError();
    }

    private void SearchRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 620;
        Grid.SetRow(SearchActions, narrow ? 1 : 0);
        Grid.SetColumn(SearchActions, narrow ? 0 : 1);
        SearchRow.ColumnDefinitions[1].Width = narrow
            ? new GridLength(0)
            : GridLength.Auto;
        SearchActions.HorizontalAlignment = HorizontalAlignment.Left;
    }

    private void ApplyRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 620;
        Grid.SetRow(ApplyButton, narrow ? 1 : 0);
        Grid.SetColumn(ApplyButton, narrow ? 0 : 1);
        ApplyRow.ColumnDefinitions[1].Width = narrow
            ? new GridLength(0)
            : GridLength.Auto;
        ApplyButton.HorizontalAlignment = narrow
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Right;
    }

    private void ParametersStack_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 620;
        ParametersStack.Orientation = narrow
            ? Orientation.Vertical
            : Orientation.Horizontal;
        ParametersStack.HorizontalAlignment = narrow
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Stretch;
    }

    private void LocationPage_Unloaded(
        object sender,
        RoutedEventArgs e)
    {
        DisposeMap();
    }

    private void DisposeMap()
    {
        if (pageClosed)
        {
            return;
        }

        pageClosed = true;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        mapCancellation.Cancel();
        if (map is not null)
        {
            map.Navigator.ViewportChanged -= Navigator_ViewportChanged;
            MapView.MapTapped -= MapView_MapTapped;
            MapView.Loaded -= MapView_Loaded;
            MapView.SizeChanged -= MapView_SizeChanged;
            map.Dispose();
            map = null;
        }

        tileHttpClient.Dispose();
        mapCancellation.Dispose();
    }

    private sealed class LifetimeCancellationHandler : DelegatingHandler
    {
        private readonly CancellationToken lifetimeToken;

        public LifetimeCancellationHandler(CancellationToken lifetimeToken)
            : base(new SocketsHttpHandler())
        {
            this.lifetimeToken = lifetimeToken;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                lifetimeToken,
                cancellationToken);
            return await base.SendAsync(request, linked.Token)
                .ConfigureAwait(false);
        }
    }
}

public sealed class LocationCoordinateTextConverter : IValueConverter
{
    public object Convert(
        object value,
        Type targetType,
        object parameter,
        string language)
    {
        return value is MockLocationCoordinate coordinate
            ? MockLocationModel.FormatCoordinate(coordinate)
            : "";
    }

    public object ConvertBack(
        object value,
        Type targetType,
        object parameter,
        string language)
    {
        throw new NotSupportedException();
    }
}
