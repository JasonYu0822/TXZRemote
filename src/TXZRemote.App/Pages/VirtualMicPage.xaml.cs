using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;

namespace TXZRemote.App.Pages;

public sealed partial class VirtualMicPage : Page
{
    public VirtualMicPage()
    {
        InitializeComponent();
    }

    public VirtualMicPageViewModel ViewModel { get; } = new();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            ViewModel.Attach(context.Session);
            DeviceContext.Attach(context.Session);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private async void Detect_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.DetectAsync();

    private async void Start_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.StartAsync();

    private async void Stop_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.StopAsync();

    private async void Speak_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.SpeakAsync();

    private async void Preview_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.PreviewAsync();

    private async void Reapply_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.ReapplyMixAsync();

    private async void RestoreIsolation_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RestoreIsolationAsync();

    private async void SpeechInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || !ViewModel.CanSpeakCurrent)
        {
            return;
        }

        e.Handled = true;
        await ViewModel.SpeakAsync();
    }

    private void SessionRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SetAdaptiveRow(SessionRow, SessionButtons, e.NewSize.Width < 620);
    }

    private void SpeakRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SetAdaptiveRow(SpeakRow, SpeakButton, e.NewSize.Width < 620);
    }

    private void DetailsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 660;
        if (narrow)
        {
            Grid.SetRow(CapabilityCard, 1);
            Grid.SetColumn(CapabilityCard, 0);
            DetailsGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(CapabilityCard, 0);
            Grid.SetColumn(CapabilityCard, 1);
            DetailsGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private static void SetAdaptiveRow(Grid grid, FrameworkElement action, bool narrow)
    {
        if (narrow)
        {
            Grid.SetRow(action, 1);
            Grid.SetColumn(action, 0);
            grid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(action, 0);
            Grid.SetColumn(action, 1);
            grid.ColumnDefinitions[1].Width = GridLength.Auto;
        }
    }
}
