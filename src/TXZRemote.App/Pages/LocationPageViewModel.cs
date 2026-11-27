using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Location;
using TXZRemote.Infrastructure.DeviceActions;
using TXZRemote.Infrastructure.Location;

namespace TXZRemote.App.Pages;

public partial class LocationPageViewModel : ObservableObject, IDisposable
{
    public static readonly MockLocationCoordinate DefaultCenter =
        new(35.8617, 104.1954);

    private GeocodeService? geocodeService;
    private AppSession? session;
    private MockLocationSnapshot state = new(
        false,
        false,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        "虚拟定位未开启");
    private string searchText = "";
    private bool searching;
    private string searchError = "";
    private string localError = "";
    private string accuracyText = "5";
    private int providerIndex;
    private MockLocationPlace? selectedPlace;
    private string pendingAddress = "";
    private bool appliedViewOnly;
    private int geocodeGeneration;
    private bool updatingMapSelection;
    private MockLocationCoordinate mapCenter = DefaultCenter;

    public LocationPageViewModel(
        HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            geocodeService = new GeocodeService(
                httpClient,
                Environment.GetEnvironmentVariable("AMAP_WEB_KEY")
            );
        }
    }

    public ObservableCollection<MockLocationPlace> SearchResults { get; } = [];

    public bool SearchResultsChanged
    {
        get => false;
    }

    public bool MapReady
    {
        get
        {
            if (!_mapReady)
            {
                _mapReady = true;
                return true;
            }
            return false;
        }
    }

    private bool _mapReady;

    public string SearchText
    {
        get => searchText;
        set => SetProperty(ref searchText, value);
    }

    public bool Searching
    {
        get => searching;
        private set
        {
            if (SetProperty(ref searching, value))
            {
                OnPropertyChanged(nameof(CanSearch));
            }
        }
    }

    public string SearchError
    {
        get => searchError;
        private set
        {
            if (SetProperty(ref searchError, value))
            {
                OnPropertyChanged(nameof(HasSearchError));
            }
        }
    }

    public string LocalError
    {
        get => localError;
        private set
        {
            if (SetProperty(ref localError, value))
            {
                OnPropertyChanged(nameof(HasLocalError));
            }
        }
    }

    public string AccuracyText
    {
        get => accuracyText;
        set
        {
            if (SetProperty(ref accuracyText, value))
            {
                OnPropertyChanged(nameof(AccuracyValid));
                OnPropertyChanged(nameof(CanApply));
                OnPropertyChanged(nameof(CanToggle));
            }
        }
    }

    public int ProviderIndex
    {
        get => providerIndex;
        set
        {
            if (SetProperty(ref providerIndex, value))
            {
                OnPropertyChanged(nameof(Provider));
                OnPropertyChanged(nameof(ProviderDetail));
            }
        }
    }

    public MockLocationProvider Provider =>
        ProviderIndex == 1 ? MockLocationProvider.Fused : MockLocationProvider.Gps;

    public string ProviderDetail => MockLocationModel.ProviderDetail(Provider);

    public MockLocationPlace? SelectedPlace
    {
        get => selectedPlace;
        private set
        {
            if (!SetProperty(ref selectedPlace, value))
            {
                return;
            }
            OnPropertyChanged(nameof(HasSelectedPlace));
            OnPropertyChanged(nameof(SelectedName));
            OnPropertyChanged(nameof(SelectedAddress));
            OnPropertyChanged(nameof(SelectedCoordinateText));
            OnPropertyChanged(nameof(SelectedWgsCoordinate));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(CanToggle));
        }
    }

    public string PendingAddress
    {
        get => pendingAddress;
        private set
        {
            if (SetProperty(ref pendingAddress, value))
            {
                OnPropertyChanged(nameof(HasPendingAddress));
            }
        }
    }

    public MockLocationCoordinate MapCenter
    {
        get => mapCenter;
        private set => SetProperty(ref mapCenter, value);
    }

    public bool AppliedViewOnly
    {
        get => appliedViewOnly;
        private set
        {
            if (SetProperty(ref appliedViewOnly, value))
            {
                OnPropertyChanged(nameof(StatusIcon));
            }
        }
    }

    public string SelectedName =>
        SelectedPlace?.Name ?? "搜索地点或点击地图选点，拖动标记可调整位置。";

    public string SelectedAddress =>
        SelectedPlace?.Address ?? "";

    public string SelectedCoordinateText =>
        SelectedPlace is null
            ? ""
            : $"{SelectedPlace.Coordinate.Latitude:F7},{SelectedPlace.Coordinate.Longitude:F7}";

    public string SelectedWgsCoordinate =>
        SelectedPlace is null
            ? ""
            : $"WGS-84  {MockLocationModel.FormatCoordinate(SelectedPlace.Coordinate)}";

    public bool HasSelectedPlace => SelectedPlace is not null;

    public bool HasPendingAddress => PendingAddress.Length > 0;

    public bool HasSearchError => SearchError.Length > 0;

    public bool HasLocalError => LocalError.Length > 0;

    public bool HasResults => SearchResults.Count > 0 && !HasSearchError;

    public bool CanSearch => !Searching;

    public bool AccuracyValid
    {
        get
        {
            var parsed = double.TryParse(
                AccuracyText.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value);
            return parsed && MockLocationModel.IsValidAccuracy(value);
        }
    }

    public double Accuracy =>
        double.TryParse(
            AccuracyText.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 5;

    public bool HasTarget => session?.TargetSerial is not null;

    public bool CanApply =>
        session?.IsBusy == false
        && HasTarget
        && !state.CleanupPending
        && HasSelectedPlace
        && AccuracyValid;

    public bool CanToggle =>
        session?.IsBusy == false
        && HasTarget
        && !state.CleanupPending
        && (state.Active || CanApply);

    public bool IsActive => state.Active;

    public bool IsCleanupPending => state.CleanupPending;

    public bool ShowRunningStatus => state.Active || state.CleanupPending;

    public bool ShowRetryRestore => state.CleanupPending;

    public string StatusText => state.StatusText;

    public string StatusNote => state.StatusNote ?? "";

    public string ErrorText => state.Error ?? "";

    public bool HasStatusNote => StatusNote.Length > 0;

    public bool HasErrorText => ErrorText.Length > 0;

    public bool HasDeviceBlockingReason => DeviceBlockingReason.Length > 0;

    public string DeviceBlockingReason => session?.DeviceToolBlockingReason ?? "";

    public string ToggleTitle =>
        state.CleanupPending
            ? "等待清理完成"
            : state.Active
                ? "停止位置模拟"
                : "启动位置模拟";

    public string StatusIcon =>
        state.CleanupPending
            ? "warning"
            : "location";

    public string ApplyButtonText =>
        state.Active ? "更新设备位置" : "应用此位置";

    public string ApplyButtonIcon =>
        state.Active ? "locate" : "location";

    public string ProviderTitle => MockLocationModel.ProviderTitle(Provider);

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        geocodeService ??= appSession.Geocode;
        session.PropertyChanged += Session_PropertyChanged;
        UpdateFromSession();
    }

    public void Detach()
    {
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }
        session = null;
        SearchResults.Clear();
        OnPropertyChanged(nameof(HasResults));
    }

    public void SetMapCenter(MockLocationCoordinate coordinate)
    {
        MapCenter = coordinate;
    }

    public void SetAppliedPlace(MockLocationPlace place)
    {
        updatingMapSelection = true;
        SelectedPlace = place;
        updatingMapSelection = false;
    }

    public MockLocationCoordinate? HandleMapTapped(double gcjLatitude, double gcjLongitude)
    {
        var coordinate = ChinaCoordinates.Gcj02ToWgs84(
            new MockLocationCoordinate(gcjLatitude, gcjLongitude));
        if (!MockLocationModel.IsValidCoordinate(coordinate))
        {
            return null;
        }

        _ = PickCoordinateAsync(coordinate);
        return coordinate;
    }

    public async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            SearchError = "请输入目的地名称或地址";
            return;
        }

        Searching = true;
        SearchError = "";
        try
        {
            geocodeService ??= new GeocodeService(new HttpClient());
            var places = await geocodeService.SearchPlacesAsync(
                SearchText.Trim());
            SearchResults.Clear();
            foreach (var place in places.Take(6))
            {
                SearchResults.Add(place);
            }

            OnPropertyChanged(nameof(HasResults));
            if (SearchResults.Count == 0)
            {
                SearchError = "没有找到匹配地点，请补充城市或换一个关键词";
            }
            else if (SearchResults.Count == 1)
            {
                await SelectPlaceAsync(SearchResults[0]);
            }
        }
        catch (Exception error)
        {
            SearchError = $"地点搜索失败\n{error.Message}";
        }
        finally
        {
            Searching = false;
        }
    }

    public async Task SelectPlaceAsync(MockLocationPlace place)
    {
        geocodeGeneration += 1;
        updatingMapSelection = true;
        SelectedPlace = place;
        updatingMapSelection = false;
        PendingAddress = "";
        session?.MockLocation.Adopt(place, Provider, Accuracy);
    }

    public void SelectResult(MockLocationPlace place)
    {
        _ = SelectPlaceAsync(place);
    }

    public async Task PickCoordinateAsync(MockLocationCoordinate coordinate)
    {
        var generation = geocodeGeneration + 1;
        geocodeGeneration = generation;
        var provisional = new MockLocationPlace(
            "地图选点",
            MockLocationModel.FormatCoordinate(coordinate),
            coordinate);
        updatingMapSelection = true;
        SelectedPlace = provisional;
        updatingMapSelection = false;
        session?.MockLocation.Adopt(provisional, Provider, Accuracy);
        PendingAddress = "正在查找地址";
        try
        {
            var resolved = geocodeService is null
                ? null
                : await geocodeService.ReverseGeocodeAsync(coordinate);
            if (geocodeGeneration != generation || resolved is null)
            {
                return;
            }
            updatingMapSelection = true;
            SelectedPlace = resolved;
            updatingMapSelection = false;
            session?.MockLocation.Adopt(resolved, Provider, Accuracy);
        }
        catch
        {
            // Keep the provisional coordinate when reverse geocoding fails.
        }
        finally
        {
            if (geocodeGeneration == generation)
            {
                PendingAddress = "";
            }
        }
    }

    public async Task ApplyAsync()
    {
        if (session is null || SelectedPlace is null || !CanApply)
        {
            if (!AccuracyValid)
            {
                LocalError = "精度应在 1–1000 米之间";
            }
            return;
        }

        LocalError = "";
        if (state.Active)
        {
            await session.MockLocation.UpdateAsync(SelectedPlace, Accuracy);
        }
        else
        {
            await session.MockLocation.ApplyAsync(
                SelectedPlace,
                Provider,
                Accuracy);
        }
        UpdateFromSession();
    }

    public async Task ToggleAsync()
    {
        if (session is null)
        {
            return;
        }

        LocalError = "";
        if (state.CleanupPending)
        {
            await RestoreAsync();
        }
        else if (state.Active)
        {
            await session.MockLocation.StopAsync();
        }
        else
        {
            await ApplyAsync();
        }
        UpdateFromSession();
    }

    public async Task RetryRestoreAsync()
    {
        if (session is null)
        {
            return;
        }

        await session.MockLocation.StopAsync();
        UpdateFromSession();
    }

    public void ClearLocalError()
    {
        LocalError = "";
    }

    public void Dispose()
    {
        Detach();
    }

    private async Task RestoreAsync()
    {
        if (session is null)
        {
            return;
        }

        await session.MockLocation.StopAsync();
    }

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.MockLocationState)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.DeviceToolBlockingReason))
        {
            UpdateFromSession();
        }
    }

    private void UpdateFromSession()
    {
        if (session is null)
        {
            return;
        }

        state = session.MockLocationState;
        var place = state.AppliedPlace ?? state.LastPlace;
        if (place is not null && !updatingMapSelection)
        {
            SelectedPlace = place;
        }
        AppliedViewOnly = state.Active || state.CleanupPending;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsCleanupPending));
        OnPropertyChanged(nameof(ShowRunningStatus));
        OnPropertyChanged(nameof(ShowRetryRestore));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusNote));
        OnPropertyChanged(nameof(HasStatusNote));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasErrorText));
        OnPropertyChanged(nameof(DeviceBlockingReason));
        OnPropertyChanged(nameof(HasDeviceBlockingReason));
        OnPropertyChanged(nameof(ToggleTitle));
        OnPropertyChanged(nameof(StatusIcon));
        OnPropertyChanged(nameof(ApplyButtonText));
        OnPropertyChanged(nameof(ApplyButtonIcon));
        OnPropertyChanged(nameof(HasTarget));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanToggle));
        if (state.AppliedProvider is { } provider)
        {
            ProviderIndex = provider == MockLocationProvider.Fused ? 1 : 0;
        }
        OnPropertyChanged(nameof(SearchResultsChanged));
    }

}
