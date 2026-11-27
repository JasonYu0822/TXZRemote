using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NAudio.Wave;
using TXZRemote.App.Services;
using TXZRemote.Infrastructure.Files;
using Windows.Storage.Pickers;

namespace TXZRemote.App.Pages;

public sealed partial class FilesPage : Page
{
    private WaveOut? player;
    private AudioFileReader? reader;

    public FilesPage()
    {
        InitializeComponent();
    }

    public FilesPageViewModel ViewModel { get; } = new();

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
        StopPlayback();
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedFileName = $"screenshot_{FileSupport.Timestamp()}",
            SuggestedStartLocation = PickerLocationId.PicturesLibrary
        };
        picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
        Initialize(picker);
        var file = await picker.PickSaveFileAsync();
        if (file is not null)
        {
            await ViewModel.CaptureScreenshotAsync(file.Path);
        }
    }

    private async void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var directory = await PickFolderAsync();
        if (directory is not null)
        {
            await ViewModel.ExportLogAsync(directory);
        }
    }

    private async void ExportRecordings_Click(object sender, RoutedEventArgs e)
    {
        var directory = await PickFolderAsync();
        if (directory is not null)
        {
            await ViewModel.ExportRecordingsAsync(directory);
        }
    }

    private void RfActionsGrid_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 650;
        if (narrow)
        {
            Grid.SetRow(RfActionButtons, 1);
            Grid.SetColumn(RfActionButtons, 0);
            RfActionsGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
        else
        {
            Grid.SetRow(RfActionButtons, 0);
            Grid.SetColumn(RfActionButtons, 1);
            RfActionsGrid.ColumnDefinitions[1].Width = GridLength.Auto;
        }
    }

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads
        };
        picker.FileTypeFilter.Add("*");
        Initialize(picker);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private static void Initialize(object picker)
    {
        if (App.Instance.MainWindow is MainWindow window)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker,
                WinRT.Interop.WindowNative.GetWindowHandle(window));
        }
    }

    private async void EnableTxzLog_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RunCollectionActionAsync("enableTXZLog");

    private async void EnableVoice_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RunCollectionActionAsync("enableSaveVoice");

    private async void EnableYzsLog_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RunCollectionActionAsync("enableYZSLog");

    private async void DecodeRf_Click(object sender, RoutedEventArgs e)
    {
        var open = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        open.FileTypeFilter.Add(".rf");
        Initialize(open);
        var input = await open.PickSingleFileAsync();
        if (input is null)
        {
            return;
        }

        var save = new FileSavePicker
        {
            SuggestedFileName = $"{Path.GetFileNameWithoutExtension(input.Name)}.wav",
            SuggestedStartLocation = PickerLocationId.MusicLibrary
        };
        save.FileTypeChoices.Add("WAV 音频", new List<string> { ".wav" });
        Initialize(save);
        var output = await save.PickSaveFileAsync();
        if (output is not null)
        {
            await ViewModel.DecodeRfAsync(input.Path, output.Path);
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Playing)
        {
            StopPlayback();
            return;
        }

        if (string.IsNullOrEmpty(ViewModel.DecodedAudioPath))
        {
            return;
        }

        try
        {
            reader = new AudioFileReader(ViewModel.DecodedAudioPath);
            player = new WaveOut();
            player.Init(reader);
            player.PlaybackStopped += Player_PlaybackStopped;
            player.Play();
            ViewModel.PlayError = "";
            ViewModel.SetPlaying(true);
        }
        catch (Exception error)
        {
            ViewModel.PlayError = error.Message;
            StopPlayback();
        }
    }

    private void Player_PlaybackStopped(object? sender, StoppedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.Exception is not null)
            {
                ViewModel.PlayError = e.Exception.Message;
            }
            StopPlayback();
        });
    }

    private void StopPlayback()
    {
        if (player is not null)
        {
            player.PlaybackStopped -= Player_PlaybackStopped;
            player.Stop();
            player.Dispose();
            player = null;
        }

        reader?.Dispose();
        reader = null;
        ViewModel.SetPlaying(false);
    }

    private async void DeleteRecordings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "删除设备录音",
            Content = "将删除 /sdcard/txz/voice 中的录音，此操作无法撤销。",
            PrimaryButtonText = "删除录音",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteRecordingsAsync();
        }
    }
}
