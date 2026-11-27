using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using TXZRemote.Core.Settings;
using Windows.Storage.Pickers;

namespace TXZRemote.App.Pages;

public sealed partial class PairingPage : Page
{
    public PairingPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public PairingPageViewModel ViewModel { get; } = new();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            ViewModel.Attach(context.Session);
            SyncSegmentState();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private async void ChooseAdb_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add(".exe");
        if (App.Instance.MainWindow is MainWindow window)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker,
                WinRT.Interop.WindowNative.GetWindowHandle(window));
        }

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.AdbModeIndex = 1;
            ViewModel.AdbCustomPath = file.Path;
            SyncSegmentState();
            await ViewModel.ApplyAdbAsync();
        }
    }

    private async void ApplyAdb_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ApplyAdbAsync();
    }

    private async void RestartAdb_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RestartAdbAsync();
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.PairAsync();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ConnectAsync();
    }

    private void StartQr_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.StartQrPairing();
    }

    private void CancelQr_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelQrPairing();
    }

    private async void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshDevicesAsync();
    }

    private async void DisconnectAll_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.DisconnectAllAsync();
    }

    private async void ConnectField_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        await ViewModel.ConnectAsync();
    }

    private async void PairField_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        await ViewModel.PairAsync();
    }

    private async void AdbBundled_Click(object sender, RoutedEventArgs e) =>
        await SetAdbModeAsync(0);

    private async void AdbCustom_Click(object sender, RoutedEventArgs e) =>
        await SetAdbModeAsync(1);

    private async Task SetAdbModeAsync(int index)
    {
        if (ViewModel.AdbModeIndex == index)
        {
            return;
        }

        ViewModel.AdbModeIndex = index;
        await ViewModel.ApplyAdbAsync();
    }

    private void PairSectionsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 660;
        if (narrow)
        {
            Grid.SetRow(PairSection, 1);
            Grid.SetColumn(PairSection, 0);
            PairSectionsGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(PairSection, 0);
            Grid.SetColumn(PairSection, 1);
            PairSectionsGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PairingPageViewModel.AdbModeIndex))
        {
            SyncSegmentState();
        }
    }

    private void SyncSegmentState()
    {
        var selectedStyle = (Style)Application.Current.Resources["SegmentedSelectedStyle"];
        var unselectedStyle = (Style)Application.Current.Resources["SegmentedButtonStyle"];
        AdbBundledButton.Style = ViewModel.AdbModeIndex == 1
            ? unselectedStyle
            : selectedStyle;
        AdbCustomButton.Style = ViewModel.AdbModeIndex == 1
            ? selectedStyle
            : unselectedStyle;
    }
}
