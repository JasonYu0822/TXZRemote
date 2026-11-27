using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using Windows.System;
using Windows.UI.Core;

namespace TXZRemote.App.Pages;

public sealed partial class CommandPage : Page
{
    public CommandPage()
    {
        InitializeComponent();
    }

    public CommandPageViewModel ViewModel { get; } = new();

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

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RunAsync();
    }

    private void CommandRunRow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 420;
        if (narrow)
        {
            Grid.SetRow(RunButton, 1);
            Grid.SetColumn(RunButton, 0);
            RunButton.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            Grid.SetRow(RunButton, 0);
            Grid.SetColumn(RunButton, 1);
            RunButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
    }

    private async void CommandInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter ||
            HasModifier(VirtualKey.Control) ||
            HasModifier(VirtualKey.Menu) ||
            HasModifier(VirtualKey.Shift) ||
            !ViewModel.CanRun)
        {
            return;
        }

        e.Handled = true;
        await ViewModel.RunAsync();
    }

    private static bool HasModifier(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) &
            CoreVirtualKeyStates.Down) != 0;

    private async void Sample_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CommandSample sample })
        {
            return;
        }

        if (!sample.RequiresConfirmation)
        {
            await ViewModel.RunSampleAsync(sample.Command);
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "重启设备",
            Content = ViewModel.RebootMessage,
            PrimaryButtonText = "重启",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RunSampleAsync(sample.Command);
        }
    }

    public sealed record CommandSample(
        string Label,
        string Command,
        bool RequiresConfirmation);

    public IReadOnlyList<CommandSample> Samples { get; } = new CommandSample[]
    {
        new("应用包名", "shell pm list packages", false),
        new("前台 Activity", "shell dumpsys activity activities", false),
        new("屏幕尺寸", "shell wm size", false),
        new("系统属性", "shell getprop", false),
        new("最近日志", "shell logcat -d -t 200", false),
        new("重启设备", "reboot", true)
    };
}
