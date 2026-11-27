using CommunityToolkit.Mvvm.ComponentModel;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public partial class CommandPageViewModel : ObservableObject
{
    private AppSession? session;
    private string command = "";
    private string preview = "";
    private string blockingReason = "";
    private bool busy;
    private bool toolBlocked;
    private string targetName = "当前目标";

    public string Command
    {
        get => command;
        set
        {
            if (SetProperty(ref command, value))
            {
                session?.SetFreeCommand(value);
                OnPropertyChanged(nameof(HasPreview));
                OnPropertyChanged(nameof(HasBlockingReason));
            }
        }
    }

    public string Preview
    {
        get => preview;
        private set
        {
            if (SetProperty(ref preview, value))
            {
                OnPropertyChanged(nameof(HasPreview));
            }
        }
    }

    public string BlockingReason
    {
        get => blockingReason;
        private set
        {
            if (SetProperty(ref blockingReason, value))
            {
                OnPropertyChanged(nameof(HasBlockingReason));
                OnPropertyChanged(nameof(CanRun));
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
                OnPropertyChanged(nameof(CanRun));
                OnPropertyChanged(nameof(CanRunSample));
            }
        }
    }

    public string TargetName
    {
        get => targetName;
        private set => SetProperty(ref targetName, value);
    }

    public bool HasPreview => Preview.Length > 0;

    public bool HasBlockingReason =>
        !CanRun && Command.Trim().Length > 0 && BlockingReason.Length > 0;

    public bool CanRun =>
        !Busy &&
        Command.Trim().Length > 0 &&
        BlockingReason.Length == 0;

    public bool CanRunSample => !toolBlocked;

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
        Command = session.FreeCommand;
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

    public async Task RunAsync()
    {
        if (session is null || !CanRun)
        {
            return;
        }

        await session.RunFreeCommandAsync();
        UpdateFromSession();
    }

    public async Task RunSampleAsync(string value)
    {
        if (session is null)
        {
            return;
        }

        Command = value;
        await RunAsync();
    }

    public string RebootMessage =>
        $"{TargetName}\n重启将中断正在运行的应用与调试会话。";

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.FreeCommand)
            or nameof(AppSession.FreeCommandPreview)
            or nameof(AppSession.FreeCommandBlockingReason)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.Nicknames))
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

        if (session.FreeCommand != Command)
        {
            command = session.FreeCommand;
            OnPropertyChanged(nameof(Command));
        }

        Preview = session.FreeCommandPreview;
        BlockingReason = session.FreeCommandBlockingReason;
        Busy = session.IsBusy;
        toolBlocked = session.DeviceToolBlockingReason.Length > 0;
        TargetName = session.TargetDevice is { } device
            ? session.DisplayName(device)
            : "当前目标";
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(CanRunSample));
        OnPropertyChanged(nameof(HasBlockingReason));
        OnPropertyChanged(nameof(RebootMessage));
    }
}
