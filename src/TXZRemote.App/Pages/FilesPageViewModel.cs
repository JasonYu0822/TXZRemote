using CommunityToolkit.Mvvm.ComponentModel;
using TXZRemote.App.Services;
using TXZRemote.Core.Rf;

namespace TXZRemote.App.Pages;

public partial class FilesPageViewModel : ObservableObject
{
    private AppSession? session;
    private bool busy;
    private bool hasTarget;
    private string userKey = RfRecordCodec.DefaultUserKey;
    private string decodedAudioPath = "";

    [ObservableProperty]
    public partial bool Playing { get; set; }

    [ObservableProperty]
    public partial string PlayError { get; set; } = "";

    public string UserKey
    {
        get => userKey;
        set => SetProperty(ref userKey, value);
    }

    public string DecodedAudioPath
    {
        get => decodedAudioPath;
        private set
        {
            if (SetProperty(ref decodedAudioPath, value))
            {
                OnPropertyChanged(nameof(HasDecodedAudio));
                OnPropertyChanged(nameof(CanPlay));
            }
        }
    }

    public bool Busy
    {
        get => busy;
        private set
        {
            if (SetProperty(ref busy, value))
            {
                NotifyStates();
            }
        }
    }

    public bool HasTarget
    {
        get => hasTarget;
        private set
        {
            if (SetProperty(ref hasTarget, value))
            {
                NotifyStates();
            }
        }
    }

    public bool CanOperate => HasTarget && !Busy;

    public bool CanPlay => DecodedAudioPath.Length > 0 && !Busy;

    public bool HasDecodedAudio => DecodedAudioPath.Length > 0;

    public bool HasPlayError => PlayError.Length > 0;

    public string PlayButtonText => Playing ? "停止播放" : "播放结果";

    public string PlayIcon => Playing ? "pause" : "play";

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }

        session = appSession;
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
    }

    public async Task CaptureScreenshotAsync(string path)
    {
        if (session is null)
        {
            return;
        }

        await session.CaptureScreenshotAsync(path);
        UpdateFromSession();
    }

    public async Task ExportLogAsync(string directory)
    {
        if (session is null)
        {
            return;
        }

        await session.ExportRemoteZipAsync("/sdcard/txz/log", "txz_log", directory);
        UpdateFromSession();
    }

    public async Task ExportRecordingsAsync(string directory)
    {
        if (session is null)
        {
            return;
        }

        await session.ExportRemoteZipAsync("/sdcard/txz/voice", "txz_voice", directory);
        UpdateFromSession();
    }

    public async Task RunCollectionActionAsync(string action)
    {
        if (session is null)
        {
            return;
        }

        var id = action switch
        {
            "enableTXZLog" => TXZRemote.Core.Domain.QuickActionId.EnableTxzLog,
            "enableSaveVoice" => TXZRemote.Core.Domain.QuickActionId.EnableSaveVoice,
            "enableYZSLog" => TXZRemote.Core.Domain.QuickActionId.EnableYzsLog,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        await session.RunQuickActionAsync(id);
    }

    public async Task DecodeRfAsync(string inputPath, string outputPath)
    {
        if (session is null)
        {
            return;
        }

        PlayError = "";
        await session.DecodeRfAsync(inputPath, outputPath, UserKey);
        UpdateFromSession();
    }

    public async Task DeleteRecordingsAsync()
    {
        if (session is null)
        {
            return;
        }

        await session.RunQuickActionAsync(TXZRemote.Core.Domain.QuickActionId.ClearVoice);
        UpdateFromSession();
    }

    public void SetPlaying(bool playing)
    {
        Playing = playing;
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.IsBusy)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.DecodedAudioPath))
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

        Busy = session.IsBusy;
        HasTarget = session.TargetSerial is not null;
        DecodedAudioPath = session.DecodedAudioPath ?? "";
    }

    private void NotifyStates()
    {
        OnPropertyChanged(nameof(CanOperate));
        OnPropertyChanged(nameof(CanPlay));
    }

    partial void OnPlayErrorChanged(string value)
    {
        OnPropertyChanged(nameof(HasPlayError));
    }

    partial void OnPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(PlayIcon));
    }
}
