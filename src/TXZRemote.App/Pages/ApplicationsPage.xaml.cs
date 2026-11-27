using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using Windows.Storage.Pickers;

namespace TXZRemote.App.Pages;

public sealed partial class ApplicationsPage : Page
{
    public ApplicationsPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public ApplicationsPageViewModel ViewModel { get; } = new();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            ViewModel.Attach(context.Session);
            DeviceContext.Attach(context.Session);
            await ViewModel.RefreshAsync(force: false);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApplicationsPageViewModel.SelectedProcess))
        {
            ProcessList.SelectedItem = ViewModel.SelectedProcess;
        }
    }

    private void ProcessList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ViewModel.SelectedProcess = ProcessList.SelectedItem as ProcessInfo;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshAsync(force: true);
    }

    private void ProcessToolbarGrid_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 720;
        if (narrow)
        {
            Grid.SetRow(ProcessToolbarActions, 1);
            Grid.SetColumn(ProcessToolbarActions, 0);
            ProcessToolbarGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(ProcessToolbarActions, 0);
            Grid.SetColumn(ProcessToolbarActions, 1);
            ProcessToolbarGrid.ColumnDefinitions[1].Width = GridLength.Auto;
        }
    }

    private void ProcessActionsRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 620;
        if (narrow)
        {
            Grid.SetRow(ProcessActionsPanel, 1);
            Grid.SetColumn(ProcessActionsPanel, 0);
        }
        else
        {
            Grid.SetRow(ProcessActionsPanel, 0);
            Grid.SetColumn(ProcessActionsPanel, 1);
        }
    }

    private async void InstallApk_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads
        };
        picker.FileTypeFilter.Add(".apk");
        if (App.Instance.MainWindow is MainWindow window)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker,
                WinRT.Interop.WindowNative.GetWindowHandle(window));
        }

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await ViewModel.InstallApkAsync(file.Path);
        }
    }

    private async void Kill_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.KillAsync();
    }

    private async void ForceStop_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ForceStopAsync();
    }

    private async void ClearData_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "清除应用数据",
            Content = $"{ViewModel.SelectedPackage}\n登录状态、本地配置和应用数据将被删除。",
            PrimaryButtonText = "清除数据",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.ClearDataAsync();
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "卸载应用",
            Content = $"{ViewModel.SelectedPackage}\n应用及其数据将从当前设备移除。",
            PrimaryButtonText = "卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.UninstallAsync();
        }
    }
}
