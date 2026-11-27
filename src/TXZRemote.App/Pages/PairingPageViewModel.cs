using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TXZRemote.App.Services;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.Pairing;
using TXZRemote.Infrastructure.Qr;
using Windows.Storage.Streams;

namespace TXZRemote.App.Pages;

public partial class PairingPageViewModel : ObservableObject
{
    private readonly QrCodeService qrCodeService = new();
    private AppSession? session;
    private bool syncing;
    private string pairHost = "";
    private string pairPort = "";
    private string pairCode = "";
    private string connectHost = "";
    private string connectPort = "";
    private string adbCustomPath = "";
    private string pairBlockingReason = "";
    private string connectBlockingReason = "";
    private string pairPreview = "";
    private string connectPreview = "";
    private string qrStateText = "点击“使用二维码配对”生成二维码";
    private string adbSource = "";
    private string adbCurrentPath = "";
    private string adbVersion = "";
    private string adbProblem = "";
    private bool adbMissing;
    private bool busy;
    private bool qrRunning;
    private bool hasQrCode;
    private bool hasQrPayload;
    private int adbModeIndex;
    private bool restartAdbOnLaunch;
    private string qrStatusIcon = "circle";
    private Brush qrStatusBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray);
    private string qrServiceName = "";
    private string qrPassword = "";

    [ObservableProperty]
    public partial BitmapImage? QrImage { get; set; }

    public string PairHost
    {
        get => pairHost;
        set
        {
            if (SetProperty(ref pairHost, value) && !syncing)
            {
                session?.SetPairField(PairingField.PairHost, value);
            }
        }
    }

    public string PairPort
    {
        get => pairPort;
        set
        {
            if (SetProperty(ref pairPort, value) && !syncing)
            {
                session?.SetPairField(PairingField.PairPort, value);
            }
        }
    }

    public string PairCode
    {
        get => pairCode;
        set
        {
            if (SetProperty(ref pairCode, value) && !syncing)
            {
                session?.SetPairField(PairingField.PairCode, value);
            }
        }
    }

    public string ConnectHost
    {
        get => connectHost;
        set
        {
            if (SetProperty(ref connectHost, value) && !syncing)
            {
                session?.SetPairField(PairingField.ConnectHost, value);
            }
        }
    }

    public string ConnectPort
    {
        get => connectPort;
        set
        {
            if (SetProperty(ref connectPort, value) && !syncing)
            {
                session?.SetPairField(PairingField.ConnectPort, value);
            }
        }
    }

    public string AdbCustomPath
    {
        get => adbCustomPath;
        set => SetProperty(ref adbCustomPath, value);
    }

    public int AdbModeIndex
    {
        get => adbModeIndex;
        set
        {
            if (SetProperty(ref adbModeIndex, value))
            {
                OnPropertyChanged(nameof(IsCustomAdb));
            }
        }
    }

    public bool IsCustomAdb => AdbModeIndex == 1;

    public bool RestartAdbOnLaunch
    {
        get => restartAdbOnLaunch;
        set
        {
            if (SetProperty(ref restartAdbOnLaunch, value) && !syncing)
            {
                session?.SetRestartAdbOnLaunch(value);
            }
        }
    }

    public string PairBlockingReason
    {
        get => pairBlockingReason;
        private set
        {
            if (SetProperty(ref pairBlockingReason, value))
            {
                OnPropertyChanged(nameof(CanPair));
                OnPropertyChanged(nameof(HasPairBlockingReason));
            }
        }
    }

    public string ConnectBlockingReason
    {
        get => connectBlockingReason;
        private set
        {
            if (SetProperty(ref connectBlockingReason, value))
            {
                OnPropertyChanged(nameof(CanConnect));
                OnPropertyChanged(nameof(HasConnectBlockingReason));
            }
        }
    }

    public string PairPreview
    {
        get => pairPreview;
        private set => SetProperty(ref pairPreview, value);
    }

    public string ConnectPreview
    {
        get => connectPreview;
        private set => SetProperty(ref connectPreview, value);
    }

    public string QrStateText
    {
        get => qrStateText;
        private set => SetProperty(ref qrStateText, value);
    }

    public string AdbSource
    {
        get => adbSource;
        private set => SetProperty(ref adbSource, value);
    }

    public string AdbCurrentPath
    {
        get => adbCurrentPath;
        private set => SetProperty(ref adbCurrentPath, value);
    }

    public string AdbVersion
    {
        get => adbVersion;
        private set => SetProperty(ref adbVersion, value);
    }

    public string AdbProblem
    {
        get => adbProblem;
        private set
        {
            if (SetProperty(ref adbProblem, value))
            {
                OnPropertyChanged(nameof(HasAdbProblem));
            }
        }
    }

    public bool AdbMissing
    {
        get => adbMissing;
        private set => SetProperty(ref adbMissing, value);
    }

    public bool Busy
    {
        get => busy;
        private set => SetProperty(ref busy, value);
    }

    public bool QrRunning
    {
        get => qrRunning;
        private set
        {
            if (SetProperty(ref qrRunning, value))
            {
                OnPropertyChanged(nameof(CanStartQr));
                OnPropertyChanged(nameof(CanCancelQr));
            }
        }
    }

    public bool HasQrCode
    {
        get => hasQrCode;
        private set => SetProperty(ref hasQrCode, value);
    }

    public bool HasQrPayload
    {
        get => hasQrPayload;
        private set
        {
            if (SetProperty(ref hasQrPayload, value))
            {
                OnPropertyChanged(nameof(HasNoQrPayload));
            }
        }
    }

    public bool HasNoQrPayload => !HasQrPayload;

    public string QrStatusIcon
    {
        get => qrStatusIcon;
        private set => SetProperty(ref qrStatusIcon, value);
    }

    public Brush QrStatusBrush
    {
        get => qrStatusBrush;
        private set => SetProperty(ref qrStatusBrush, value);
    }

    public bool CanPair => PairBlockingReason.Length == 0 && !Busy;

    public bool CanConnect => ConnectBlockingReason.Length == 0 && !Busy;

    public bool HasPairBlockingReason => PairBlockingReason.Length > 0;

    public bool HasConnectBlockingReason => ConnectBlockingReason.Length > 0;

    public bool HasPairPreview => PairPreview.Length > 0;

    public bool HasConnectPreview => ConnectPreview.Length > 0;

    public bool HasAdbProblem => AdbProblem.Length > 0;

    public bool CanStartQr => !Busy && !QrRunning && !AdbMissing;

    public bool CanCancelQr => QrRunning;

    public bool CanUseAdbActions => !Busy && !AdbMissing;

    public string QrServiceName
    {
        get => qrServiceName;
        private set => SetProperty(ref qrServiceName, value);
    }

    public string QrPassword
    {
        get => qrPassword;
        private set => SetProperty(ref qrPassword, value);
    }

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
        var current = session.PairingService.Snapshot();
        syncing = true;
        PairHost = current.PairHost;
        PairPort = current.PairPort;
        PairCode = current.PairCode;
        ConnectHost = current.ConnectHost;
        ConnectPort = current.ConnectPort;
        AdbCustomPath = session.AdbCustomPath;
        AdbModeIndex = session.AdbMode == AdbMode.Custom ? 1 : 0;
        RestartAdbOnLaunch = session.RestartAdbOnLaunch;
        syncing = false;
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

    public async Task ApplyAdbAsync()
    {
        if (session is null)
        {
            return;
        }

        var mode = AdbModeIndex == 1 ? AdbMode.Custom : AdbMode.Bundled;
        await session.ApplyAdbSettingsAsync(mode, AdbCustomPath);
    }

    public async Task RestartAdbAsync()
    {
        if (session is not null)
        {
            await session.RestartAdbAsync();
        }
    }

    public async Task RefreshDevicesAsync()
    {
        if (session is not null)
        {
            await session.RefreshDevicesAsync();
        }
    }

    public async Task DisconnectAllAsync()
    {
        if (session is not null)
        {
            await session.DisconnectAllAsync();
        }
    }

    public async Task PairAsync()
    {
        if (session is not null)
        {
            await session.PairAsync();
        }
    }

    public async Task ConnectAsync()
    {
        if (session is not null)
        {
            await session.ConnectAsync();
        }
    }

    public void StartQrPairing()
    {
        session?.StartQrPairing();
    }

    public void CancelQrPairing()
    {
        session?.CancelQrPairing();
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.Pairing)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.AdbSource)
            or nameof(AppSession.AdbCurrentPath)
            or nameof(AppSession.AdbVersion)
            or nameof(AppSession.AdbOverrideProblem)
            or nameof(AppSession.AdbMissing)
            or nameof(AppSession.AdbModeTitle))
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

        var pairing = session.Pairing;
        syncing = true;
        PairHost = pairing.PairHost;
        PairPort = pairing.PairPort;
        PairCode = pairing.PairCode;
        ConnectHost = pairing.ConnectHost;
        ConnectPort = pairing.ConnectPort;
        AdbCustomPath = session.AdbCustomPath;
        AdbModeIndex = session.AdbMode == AdbMode.Custom ? 1 : 0;
        RestartAdbOnLaunch = session.RestartAdbOnLaunch;
        syncing = false;
        PairBlockingReason = session.PairBlockingReason;
        ConnectBlockingReason = session.ConnectBlockingReason;
        PairPreview = pairing.PairPreview;
        ConnectPreview = pairing.ConnectPreview;
        OnPropertyChanged(nameof(HasPairPreview));
        OnPropertyChanged(nameof(HasConnectPreview));
        AdbSource = session.AdbSource;
        AdbCurrentPath = session.AdbCurrentPath ?? "";
        AdbVersion = session.AdbVersion ?? "";
        AdbProblem = session.AdbOverrideProblem ?? "";
        AdbMissing = session.AdbMissing;
        Busy = session.IsBusy;
        QrRunning = pairing.QrRunning;
        HasQrPayload = pairing.QrPayload is not null;
        QrServiceName = pairing.QrPayload?.ServiceName ?? "";
        QrPassword = pairing.QrPayload?.Password ?? "";
        QrStateText = pairing.QrState.Phase switch
        {
            QrPairingPhase.Idle => "点击“使用二维码配对”生成二维码",
            QrPairingPhase.Waiting => "等待设备扫描二维码",
            QrPairingPhase.Discovered => $"已发现设备 {pairing.QrState.Address}",
            QrPairingPhase.Pairing => "正在建立配对信任",
            QrPairingPhase.Paired => "配对成功，等待连接服务",
            QrPairingPhase.Connecting => "正在连接设备",
            QrPairingPhase.Connected => $"已连接 {pairing.QrState.Address}",
            QrPairingPhase.Failed => pairing.QrState.Message ?? "二维码配对失败",
            _ => ""
        };
        (QrStatusIcon, QrStatusBrush) = pairing.QrState.Phase switch
        {
            QrPairingPhase.Connected => (
                "success",
                (Brush)Application.Current.Resources["SuccessBrush"]),
            QrPairingPhase.Failed => (
                "warning",
                (Brush)Application.Current.Resources["DangerBrush"]),
            QrPairingPhase.Idle => (
                "circle",
                (Brush)Application.Current.Resources["MutedBrush"]),
            _ => (
                "clock",
                (Brush)Application.Current.Resources["AccentBrush"])
        };
        OnPropertyChanged(nameof(QrStatusIcon));
        OnPropertyChanged(nameof(QrStatusBrush));
        OnPropertyChanged(nameof(CanStartQr));
        OnPropertyChanged(nameof(CanCancelQr));
        OnPropertyChanged(nameof(CanUseAdbActions));
        _ = UpdateQrImageAsync(pairing.QrPayload?.StringValue);
    }

    private async Task UpdateQrImageAsync(string? payload)
    {
        if (string.IsNullOrEmpty(payload))
        {
            QrImage = null;
            HasQrCode = false;
            return;
        }

        byte[] png;
        try
        {
            png = qrCodeService.CreatePng(payload);
        }
        catch
        {
            QrImage = null;
            HasQrCode = false;
            return;
        }

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        QrImage = image;
        HasQrCode = true;
    }
}
