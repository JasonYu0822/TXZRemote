using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Commands;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Logging;
using TXZRemote.Core.Lifecycle;
using TXZRemote.Media.VirtualMic;
using TXZRemote.Media.Mirror;
using TXZRemote.Media.Scrcpy;
using TXZRemote.Core.Settings;
using TXZRemote.Core.Tts;
using TXZRemote.Infrastructure.Adb;
using TXZRemote.Infrastructure.Devices;
using TXZRemote.Infrastructure.DeviceActions;
using TXZRemote.Infrastructure.Location;
using TXZRemote.Infrastructure.Pairing;
using TXZRemote.Infrastructure.Settings;
using TXZRemote.Platform.Resources;

namespace TXZRemote.App.Services;

public partial class AppSession :
    ObservableObject,
    IShutdownParticipant,
    IMicMuteHost,
    IMockLocationHost,
    IVirtualMicHost,
    IMirrorHost,
    IVirtualMicSettingsStore
{
    public const string DefaultBroadcastAction = "com.txznet.txz.invoke";
    public const string DefaultUriTemplate =
        "txznet://com.txznet.txz/comm.asr.startWithRawText";
    public const int LogLimit = 800;

    private readonly IAdbRunner adb;
    private readonly AdbRunner adbConfiguration;
    private readonly SettingsStore settings;
    private readonly DeviceRefreshService deviceRefresh;
    private readonly PairingService pairingService;
    private readonly DispatcherQueue dispatcher;
    private readonly RuntimeResourcePaths resources;
    private readonly IPcmSpeechSynthesizer speechSynthesizer;
    private readonly object logcatSync = new();
    private Task logcatTail = Task.CompletedTask;
    private int pendingLogcat;
    private int busyFlag;
    private bool stopped;
    private string? deviceActionStableKey;
    private bool virtualMicActive;
    private string? virtualMicSerial;
    private bool screenMirrorActive;
    private string? screenMirrorSerial;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? SelectedSerial { get; set; }

    [ObservableProperty]
    public partial string? SelectedStableKey { get; set; }

    [ObservableProperty]
    public partial string? TargetSerial { get; set; }

    [ObservableProperty]
    public partial AdbDevice? TargetDevice { get; set; }

    [ObservableProperty]
    public partial DeviceScreenState ScreenState { get; set; }

    [ObservableProperty]
    public partial bool AdbMissing { get; set; }

    [ObservableProperty]
    public partial string AdbSource { get; set; }

    [ObservableProperty]
    public partial string? AdbVersion { get; set; }

    [ObservableProperty]
    public partial string? AdbOverrideProblem { get; set; }

    [ObservableProperty]
    public partial string? AdbCurrentPath { get; set; }

    [ObservableProperty]
    public partial PairingSnapshot Pairing { get; set; }

    [ObservableProperty]
    public partial Dictionary<string, string> Nicknames { get; set; }

    [ObservableProperty]
    public partial string VoiceText { get; set; }

    [ObservableProperty]
    public partial string BroadcastAction { get; set; }

    [ObservableProperty]
    public partial string UriTemplate { get; set; }

    [ObservableProperty]
    public partial string BroadcastExtraArgs { get; set; }

    [ObservableProperty]
    public partial string FreeCommand { get; set; }

    [ObservableProperty]
    public partial bool ProcessLoading { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ProcessInfo> Processes { get; set; }

    [ObservableProperty]
    public partial string? ProcessesSerial { get; set; }

    [ObservableProperty]
    public partial bool CaptureLogcatOnLog { get; set; }

    [ObservableProperty]
    public partial string? DecodedAudioPath { get; set; }

    public AppSession(
        IAdbRunner adb,
        AdbRunner adbConfiguration,
        SettingsStore settings,
        DeviceRefreshService deviceRefresh,
        PairingService pairingService,
        DispatcherQueue dispatcher,
        IPcmSpeechSynthesizer speechSynthesizer,
        GeocodeService geocode,
        RuntimeResourcePaths resources)
    {
        this.adb = adb;
        this.adbConfiguration = adbConfiguration;
        this.settings = settings;
        this.deviceRefresh = deviceRefresh;
        this.pairingService = pairingService;
        this.dispatcher = dispatcher;
        this.resources = resources;
        this.speechSynthesizer = speechSynthesizer;
        this.Geocode = geocode;

        var current = settings.Current;
        AdbSource = "";
        VoiceText = "";
        BroadcastAction = DefaultBroadcastAction;
        UriTemplate = DefaultUriTemplate;
        BroadcastExtraArgs = "";
        FreeCommand = "";
        Processes = [];
        Nicknames = new Dictionary<string, string>(current.Nicknames);
        CaptureLogcatOnLog = current.CaptureLogcatOnLog;
        VoiceHistory = new ObservableCollection<VoiceHistoryEntry>(current.VoiceHistory);
        AdbSource = adb.SourceName;
        AdbCurrentPath = adb.BinaryPath;
        AdbOverrideProblem = adb.OverrideProblem;

        pairingService.SetField(PairingField.PairHost, current.PairHost);
        pairingService.SetField(PairingField.PairPort, current.PairPort);
        pairingService.SetField(PairingField.ConnectHost, current.ConnectHost);
        pairingService.SetField(PairingField.ConnectPort, current.ConnectPort);
        Pairing = pairingService.Snapshot();
        pairingService.UseBusyGate(AcquireBusy, ReleaseBusy);

        MicMute = new MicMuteService(
            this,
            new MicMuteServiceOptions
            {
                InitialStates = current.MicMuteStates,
                SaveStates = states => settings.Update(value => value with
                {
                    MicMuteStates = new Dictionary<string, StoredMicMuteState>(states)
                })
            });
        MockLocation = new MockLocationService(
            this,
            new MockLocationServiceOptions
            {
                InitialStates = current.MockLocationStates,
                InitialLastPlace = current.MockLocationLastPlace,
                SaveState = (states, lastPlace) => settings.Update(value => value with
                {
                    MockLocationStates =
                        new Dictionary<string, StoredMockLocationState>(states),
                    MockLocationLastPlace = lastPlace
                })
            });

        VirtualMic = new VirtualMicController(
            this,
            new VirtualMicControllerOptions
            {
                JarPath = resources.VirtualMicJarPath,
                SpeechSynthesizer = speechSynthesizer
            });
        VirtualMic.SnapshotChanged += VirtualMic_SnapshotChanged;

        Mirror = new MirrorController(
            this,
            new MirrorControllerOptions
            {
                ServerPath = resources.ScrcpyServerPath,
                SessionFactory = options =>
                {
                    options = options with
                    {
                        OnLog = message => Log(LogLevel.Info, "投屏", message),
                        OnTerminated = message => Log(LogLevel.Error, "投屏结束", message)
                    };
                    return new ScrcpySession(options);
                }
            });
        Mirror.SnapshotChanged += Mirror_SnapshotChanged;
        Mirror.VideoPacketReceived += Mirror_VideoPacketReceived;

        deviceRefresh.Changed += DeviceRefresh_Changed;
        pairingService.Changed += PairingService_Changed;
        pairingService.RefreshRequested += PairingService_RefreshRequested;
    }

    public ObservableCollection<AdbDevice> Devices { get; } = [];

    public ObservableCollection<VoiceHistoryEntry> VoiceHistory { get; }

    public ObservableCollection<LogEntry> Logs { get; } = [];

    public RuntimeResourcePaths Resources => resources;

    public string Name => "应用会话";

    public int Order => 100;

    public TimeSpan Timeout => TimeSpan.FromSeconds(7.5);

    public PairingService PairingService => pairingService;

    public DeviceRefreshService DeviceRefresh => deviceRefresh;

    public MicMuteService MicMute { get; }

    public MockLocationService MockLocation { get; }

    public MicMuteSnapshot MicMuteState => MicMute.Snapshot();

    public MockLocationSnapshot MockLocationState => MockLocation.Snapshot();

    public Task SetMicMuteModeAsync(
        MicMuteMode mode,
        CancellationToken cancellationToken = default) =>
        MicMute.SetModeAsync(mode, cancellationToken);

    public void SetMicMutePackageName(string packageName) =>
        MicMute.SetPackageName(packageName);

    public Task SetMicMuteEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default) =>
        MicMute.SetEnabledAsync(enabled, cancellationToken);

    public Task RefreshMicMuteAsync(
        bool force = false,
        CancellationToken cancellationToken = default) =>
        MicMute.RefreshAsync(force, cancellationToken);

    public Task LoadMicMutePackagesAsync(CancellationToken cancellationToken = default) =>
        MicMute.LoadPackagesAsync(cancellationToken);

    public Task ForceDisableMicMuteAsync(CancellationToken cancellationToken = default) =>
        MicMute.ForceDisableAsync(cancellationToken);

    public VirtualMicController VirtualMic { get; }

    public MirrorController Mirror { get; }

    public MirrorSnapshot MirrorState => Mirror.Snapshot();

    public bool ScreenMirrorActive => screenMirrorActive;

    public bool MirrorControlPreference
    {
        get => settings.Current.ScreenMirrorControlEnabled;
        set
        {
            settings.Update(current => current with
            {
                ScreenMirrorControlEnabled = value
            });
            OnPropertyChanged();
        }
    }

    public VirtualMicSnapshot VirtualMicState => VirtualMic.Snapshot();

    public IReadOnlyList<EdgeTtsVoice> VirtualMicVoices => VirtualMic.Voices;

    public IPcmSpeechSynthesizer SpeechSynthesizer => speechSynthesizer;

    public GeocodeService Geocode { get; }

    public Task AdoptMockLocationAsync(
        MockLocationPlace place,
        MockLocationProvider provider,
        double accuracy)
    {
        MockLocation.Adopt(place, provider, accuracy);
        OnPropertyChanged(nameof(MockLocationState));
        return Task.CompletedTask;
    }

    public Task ApplyMockLocationAsync(
        MockLocationPlace place,
        MockLocationProvider provider,
        double accuracy,
        CancellationToken cancellationToken = default) =>
        MockLocation.ApplyAsync(place, provider, accuracy, cancellationToken);

    public Task UpdateMockLocationAsync(
        MockLocationPlace place,
        MockLocationProvider provider,
        double accuracy,
        CancellationToken cancellationToken = default) =>
        MockLocation.UpdateAsync(place, accuracy, cancellationToken);

    public Task StopMockLocationAsync(CancellationToken cancellationToken = default) =>
        MockLocation.StopAsync(cancellationToken);

    public async Task RestoreMockLocationAsync(CancellationToken cancellationToken = default)
    {
        await MockLocation.StopAsync(cancellationToken);
        OnPropertyChanged(nameof(MockLocationState));
    }

    public void ApplyVirtualMicTarget(string packageName)
    {
        VirtualMic.SetTargetPackage(packageName);
        OnPropertyChanged(nameof(VirtualMicState));
    }

    public void ApplyVirtualMicVoice(string voiceId)
    {
        VirtualMic.SetVoiceIdentifier(voiceId);
        OnPropertyChanged(nameof(VirtualMicState));
    }

    public Task DetectVirtualMicAsync(CancellationToken cancellationToken = default) =>
        VirtualMic.DetectAsync(cancellationToken);

    public Task StartVirtualMicAsync(CancellationToken cancellationToken = default) =>
        VirtualMic.StartAsync(cancellationToken);

    public Task StopVirtualMicAsync(CancellationToken cancellationToken = default) =>
        VirtualMic.StopAsync(cancellationToken);

    public Task ReapplyVirtualMicMixAsync(CancellationToken cancellationToken = default) =>
        VirtualMic.ReapplyMixAsync(cancellationToken);

    public Task<bool> SpeakVirtualMicAsync(
        string text,
        CancellationToken cancellationToken = default) =>
        VirtualMic.SpeakAsync(text, cancellationToken);

    public Task SetVirtualMicIsolationAsync(
        bool enabled,
        CancellationToken cancellationToken = default) =>
        VirtualMic.SetIsolateDeviceMicrophoneAsync(enabled, cancellationToken);

    public Task RestorePendingVirtualMicIsolationAsync(
        CancellationToken cancellationToken = default) =>
        VirtualMic.RestorePendingMicIsolationAsync(cancellationToken);

    public Task RestoreVirtualMicIsolationManuallyAsync(
        CancellationToken cancellationToken = default) =>
        VirtualMic.RestoreMicIsolationManuallyAsync(cancellationToken);

    public bool VirtualMicActive => virtualMicActive;

    public string VirtualMicTargetPackage
    {
        get => settings.Current.VirtualMicTargetPackage;
        set
        {
            settings.Update(current => current with
            {
                VirtualMicTargetPackage = value
            });
            OnPropertyChanged();
        }
    }

    public string VirtualMicVoiceIdentifier
    {
        get => settings.Current.VirtualMicVoiceIdentifier;
        set
        {
            settings.Update(current => current with
            {
                VirtualMicVoiceIdentifier = value
            });
            OnPropertyChanged();
        }
    }

    public bool VirtualMicIsolateDeviceMicrophone
    {
        get => settings.Current.VirtualMicIsolateDeviceMicrophone;
        set
        {
            settings.Update(current => current with
            {
                VirtualMicIsolateDeviceMicrophone = value
            });
            OnPropertyChanged();
        }
    }

    public string? VirtualMicMicIsolationPendingSerial
    {
        get => settings.Current.VirtualMicMicIsolationPendingSerial;
        set
        {
            settings.Update(current => current with
            {
                VirtualMicMicIsolationPendingSerial = value
            });
            OnPropertyChanged();
        }
    }

    IAdbRunner IDeviceActionHost.Adb => adb;

    bool IDeviceActionHost.Busy => IsBusy;

    bool IMicMuteHost.VirtualMicActive => virtualMicActive;

    bool IVirtualMicHost.Busy => IsBusy;

    IAdbRunner IVirtualMicHost.Adb => adb;

    IVirtualMicSettingsStore IVirtualMicHost.Settings => this;

    IReadOnlyList<AdbDevice> IVirtualMicHost.Devices => Devices.ToArray();

    bool IVirtualMicHost.MicMuteCovers(string packageName) => MicMute.Covers(packageName);

    bool IVirtualMicHost.TryAcquireBusy() => AcquireBusy();

    void IVirtualMicHost.SetVirtualMicActive(bool active, string? serial)
    {
        virtualMicActive = active;
        virtualMicSerial = active ? serial : null;
        UpdateSelectionLock();
        Dispatch(() =>
        {
            OnPropertyChanged(nameof(VirtualMicActive));
            OnPropertyChanged(nameof(VirtualMicState));
            RaiseDerived();
        });
    }

    bool IMirrorHost.TryAcquireBusy() => AcquireBusy();

    IAdbRunner IMirrorHost.Adb => adb;

    void IMirrorHost.Log(LogLevel level, string text, string? detail)
    {
        Dispatch(() => Log(level, text, detail));
    }

    void IMirrorHost.SetScreenMirrorActive(bool active, string? serial)
    {
        screenMirrorActive = active;
        screenMirrorSerial = active ? serial : null;
        UpdateSelectionLock();
        Dispatch(() =>
        {
            OnPropertyChanged(nameof(ScreenMirrorActive));
            OnPropertyChanged(nameof(MirrorState));
            RaiseDerived();
        });
    }

    void IMirrorHost.SetMirrorControlPreference(bool enabled) =>
        MirrorControlPreference = enabled;

    private void UpdateSelectionLock()
    {
        var fixedTarget = virtualMicActive
            ? virtualMicSerial
            : screenMirrorActive
                ? screenMirrorSerial
                : null;
        deviceRefresh.SetSelectionContext(
            SelectedStableKey,
            fixedTarget is not null,
            fixedTarget);
    }

    void IVirtualMicHost.Log(LogLevel level, string text, string? detail)
    {
        Dispatch(() => Log(level, text, detail));
    }

    void IVirtualMicHost.Changed()
    {
        Dispatch(() => OnPropertyChanged(nameof(VirtualMicState)));
    }

    void IVirtualMicSettingsStore.SetVirtualMicTargetPackage(string value) =>
        VirtualMicTargetPackage = value;

    void IVirtualMicSettingsStore.SetVirtualMicVoiceIdentifier(string value) =>
        VirtualMicVoiceIdentifier = value;

    void IVirtualMicSettingsStore.SetVirtualMicIsolateDeviceMicrophone(bool value) =>
        VirtualMicIsolateDeviceMicrophone = value;

    void IVirtualMicSettingsStore.SetVirtualMicMicIsolationPendingSerial(string? value) =>
        VirtualMicMicIsolationPendingSerial = value;

    void IDeviceActionHost.Log(LogLevel level, string text, string? detail)
    {
        Dispatch(() => Log(level, text, detail));
    }

    void IDeviceActionHost.Changed()
    {
        Dispatch(() =>
        {
            OnPropertyChanged(nameof(MicMuteState));
            OnPropertyChanged(nameof(MockLocationState));
            RaiseDerived();
        });
    }

    public string DataUri => AdbCommandBuilder.MakeDataUri(
        UriTemplate,
        VoiceText,
        encodeAsPercent: false);

    public string[] BroadcastArgs => AdbCommandBuilder.BroadcastArgs(
        BroadcastAction,
        DataUri,
        BroadcastExtraArgs,
        TargetSerial);

    public string BroadcastPreview => adb.Display(BroadcastArgs);

    public string FreeCommandPreview =>
        string.IsNullOrWhiteSpace(FreeCommand)
            ? ""
            : adb.Display(AdbCommandBuilder.CommandArgsFor(FreeCommand, TargetSerial));

    public string DeviceToolBlockingReason => CommandBlockingRules.DeviceToolReason(
        new DeviceToolState(AdbMissing, IsBusy, SelectedSerial, TargetSerial));

    public string BroadcastBlockingReason
    {
        get
        {
            var reason = CommandBlockingRules.BroadcastReason(new BroadcastBlockingState(
                AdbMissing,
                IsBusy,
                SelectedSerial,
                TargetSerial,
                VoiceText,
                BroadcastAction,
                UriTemplate));
            return reason;
        }
    }

    public string FreeCommandBlockingReason
    {
        get
        {
            var reason = DeviceToolBlockingReason;
            if (reason.Length > 0)
            {
                return reason;
            }

            return string.IsNullOrWhiteSpace(FreeCommand) ? "请输入 ADB 子命令" : "";
        }
    }

    public bool CanSendBroadcast =>
        BroadcastBlockingReason.Length == 0 &&
        !Pairing.Busy;

    public bool CanRunFreeCommand => FreeCommandBlockingReason.Length == 0;

    public string AdbModeTitle => settings.Current.AdbMode == AdbMode.Custom
        ? "指定文件"
        : "随应用提供";

    public AdbMode AdbMode => settings.Current.AdbMode;

    public string AdbCustomPath => settings.Current.AdbCustomPath;

    public bool RestartAdbOnLaunch => settings.Current.RestartAdbOnLaunch;

    public event EventHandler? StateChanged;

    public event EventHandler? TargetChanged;

    public async Task BootstrapAsync(CancellationToken cancellationToken = default)
    {
        AdbVersion = await adb.ReadVersionAsync(cancellationToken);
        AdbSource = adb.SourceName;
        AdbCurrentPath = adb.BinaryPath;
        AdbOverrideProblem = adb.OverrideProblem;
        RaiseDerived();

        if (settings.Current.RestartAdbOnLaunch && adb.BinaryPath is not null)
        {
            await RestartAdbAsync(announce: false, cancellationToken);
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        }

        await RefreshDevicesAsync(cancellationToken);
        deviceRefresh.Start();
    }

    public async Task RefreshDevicesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var snapshot = await deviceRefresh.PollOnceAsync(cancellationToken);
            ApplyDeviceSnapshot(snapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "设备刷新出错", error.Message);
        }
    }

    public void SelectDevice(AdbDevice device)
    {
        if (string.Equals(SelectedSerial, device.Serial, StringComparison.Ordinal))
        {
            return;
        }

        deviceRefresh.SelectDevice(device);
    }

    public void RenameDevice(string serial, string name)
    {
        var device = Devices.FirstOrDefault(
            item => string.Equals(item.Serial, serial, StringComparison.Ordinal));
        if (device is null)
        {
            return;
        }

        var key = AdbDeviceModel.StableKey(device);
        var next = new Dictionary<string, string>(Nicknames);
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            next.Remove(key);
        }
        else
        {
            next[key] = trimmed;
        }

        Nicknames = next;
        settings.Update(value => value with
        {
            Nicknames = new Dictionary<string, string>(next)
        });
        RaiseDerived();
    }

    public string? NicknameFor(AdbDevice device)
    {
        var key = AdbDeviceModel.StableKey(device);
        return Nicknames.TryGetValue(key, out var value) ? value : null;
    }

    public string DisplayName(AdbDevice device)
    {
        var nickname = NicknameFor(device);
        return string.IsNullOrWhiteSpace(nickname)
            ? AdbDeviceModel.DisplayName(device)
            : nickname;
    }

    public void SetVoiceText(string value)
    {
        VoiceText = value;
    }

    public void SetBroadcastAction(string value)
    {
        BroadcastAction = value;
        RaiseDerived();
    }

    public void SetUriTemplate(string value)
    {
        UriTemplate = value;
        RaiseDerived();
    }

    public void SetBroadcastExtraArgs(string value)
    {
        BroadcastExtraArgs = value;
        RaiseDerived();
    }

    public void SetFreeCommand(string value)
    {
        FreeCommand = value;
        OnPropertyChanged(nameof(FreeCommandPreview));
        OnPropertyChanged(nameof(FreeCommandBlockingReason));
        OnPropertyChanged(nameof(CanRunFreeCommand));
    }

    public void SetCaptureLogcatOnLog(bool enabled)
    {
        if (CaptureLogcatOnLog == enabled)
        {
            return;
        }

        CaptureLogcatOnLog = enabled;
        settings.Update(value => value with { CaptureLogcatOnLog = enabled });
    }

    public void SetRestartAdbOnLaunch(bool enabled)
    {
        settings.Update(value => value with { RestartAdbOnLaunch = enabled });
        OnPropertyChanged(nameof(RestartAdbOnLaunch));
        RaiseDerived();
    }

    public async Task ApplyAdbSettingsAsync(
        AdbMode mode,
        string customPath,
        CancellationToken cancellationToken = default)
    {
        adbConfiguration.Configure(mode, customPath);
        settings.Update(value => value with
        {
            AdbMode = mode,
            AdbCustomPath = customPath
        });
        AdbCurrentPath = adb.BinaryPath;
        AdbSource = adb.SourceName;
        AdbOverrideProblem = adb.OverrideProblem;
        AdbVersion = await adb.ReadVersionAsync(cancellationToken);
        OnPropertyChanged(nameof(AdbMode));
        OnPropertyChanged(nameof(AdbCustomPath));
        OnPropertyChanged(nameof(RestartAdbOnLaunch));
        await RefreshDevicesAsync(cancellationToken);
        RaiseDerived();
    }

    public async Task RestartAdbAsync(
        bool announce = true,
        CancellationToken cancellationToken = default)
    {
        if (!AcquireBusy())
        {
            Log(LogLevel.Warning, "无法重启 ADB", "等待当前操作完成");
            return;
        }

        try
        {
            var kill = await adb.RunAsync(
                ["kill-server"],
                TimeSpan.FromSeconds(20),
                cancellationToken);
            var start = await adb.RunAsync(
                ["start-server"],
                TimeSpan.FromSeconds(30),
                cancellationToken);
            if (!start.IsSuccess)
            {
                Log(
                    LogLevel.Error,
                    "重启 ADB 失败",
                    $"{adb.Display(["kill-server"])}\n{kill.Combined}\n"
                    + $"{adb.Display(["start-server"])}\n{start.Combined}");
                return;
            }

            if (announce)
            {
                Log(LogLevel.Success, "ADB 服务已重启", start.Combined);
            }

            await RefreshDevicesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "重启 ADB 出错", error.Message);
        }
        finally
        {
            ReleaseBusy();
        }
    }

    public async Task DisconnectAllAsync(CancellationToken cancellationToken = default)
    {
        if (AdbMissing)
        {
            Log(LogLevel.Warning, "断开未执行", "ADB 不可用，请检查连接环境");
            return;
        }

        await PerformAsync(
            "断开",
            ["disconnect"],
            onSuccess: _ => "已断开全部无线通道",
            refreshDevices: true,
            cancellationToken: cancellationToken);
    }

    public bool AcquireBusy()
    {
        if (Interlocked.CompareExchange(ref busyFlag, 1, 0) != 0)
        {
            return false;
        }

        Dispatch(() =>
        {
            IsBusy = true;
            RaiseDerived();
        });
        return true;
    }

    public void ReleaseBusy()
    {
        if (Interlocked.Exchange(ref busyFlag, 0) == 0)
        {
            return;
        }

        Dispatch(() =>
        {
            IsBusy = false;
            RaiseDerived();
        });
    }

    public void ClearLogs()
    {
        Logs.Clear();
        OnPropertyChanged(nameof(Logs));
    }

    public void Shutdown()
    {
        stopped = true;
        deviceRefresh.Changed -= DeviceRefresh_Changed;
        pairingService.Changed -= PairingService_Changed;
        pairingService.RefreshRequested -= PairingService_RefreshRequested;
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        Shutdown();
        qrPairingCancellation?.Cancel();
        qrPairingCancellation?.Dispose();
        qrPairingCancellation = null;
        var cleanupTasks = new[]
        {
            StopDeviceRefreshForTerminationAsync(cancellationToken),
            StopMirrorForTerminationAsync(cancellationToken),
            StopVirtualMicForTerminationAsync(cancellationToken),
            StopMockLocationForTerminationAsync(cancellationToken),
            StopMicMuteForTerminationAsync(cancellationToken)
        };
        await Task.WhenAll(cleanupTasks);
    }

    private async Task StopDeviceRefreshForTerminationAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await deviceRefresh.StopAsync()
                .WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
        }
        catch
        {
        }
    }

    private async Task StopMirrorForTerminationAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await Mirror.ShutdownAndWaitAsync(cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(6), cancellationToken);
        }
        catch
        {
        }
    }

    private async Task StopVirtualMicForTerminationAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await VirtualMic.ShutdownAndWaitAsync(cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(6.5), cancellationToken);
        }
        catch
        {
        }
    }

    private async Task StopMockLocationForTerminationAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await MockLocation.StopForTerminationAsync(cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
        }
        catch
        {
        }
    }

    private async Task StopMicMuteForTerminationAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            if (MicMute.Active)
            {
                await MicMute.ForceDisableAsync(cancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
            }
        }
        catch
        {
        }
    }

    private void VirtualMic_SnapshotChanged(VirtualMicSnapshot snapshot)
    {
        Dispatch(() =>
        {
            OnPropertyChanged(nameof(VirtualMicState));
            OnPropertyChanged(nameof(VirtualMicActive));
        });
    }

    public Task StartMirrorAsync(CancellationToken cancellationToken = default) =>
        Mirror.StartAsync(cancellationToken);

    public Task StopMirrorAsync(CancellationToken cancellationToken = default) =>
        Mirror.StopAsync(cancellationToken);

    public Task SetMirrorControlEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default) =>
        Mirror.SetControlEnabledAsync(enabled, cancellationToken);

    public void ReportMirrorFirstFrame() => Mirror.ReportFirstFrame();

    public event EventHandler<MirrorVideoPacket>? VideoPacketReceived;

    private void Mirror_SnapshotChanged(MirrorSnapshot snapshot)
    {
        Dispatch(() =>
        {
            OnPropertyChanged(nameof(MirrorState));
            OnPropertyChanged(nameof(ScreenMirrorActive));
        });
    }

    private void Mirror_VideoPacketReceived(MirrorVideoPacket packet)
    {
        VideoPacketReceived?.Invoke(this, packet);
    }

    partial void OnVoiceTextChanged(string value)
    {
        OnPropertyChanged(nameof(DataUri));
        OnPropertyChanged(nameof(BroadcastArgs));
        OnPropertyChanged(nameof(BroadcastPreview));
        OnPropertyChanged(nameof(BroadcastBlockingReason));
        OnPropertyChanged(nameof(CanSendBroadcast));
    }

    partial void OnBroadcastActionChanged(string value) => RaiseDerived();

    partial void OnUriTemplateChanged(string value) => RaiseDerived();

    partial void OnBroadcastExtraArgsChanged(string value) => RaiseDerived();

    partial void OnTargetSerialChanged(string? value)
    {
        OnPropertyChanged(nameof(BroadcastArgs));
        OnPropertyChanged(nameof(BroadcastPreview));
        OnPropertyChanged(nameof(FreeCommandPreview));
        OnPropertyChanged(nameof(FreeCommandBlockingReason));
    }

    partial void OnFreeCommandChanged(string value)
    {
        OnPropertyChanged(nameof(FreeCommandPreview));
        OnPropertyChanged(nameof(FreeCommandBlockingReason));
        OnPropertyChanged(nameof(CanRunFreeCommand));
    }

    partial void OnIsBusyChanged(bool value) => RaiseDerived();

    private void DeviceRefresh_Changed(DeviceRefreshSnapshot snapshot)
    {
        Dispatch(() => ApplyDeviceSnapshot(snapshot));
    }

    private void PairingService_Changed(PairingSnapshot snapshot)
    {
        Dispatch(() =>
        {
            Pairing = snapshot;
            PersistPairingFields();
            RaiseDerived();
        });
    }

    private void PairingService_RefreshRequested()
    {
        Dispatch(() => _ = RefreshDevicesAsync());
    }

    private void ApplyDeviceSnapshot(DeviceRefreshSnapshot snapshot)
    {
        if (stopped)
        {
            return;
        }

        Devices.Clear();
        foreach (var device in snapshot.Devices)
        {
            Devices.Add(device);
        }

        SelectedSerial = snapshot.SelectedSerial;
        SelectedStableKey = snapshot.SelectedStableKey;
        TargetSerial = snapshot.TargetSerial;
        ScreenState = snapshot.ScreenState;
        AdbMissing = snapshot.AdbMissing;
        TargetDevice = snapshot.TargetSerial is null
            ? null
            : snapshot.Devices.FirstOrDefault(
                device => string.Equals(
                    device.Serial,
                    snapshot.TargetSerial,
                    StringComparison.Ordinal));
        var key = TargetDevice is null
            ? null
            : AdbDeviceModel.StableKey(TargetDevice);
        if (!string.Equals(key, deviceActionStableKey, StringComparison.Ordinal))
        {
            deviceActionStableKey = key;
            _ = MicMute.RestoreForTargetAsync();
            MockLocation.RestoreForTarget();
            OnPropertyChanged(nameof(MicMuteState));
            OnPropertyChanged(nameof(MockLocationState));
        }
        TargetChanged?.Invoke(this, EventArgs.Empty);
        RaiseDerived();
    }

    private void PersistPairingFields()
    {
        var snapshot = pairingService.Snapshot();
        settings.Update(value => value with
        {
            PairHost = snapshot.PairHost,
            PairPort = snapshot.PairPort,
            ConnectHost = snapshot.ConnectHost,
            ConnectPort = snapshot.ConnectPort
        });
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(DataUri));
        OnPropertyChanged(nameof(BroadcastArgs));
        OnPropertyChanged(nameof(BroadcastPreview));
        OnPropertyChanged(nameof(FreeCommandPreview));
        OnPropertyChanged(nameof(DeviceToolBlockingReason));
        OnPropertyChanged(nameof(BroadcastBlockingReason));
        OnPropertyChanged(nameof(FreeCommandBlockingReason));
        OnPropertyChanged(nameof(CanSendBroadcast));
        OnPropertyChanged(nameof(CanRunFreeCommand));
        OnPropertyChanged(nameof(AdbModeTitle));
        OnPropertyChanged(nameof(AdbMode));
        OnPropertyChanged(nameof(AdbCustomPath));
        OnPropertyChanged(nameof(RestartAdbOnLaunch));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Dispatch(Action action)
    {
        if (dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        dispatcher.TryEnqueue(() => action());
    }
}
