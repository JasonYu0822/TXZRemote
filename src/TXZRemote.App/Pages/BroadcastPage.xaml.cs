using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;

namespace TXZRemote.App.Pages;

public sealed partial class BroadcastPage : Page
{
    public BroadcastPage()
    {
        InitializeComponent();
    }

    public BroadcastPageViewModel ViewModel { get; } = new();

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

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SendAsync();
    }

    private async void VoiceInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        await ViewModel.SendAsync();
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleFavorite();
    }

    private void HistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text })
        {
            ViewModel.SelectHistory(text);
            HistoryButton.Flyout?.Hide();
        }
    }

    private void BroadcastSendRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 620;
        if (narrow)
        {
            Grid.SetRow(BroadcastSendButtons, 1);
            Grid.SetColumn(BroadcastSendButtons, 0);
            BroadcastSendButtons.Orientation = Orientation.Vertical;
            BroadcastSendButtons.HorizontalAlignment = HorizontalAlignment.Left;
            BroadcastSendRow.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(BroadcastSendButtons, 0);
            Grid.SetColumn(BroadcastSendButtons, 1);
            BroadcastSendButtons.Orientation = Orientation.Horizontal;
            BroadcastSendButtons.HorizontalAlignment = HorizontalAlignment.Left;
            BroadcastSendRow.ColumnDefinitions[1].Width = GridLength.Auto;
        }
    }
}
