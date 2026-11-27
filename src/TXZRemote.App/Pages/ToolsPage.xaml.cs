using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public sealed partial class ToolsPage : Page
{
    public ToolsPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ToolsPageViewModel ViewModel { get; } = new();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            ViewModel.Attach(context.Session);
            DeviceContext.Attach(context.Session);
            SyncSegmentState();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private async void ReverseStart_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendVehicleAsync(QuickActionId.EnterReverse);

    private async void ReverseStop_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendVehicleAsync(QuickActionId.QuitReverse);

    private async void DebugPage_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendVehicleAsync(QuickActionId.OpenDebugPage);

    private async void Incoming_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendCallAsync(CallEventKind.Incoming);

    private async void MakeCall_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendCallAsync(CallEventKind.MakeCall);

    private async void Offhook_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendCallAsync(CallEventKind.Offhook);

    private async void Idle_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SendCallAsync(CallEventKind.Idle);

    private async void RefreshPackages_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.LoadPackagesAsync();

    private async void RefreshMicMute_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshMicMuteAsync();

    private async void ForceRestore_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.ForceDisableAsync();

    private void MuteApp_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ModeIndex = 0;
    }

    private void MuteDevice_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ModeIndex = 1;
    }

    private void SyncSegmentStateCore()
    {
        var selectedStyle = (Style)Application.Current.Resources["SegmentedSelectedStyle"];
        var unselectedStyle = (Style)Application.Current.Resources["SegmentedButtonStyle"];
        MuteAppButton.Style = ViewModel.ModeIndex == 1
            ? unselectedStyle
            : selectedStyle;
        MuteDeviceButton.Style = ViewModel.ModeIndex == 1
            ? selectedStyle
            : unselectedStyle;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolsPageViewModel.ModeIndex))
        {
            SyncSegmentState();
        }
    }

    private void SyncSegmentState()
    {
        SyncSegmentStateCore();
    }

    private void EventsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 660;
        if (narrow)
        {
            Grid.SetRow(CallCard, 1);
            Grid.SetColumn(CallCard, 0);
            EventsGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(CallCard, 0);
            Grid.SetColumn(CallCard, 1);
            EventsGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private void MuteOptionsRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 480;
        if (narrow)
        {
            Grid.SetRow(MuteScopePanel, 1);
            Grid.SetColumn(MuteScopePanel, 0);
        }
        else
        {
            Grid.SetRow(MuteScopePanel, 0);
            Grid.SetColumn(MuteScopePanel, 1);
        }
    }

    private void PackageRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 560;
        if (narrow)
        {
            Grid.SetRow(PackageCombo, 1);
            Grid.SetColumn(PackageCombo, 0);
            Grid.SetColumnSpan(PackageCombo, 2);
        }
        else
        {
            Grid.SetRow(PackageCombo, 0);
            Grid.SetColumn(PackageCombo, 1);
            Grid.SetColumnSpan(PackageCombo, 1);
        }
    }
}
