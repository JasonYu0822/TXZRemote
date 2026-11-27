using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using NAudio.Wave;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Tts;
using MediaVirtualMicPhase = TXZRemote.Media.VirtualMic.VirtualMicPhase;

namespace TXZRemote.App.Pages;

public sealed record VoiceOption(string Id, string Label);

public partial class VirtualMicPageViewModel : ObservableObject
{
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private AppSession? session;
    private bool syncing;
    private string targetPackage = "";
    private string statusText = "";
    private string statusDetail = "";
    private string lastError = "";
    private string routingText = "";
    private string capabilitySummary = "";
    private string targetUidText = "";
    private string pendingSerial = "";
    private string isolationError = "";
    private string localError = "";
    private string speechText = "";
    private string sentAudioText = "";
    private VoiceOption? selectedVoice;
    private Brush statusBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray);
    private Brush routingBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray);
    private bool canDetect;
    private bool canStart;
    private bool canStop;
    private bool canSpeak;
    private bool canReapplyMix;
    private bool canToggleIsolation;
    private bool canEditTarget;
    private bool isSynthesizing;
    private bool isReapplyingMix;
    private bool isTogglingIsolation;
    private bool isTransitioning;
    private bool isolateDeviceMicrophone;
    private bool micIsolationActive;
    private bool isStreaming;
    private bool hasRouting;
    private bool hasCapabilities;
    private bool capabilityOpen;
    private bool previewBusy;
    private bool micMuteCovers;
    private MemoryStream? previewStream;
    private RawSourceWaveStream? previewSource;
    private WaveOut? previewOutput;

    public ObservableCollection<VoiceOption> Voices { get; } = [];

    [ObservableProperty]
    public partial bool IsPreviewing { get; set; }

    public string TargetPackage
    {
        get => targetPackage;
        set
        {
            if (SetProperty(ref targetPackage, value) && !syncing)
            {
                session?.ApplyVirtualMicTarget(value);
            }
        }
    }

    public string SpeechText
    {
        get => speechText;
        set
        {
            if (SetProperty(ref speechText, value))
            {
                session?.SetVoiceText(value);
                OnPropertyChanged(nameof(CanSpeakCurrent));
            }
        }
    }

    public VoiceOption? SelectedVoice
    {
        get => selectedVoice;
        set
        {
            if (SetProperty(ref selectedVoice, value) && !syncing && value is not null)
            {
                session?.ApplyVirtualMicVoice(value.Id);
            }
        }
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string StatusDetail
    {
        get => statusDetail;
        private set
        {
            if (SetProperty(ref statusDetail, value))
            {
                OnPropertyChanged(nameof(ShowStatusDetail));
            }
        }
    }

    public string LastError
    {
        get => lastError;
        private set
        {
            if (SetProperty(ref lastError, value))
            {
                OnPropertyChanged(nameof(HasLastError));
                OnPropertyChanged(nameof(ShowStatusDetail));
            }
        }
    }

    public string RoutingText
    {
        get => routingText;
        private set => SetProperty(ref routingText, value);
    }

    public string CapabilitySummary
    {
        get => capabilitySummary;
        private set => SetProperty(ref capabilitySummary, value);
    }

    public string TargetUidText
    {
        get => targetUidText;
        private set => SetProperty(ref targetUidText, value);
    }

    public string PendingSerial
    {
        get => pendingSerial;
        private set
        {
            if (SetProperty(ref pendingSerial, value))
            {
                OnPropertyChanged(nameof(HasPendingIsolation));
                OnPropertyChanged(nameof(ShowPendingIsolationCard));
            }
        }
    }

    public string IsolationError
    {
        get => isolationError;
        private set
        {
            if (SetProperty(ref isolationError, value))
            {
                OnPropertyChanged(nameof(HasIsolationError));
            }
        }
    }

    public string LocalError
    {
        get => localError;
        private set
        {
            if (SetProperty(ref localError, value))
            {
                OnPropertyChanged(nameof(HasLocalError));
            }
        }
    }

    public string SentAudioText
    {
        get => sentAudioText;
        private set
        {
            if (SetProperty(ref sentAudioText, value))
            {
                OnPropertyChanged(nameof(HasSentAudio));
            }
        }
    }

    public Brush StatusBrush
    {
        get => statusBrush;
        private set => SetProperty(ref statusBrush, value);
    }

    public Brush RoutingBrush
    {
        get => routingBrush;
        private set => SetProperty(ref routingBrush, value);
    }

    public bool CanDetect
    {
        get => canDetect;
        private set => SetProperty(ref canDetect, value);
    }

    public bool CanStart
    {
        get => canStart;
        private set => SetProperty(ref canStart, value);
    }

    public bool CanStop
    {
        get => canStop;
        private set
        {
            if (SetProperty(ref canStop, value))
            {
                OnPropertyChanged(nameof(ShowStartButton));
                OnPropertyChanged(nameof(ShowStopButton));
            }
        }
    }

    public bool CanSpeak
    {
        get => canSpeak;
        private set
        {
            if (SetProperty(ref canSpeak, value))
            {
                OnPropertyChanged(nameof(CanSpeakCurrent));
            }
        }
    }

    public bool CanReapplyMix
    {
        get => canReapplyMix;
        private set => SetProperty(ref canReapplyMix, value);
    }

    public bool CanToggleIsolation
    {
        get => canToggleIsolation;
        private set => SetProperty(ref canToggleIsolation, value);
    }

    public bool CanEditTarget
    {
        get => canEditTarget;
        private set => SetProperty(ref canEditTarget, value);
    }

    public bool IsSynthesizing
    {
        get => isSynthesizing;
        private set
        {
            if (SetProperty(ref isSynthesizing, value))
            {
                OnPropertyChanged(nameof(CanSpeakCurrent));
            }
        }
    }

    public bool IsReapplyingMix
    {
        get => isReapplyingMix;
        private set => SetProperty(ref isReapplyingMix, value);
    }

    public bool IsTogglingIsolation
    {
        get => isTogglingIsolation;
        private set => SetProperty(ref isTogglingIsolation, value);
    }

    public bool IsTransitioning
    {
        get => isTransitioning;
        private set => SetProperty(ref isTransitioning, value);
    }

    public bool IsolateDeviceMicrophone
    {
        get => isolateDeviceMicrophone;
        set
        {
            if (!SetProperty(ref isolateDeviceMicrophone, value) || syncing)
            {
                return;
            }

            _ = session?.SetVirtualMicIsolationAsync(value);
        }
    }

    public bool MicIsolationActive
    {
        get => micIsolationActive;
        private set => SetProperty(ref micIsolationActive, value);
    }

    public bool IsStreaming
    {
        get => isStreaming;
        private set
        {
            if (SetProperty(ref isStreaming, value))
            {
                OnPropertyChanged(nameof(ShowPendingIsolationCard));
            }
        }
    }

    public bool HasRouting
    {
        get => hasRouting;
        private set => SetProperty(ref hasRouting, value);
    }

    public bool HasCapabilities
    {
        get => hasCapabilities;
        private set
        {
            if (SetProperty(ref hasCapabilities, value))
            {
                OnPropertyChanged(nameof(ShowCapabilities));
            }
        }
    }

    public bool CapabilityOpen
    {
        get => capabilityOpen;
        set
        {
            if (SetProperty(ref capabilityOpen, value))
            {
                OnPropertyChanged(nameof(ShowCapabilities));
            }
        }
    }

    public bool PreviewBusy
    {
        get => previewBusy;
        private set => SetProperty(ref previewBusy, value);
    }

    public bool MicMuteCovers
    {
        get => micMuteCovers;
        private set => SetProperty(ref micMuteCovers, value);
    }

    public bool HasPendingIsolation => PendingSerial.Length > 0;

    public bool ShowPendingIsolationCard => HasPendingIsolation && !IsStreaming;

    public bool HasIsolationError => IsolationError.Length > 0;

    public bool HasLocalError => LocalError.Length > 0;

    public bool HasLastError => LastError.Length > 0;

    public bool ShowStatusDetail =>
        StatusDetail.Length > 0 &&
        StatusDetail != StatusText &&
        StatusDetail != LastError &&
        !HasLastError;

    public bool ShowStartButton => !CanStop;

    public bool ShowStopButton => CanStop;

    public bool CanSpeakCurrent =>
        CanSpeak &&
        !IsSynthesizing &&
        !string.IsNullOrWhiteSpace(SpeechText);

    public bool HasSentAudio => SentAudioText.Length > 0;

    public bool ShowCapabilities => HasCapabilities && CapabilityOpen;

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        session.PropertyChanged += Session_PropertyChanged;
        foreach (var voice in session.VirtualMicVoices)
        {
            Voices.Add(new VoiceOption(
                voice.Id,
                $"{voice.Name}（{voice.Gender}，{voice.Style}）"));
        }

        UpdateFromSession();
    }

    public void Detach()
    {
        StopPreview();
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }

        session = null;
        Voices.Clear();
    }

    public async Task DetectAsync()
    {
        LocalError = "";
        if (session is not null)
        {
            await session.DetectVirtualMicAsync();
        }
    }

    public async Task StartAsync()
    {
        LocalError = "";
        if (session is not null)
        {
            await session.StartVirtualMicAsync();
        }
    }

    public async Task StopAsync()
    {
        if (session is not null)
        {
            await session.StopVirtualMicAsync();
        }
    }

    public async Task SpeakAsync()
    {
        var text = SpeechText.Trim();
        if (text.Length == 0)
        {
            LocalError = "请输入语音文本";
            return;
        }

        if (session is null)
        {
            return;
        }

        LocalError = "";
        await session.SpeakVirtualMicAsync(text);
    }

    public async Task PreviewAsync()
    {
        var text = SpeechText.Trim();
        if (text.Length == 0)
        {
            LocalError = "请输入语音文本";
            return;
        }

        if (session is null || SelectedVoice is null)
        {
            return;
        }

        LocalError = "";
        PreviewBusy = true;
        StopPreview();
        try
        {
            var pcm = await session.SpeechSynthesizer.SynthesizePcm16Async(
                text,
                SelectedVoice.Id,
                CancellationToken.None);
            var bytes = new byte[pcm.Length * 2];
            Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
            previewStream = new MemoryStream(bytes, writable: false);
            previewSource = new RawSourceWaveStream(
                previewStream,
                new WaveFormat(48_000, 16, 1));
            previewOutput = new WaveOut();
            previewOutput.Init(previewSource);
            previewOutput.PlaybackStopped += PreviewOutput_PlaybackStopped;
            IsPreviewing = true;
            previewOutput.Play();
        }
        catch (Exception error)
        {
            LocalError = error.Message;
            StopPreview();
        }
        finally
        {
            PreviewBusy = false;
        }
    }

    public async Task ReapplyMixAsync()
    {
        if (session is not null)
        {
            await session.ReapplyVirtualMicMixAsync();
        }
    }

    public async Task RestoreIsolationAsync()
    {
        if (session is not null)
        {
            await session.RestoreVirtualMicIsolationManuallyAsync();
        }
    }

    private void PreviewOutput_PlaybackStopped(object? sender, StoppedEventArgs e)
    {
        dispatcher.TryEnqueue(() =>
        {
            if (e.Exception is not null)
            {
                LocalError = e.Exception.Message;
            }
            StopPreview();
        });
    }

    private void StopPreview()
    {
        if (previewOutput is not null)
        {
            previewOutput.PlaybackStopped -= PreviewOutput_PlaybackStopped;
            previewOutput.Stop();
            previewOutput.Dispose();
            previewOutput = null;
        }

        previewSource?.Dispose();
        previewSource = null;
        previewStream?.Dispose();
        previewStream = null;
        IsPreviewing = false;
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.VirtualMicState)
            or nameof(AppSession.MicMuteState)
            or nameof(AppSession.VoiceText)
            or nameof(AppSession.TargetSerial))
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

        var snapshot = session.VirtualMicState;
        syncing = true;
        TargetPackage = snapshot.TargetPackage;
        VoiceOption? voice = Voices.FirstOrDefault(
            option => string.Equals(
                option.Id,
                snapshot.SelectedVoiceIdentifier,
                StringComparison.Ordinal));
        if (voice is not null)
        {
            SelectedVoice = voice;
        }
        else if (Voices.Count > 0)
        {
            SelectedVoice ??= Voices[0];
        }
        if (SpeechText != session.VoiceText)
        {
            speechText = session.VoiceText;
            OnPropertyChanged(nameof(SpeechText));
        }
        IsolateDeviceMicrophone = snapshot.IsolateDeviceMicrophone;
        syncing = false;

        StatusText = snapshot.StatusText;
        StatusDetail = snapshot.StatusDetail;
        LastError = snapshot.LastError ?? "";
        RoutingText = snapshot.RoutingText;
        CapabilitySummary = snapshot.CapabilitySummary;
        TargetUidText = snapshot.TargetUidText;
        PendingSerial = snapshot.MicIsolationPendingSerial ?? "";
        IsolationError = snapshot.MicIsolationError ?? "";
        CanDetect = snapshot.CanDetect;
        CanStart = snapshot.CanStart;
        CanStop = snapshot.CanStop;
        CanSpeak = snapshot.CanSpeak;
        CanReapplyMix = snapshot.CanReapplyMix;
        CanToggleIsolation = snapshot.CanToggleMicIsolation;
        CanEditTarget = snapshot.Phase is not (
            MediaVirtualMicPhase.Streaming or
            MediaVirtualMicPhase.Checking or
            MediaVirtualMicPhase.Starting or
            MediaVirtualMicPhase.Stopping);
        IsSynthesizing = snapshot.IsSynthesizing;
        IsReapplyingMix = snapshot.IsReapplyingMix;
        IsTogglingIsolation = snapshot.IsTogglingMicIsolation;
        IsTransitioning = snapshot.Phase is
            MediaVirtualMicPhase.Checking or
            MediaVirtualMicPhase.Starting or
            MediaVirtualMicPhase.Stopping;
        MicIsolationActive = snapshot.MicIsolationActive;
        IsStreaming = snapshot.Phase == MediaVirtualMicPhase.Streaming;
        HasRouting = snapshot.Phase == MediaVirtualMicPhase.Streaming ||
            snapshot.IsReapplyingMix;
        HasCapabilities = snapshot.Capabilities is not null;
        SentAudioText = snapshot.Capabilities is null
            ? ""
            : $"已注入 {snapshot.SentAudioSeconds:F1} 秒";
        StatusBrush = StatusBrushFor(snapshot.Phase);
        RoutingBrush = RoutingBrushFor(snapshot.RoutingState.Kind, snapshot.RoutingState.Active);
        MicMuteCovers = session.MicMuteState.Active &&
            (session.MicMuteState.AppliedMode == MicMuteMode.Device ||
             session.MicMuteState.AppliedPackage is null ||
             string.Equals(
                 session.MicMuteState.AppliedPackage,
                 snapshot.TargetPackage,
                 StringComparison.Ordinal));
    }

    private static Brush StatusBrushFor(MediaVirtualMicPhase phase)
    {
        var key = phase switch
        {
            MediaVirtualMicPhase.Streaming => "SuccessBrush",
            MediaVirtualMicPhase.Failed => "DangerBrush",
            MediaVirtualMicPhase.Checking or
                MediaVirtualMicPhase.Starting or
                MediaVirtualMicPhase.Stopping => "WarningBrush",
            _ => "MutedBrush"
        };
        return (Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];
    }

    private static Brush RoutingBrushFor(
        VirtualMicRoutingKind kind,
        bool active)
    {
        var key = kind switch
        {
            VirtualMicRoutingKind.Submix =>
                active ? "SuccessBrush" : "WarningBrush",
            VirtualMicRoutingKind.Physical => "WarningBrush",
            _ => "MutedBrush"
        };
        return (Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];
    }
}
