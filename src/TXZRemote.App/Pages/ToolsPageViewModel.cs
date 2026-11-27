using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public partial class ToolsPageViewModel : ObservableObject
{
    private AppSession? session;
    private bool syncing;
    private string callName = "中国移动";
    private string callNumber = "10086";
    private string packageName = "";
    private string? selectedPackage;
    private string statusText = "";
    private string note = "";
    private string error = "";
    private string blockingReason = "";
    private string preview = "";
    private string packagesDescription = "";
    private bool muteEnabled;
    private bool checking;
    private bool packagesLoading;
    private bool selectionLocked;
    private bool active;
    private bool busy;
    private bool hasTarget;
    private bool virtualMicActive;
    private int modeIndex;

    public string CallName
    {
        get => callName;
        set => SetProperty(ref callName, value);
    }

    public string CallNumber
    {
        get => callNumber;
        set
        {
            if (SetProperty(ref callNumber, value))
            {
                OnPropertyChanged(nameof(CanSendIncoming));
            }
        }
    }

    public string PackageName
    {
        get => packageName;
        set
        {
            if (!SetProperty(ref packageName, value))
            {
                return;
            }

            if (!syncing)
            {
                session?.SetMicMutePackageName(value);
            }
            OnPropertyChanged(nameof(CanForceDisable));
        }
    }

    public string? SelectedPackage
    {
        get => selectedPackage;
        set
        {
            if (SetProperty(ref selectedPackage, value) && value is not null && !syncing)
            {
                PackageName = value;
            }
        }
    }

    public bool MuteEnabled
    {
        get => muteEnabled;
        set
        {
            if (!SetProperty(ref muteEnabled, value) || syncing)
            {
                return;
            }

            _ = ToggleMuteAsync(value);
        }
    }

    public int ModeIndex
    {
        get => modeIndex;
        set
        {
            if (!SetProperty(ref modeIndex, value) || syncing)
            {
                return;
            }

            OnPropertyChanged(nameof(ModeIsApp));
            OnPropertyChanged(nameof(ModeIsDevice));
            OnPropertyChanged(nameof(CanForceDisable));
            _ = ApplyModeAsync(value);
        }
    }

    public ObservableCollection<string> Packages { get; } = [];

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string Note
    {
        get => note;
        private set
        {
            if (SetProperty(ref note, value))
            {
                OnPropertyChanged(nameof(HasNote));
            }
        }
    }

    public string Error
    {
        get => error;
        private set
        {
            if (SetProperty(ref error, value))
            {
                OnPropertyChanged(nameof(HasError));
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
            }
        }
    }

    public string Preview
    {
        get => preview;
        private set => SetProperty(ref preview, value);
    }

    public string PackagesDescription
    {
        get => packagesDescription;
        private set => SetProperty(ref packagesDescription, value);
    }

    public bool Checking
    {
        get => checking;
        private set => SetProperty(ref checking, value);
    }

    public bool PackagesLoading
    {
        get => packagesLoading;
        private set => SetProperty(ref packagesLoading, value);
    }

    public bool SelectionLocked
    {
        get => selectionLocked;
        private set
        {
            if (SetProperty(ref selectionLocked, value))
            {
                NotifyStates();
            }
        }
    }

    public bool Active
    {
        get => active;
        private set
        {
            if (SetProperty(ref active, value))
            {
                OnPropertyChanged(nameof(HasStatus));
                OnPropertyChanged(nameof(MuteLabel));
                OnPropertyChanged(nameof(CanToggleMute));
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

    public bool VirtualMicActive
    {
        get => virtualMicActive;
        private set
        {
            if (SetProperty(ref virtualMicActive, value))
            {
                NotifyStates();
            }
        }
    }

    public bool ModeIsApp => ModeIndex == 0;

    public bool ModeIsDevice => ModeIndex == 1;

    public bool CanUseTools => hasTarget && !Busy;

    public bool CanSendIncoming =>
        CanUseTools && !string.IsNullOrWhiteSpace(CallNumber);

    public bool CanLoadPackages => !SelectionLocked && hasTarget;

    public bool CanForceDisable =>
        !Busy &&
        hasTarget &&
        (ModeIsDevice || !string.IsNullOrWhiteSpace(PackageName));

    public bool CanToggleMute => !Busy && (!VirtualMicActive || Active);

    public bool HasNote => Note.Length > 0;

    public bool HasError => Error.Length > 0;

    public bool HasBlockingReason => BlockingReason.Length > 0;

    public bool ShowBlockingReason =>
        HasBlockingReason && !HasError;

    public bool HasStatus => Active && StatusText.Length > 0;

    public string MuteLabel => Active ? "录音已静音" : "静音录音输入";

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        session.PropertyChanged += Session_PropertyChanged;
        UpdateFromSession();
        if (ModeIndex == 0)
        {
            _ = LoadPackagesAsync();
        }
    }

    public void Detach()
    {
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }

        session = null;
        Packages.Clear();
    }

    public async Task SendVehicleAsync(QuickActionId action)
    {
        if (session is not null)
        {
            await session.RunQuickActionAsync(action);
        }
    }

    public async Task SendCallAsync(CallEventKind kind)
    {
        if (session is null)
        {
            return;
        }

        await session.SendCallEventAsync(kind, CallName, CallNumber);
    }

    public async Task RefreshMicMuteAsync()
    {
        if (session is not null)
        {
            await session.RefreshMicMuteAsync(force: true);
        }
    }

    public async Task LoadPackagesAsync()
    {
        if (session is not null && ModeIsApp)
        {
            await session.LoadMicMutePackagesAsync();
        }
    }

    public async Task ForceDisableAsync()
    {
        if (session is not null)
        {
            await session.ForceDisableMicMuteAsync();
        }
    }

    private async Task ToggleMuteAsync(bool enabled)
    {
        if (session is not null)
        {
            await session.SetMicMuteEnabledAsync(enabled);
        }
    }

    private async Task ApplyModeAsync(int index)
    {
        if (session is null)
        {
            return;
        }

        await session.SetMicMuteModeAsync(
            index == 0 ? MicMuteMode.App : MicMuteMode.Device);
        if (index == 0)
        {
            await LoadPackagesAsync();
        }
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.MicMuteState)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.VirtualMicActive))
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

        var snapshot = session.MicMuteState;
        syncing = true;
        ModeIndex = snapshot.Mode == MicMuteMode.App ? 0 : 1;
        PackageName = snapshot.PackageName;
        SelectedPackage = snapshot.PackageName;
        MuteEnabled = snapshot.Active;
        syncing = false;
        Busy = session.IsBusy;
        hasTarget = session.TargetSerial is not null;
        VirtualMicActive = session.VirtualMicActive;
        Active = snapshot.Active;
        Checking = snapshot.Checking;
        PackagesLoading = snapshot.PackagesLoading;
        SelectionLocked = snapshot.SelectionLocked;
        StatusText = snapshot.StatusText;
        Note = snapshot.Note ?? "";
        Error = snapshot.Error ?? "";
        BlockingReason = snapshot.BlockingReason;
        Preview = snapshot.Preview;
        PackagesDescription = snapshot.PackagesDescription;
        Packages.Clear();
        foreach (var package in snapshot.Packages)
        {
            Packages.Add(package);
        }
        NotifyStates();
    }

    private void NotifyStates()
    {
        OnPropertyChanged(nameof(CanUseTools));
        OnPropertyChanged(nameof(CanSendIncoming));
        OnPropertyChanged(nameof(CanLoadPackages));
        OnPropertyChanged(nameof(CanForceDisable));
        OnPropertyChanged(nameof(CanToggleMute));
        OnPropertyChanged(nameof(ShowBlockingReason));
    }
}
