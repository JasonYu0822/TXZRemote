using TXZRemote.Core.Domain;
using TXZRemote.Media.VirtualMic;
using Xunit;

namespace TXZRemote.Media.Tests.VirtualMic;

public sealed class VirtualMicControllerTests
{
    [Fact]
    public async Task DetectAndStartTransitionToStreaming()
    {
        var harness = new ControllerHarness();

        await harness.Controller.DetectAsync();
        Assert.Equal(
            VirtualMicPhase.Ready,
            harness.Controller.Phase);

        await harness.Controller.StartAsync();

        Assert.Equal(
            VirtualMicPhase.Streaming,
            harness.Controller.Phase);
        Assert.True(harness.Host.Active);
        Assert.Equal("S", harness.Host.ActiveSerial);
        Assert.Equal(1, harness.FirstSession.StartCalls);
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.Contains("force-stop")));
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.Contains("resolve-activity")));
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.Contains("ps")));

        await harness.Controller.StopAsync();
        Assert.Equal(VirtualMicPhase.Idle, harness.Controller.Phase);
        Assert.False(harness.Host.Active);
    }

    [Fact]
    public async Task SessionStartFailureMarksFailedAndStopsSession()
    {
        var harness = new ControllerHarness(
            startException: new InvalidOperationException("helper failed"));

        await harness.Controller.DetectAsync();
        await harness.Controller.StartAsync();

        Assert.Equal(VirtualMicPhase.Failed, harness.Controller.Phase);
        Assert.Equal(
            "helper failed",
            harness.Controller.Snapshot().PhaseMessage);
        Assert.True(harness.FirstSession.StopCalls > 0);
        Assert.False(harness.Host.Active);
    }

    [Fact]
    public async Task ReapplyMixStopsOldSessionAndStartsReplacement()
    {
        var harness = new ControllerHarness(withReplacement: true);

        await harness.Controller.DetectAsync();
        await harness.Controller.StartAsync();
        await harness.Controller.ReapplyMixAsync();

        Assert.Equal(
            VirtualMicPhase.Streaming,
            harness.Controller.Phase);
        Assert.True(harness.FirstSession.StopCalls > 0);
        Assert.Equal(1, harness.SecondSession!.StartCalls);
        Assert.True(harness.Host.Active);
        await harness.Controller.StopAsync();
    }

    [Fact]
    public async Task SpeakUsesSynthesizerAndWrapsLeadAndTailPcm()
    {
        var harness = new ControllerHarness();
        harness.Synthesizer.Samples = Enumerable
            .Repeat((short)7, 480)
            .ToArray();

        await harness.Controller.DetectAsync();
        await harness.Controller.StartAsync();
        var sent = await harness.Controller.SpeakAsync("hello");

        Assert.True(sent);
        Assert.Single(harness.FirstSession.Enqueued);
        Assert.Equal(
            48_000 * 120 / 1_000 +
            480 +
            48_000 * 300 / 1_000,
            harness.FirstSession.Enqueued[0].Length);
        Assert.Equal(480, harness.FirstSession.Enqueued[0]
            .Skip(48_000 * 120 / 1_000)
            .Take(480)
            .Count(value => value == 7));
        Assert.True(
            harness.Controller.Snapshot().SentAudioSeconds > 0);
        await harness.Controller.StopAsync();
    }

    [Fact]
    public async Task MicIsolationTracksPendingAndStopRestoresPrivacy()
    {
        var harness = new ControllerHarness();

        await harness.Controller.DetectAsync();
        await harness.Controller.StartAsync();
        await harness.Controller.SetIsolateDeviceMicrophoneAsync(true);

        Assert.Equal(
            "S",
            harness.Settings.VirtualMicMicIsolationPendingSerial);
        Assert.True(
            harness.Controller.Snapshot().MicIsolationActive);
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.SequenceEqual(
                    new[]
                    {
                        "-s",
                        "S",
                        "shell",
                        "cmd",
                        "sensor_privacy",
                        "enable",
                        "0",
                        "microphone"
                    })));

        await harness.Controller.StopAsync();

        Assert.Null(
            harness.Settings.VirtualMicMicIsolationPendingSerial);
        Assert.False(
            harness.Controller.Snapshot().MicIsolationActive);
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.SequenceEqual(
                    new[]
                    {
                        "-s",
                        "S",
                        "shell",
                        "cmd",
                        "sensor_privacy",
                        "disable",
                        "0",
                        "microphone"
                    })));
    }

    [Fact]
    public async Task RestorePendingIsolationClearsPersistedState()
    {
        var harness = new ControllerHarness(
            pendingSerial: "S",
            isolateByDefault: true);

        await harness.Controller.RestorePendingMicIsolationAsync();

        Assert.Null(
            harness.Settings.VirtualMicMicIsolationPendingSerial);
        Assert.False(
            harness.Controller.Snapshot().MicIsolationActive);
        Assert.True(
            harness.Adb.Calls.Any(
                call => call.Contains("sensor_privacy") &&
                        call.Contains("disable")));
    }

    [Fact]
    public async Task SessionTerminationMovesControllerToFailed()
    {
        var harness = new ControllerHarness();

        await harness.Controller.DetectAsync();
        await harness.Controller.StartAsync();
        harness.FirstSession.RaiseTerminated("设备端进程退出");

        Assert.Equal(VirtualMicPhase.Failed, harness.Controller.Phase);
        Assert.False(harness.Host.Active);
        Assert.True(harness.FirstSession.StopCalls > 0);
    }

    private sealed class ControllerHarness
    {
        private readonly Queue<FakeVirtualMicSession> _sessions;

        public ControllerHarness(
            Exception? startException = null,
            bool withReplacement = false,
            string? pendingSerial = null,
            bool isolateByDefault = false)
        {
            Adb = CreateAdb();
            Settings = new FakeVirtualMicSettings();
            if (pendingSerial is not null)
            {
                Settings.SetVirtualMicMicIsolationPendingSerial(
                    pendingSerial);
            }

            Settings.SetVirtualMicIsolateDeviceMicrophone(
                isolateByDefault);
            Host = new FakeVirtualMicHost(Adb, Settings);
            FirstSession = new FakeVirtualMicSession("S", 10123)
            {
                StartException = startException
            };
            _sessions = new Queue<FakeVirtualMicSession>();
            _sessions.Enqueue(FirstSession);
            if (withReplacement)
            {
                SecondSession =
                    new FakeVirtualMicSession("S", 10123);
                _sessions.Enqueue(SecondSession);
            }

            Synthesizer = new FakePcmSpeechSynthesizer();
            Controller = new VirtualMicController(
                Host,
                new VirtualMicControllerOptions
                {
                    JarPath = typeof(VirtualMicControllerTests)
                        .Assembly.Location,
                    SessionFactory = _ => _sessions.Dequeue(),
                    SpeechSynthesizer = Synthesizer,
                    RestartAttempts = 1,
                    StableStartSeconds = 0,
                    RestartSettleDelay =
                        TimeSpan.FromMilliseconds(1),
                    TargetPollInterval =
                        TimeSpan.FromMilliseconds(1),
                    TargetStartupDeadline =
                        TimeSpan.FromMilliseconds(100),
                    RouteFirstDelay = TimeSpan.FromMinutes(1),
                    RoutePollInterval = TimeSpan.FromMinutes(1),
                    StopTimeout = TimeSpan.FromSeconds(2),
                    IsolationRestoreTimeout =
                        TimeSpan.FromSeconds(2)
                });
        }

        public FakeVirtualMicAdbRunner Adb { get; }

        public FakeVirtualMicSettings Settings { get; }

        public FakeVirtualMicHost Host { get; }

        public FakeVirtualMicSession FirstSession { get; }

        public FakeVirtualMicSession? SecondSession { get; }

        public FakePcmSpeechSynthesizer Synthesizer { get; }

        public VirtualMicController Controller { get; }

        private static FakeVirtualMicAdbRunner CreateAdb()
        {
            return new FakeVirtualMicAdbRunner
            {
                Handler = args =>
                {
                    if (args.Contains("getprop") &&
                        args.Contains("ro.build.version.sdk"))
                    {
                        return FakeVirtualMicAdbRunner.Success("33");
                    }

                    if (args.Contains("getprop") &&
                        args.Contains("ro.build.version.release"))
                    {
                        return FakeVirtualMicAdbRunner.Success("13");
                    }

                    if (args.Contains("dumpsys") &&
                        args.Contains("com.android.shell"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "MODIFY_AUDIO_ROUTING: granted=true");
                    }

                    if (args.Contains("dumpsys") &&
                        args.Contains("media.audio_policy"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "audio.r_submix.default.so " +
                            "AUDIO_DEVICE_IN_REMOTE_SUBMIX");
                    }

                    if (args.Contains("dumpsys") &&
                        args.Contains("package") &&
                        args.Contains("com.txzing.voiceassistant"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "Package [com.txzing.voiceassistant]\n" +
                            "userId=10123");
                    }

                    if (args.Contains("id"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "uid=2000(shell)");
                    }

                    if (args.Contains("ls"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "/vendor/lib/hw/audio.r_submix.default.so");
                    }

                    if (args.Contains("pm") &&
                        args.Contains("check-permission"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "granted=true");
                    }

                    if (args.Contains("ps"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "PID NAME\n" +
                            "123 com.txzing.voiceassistant");
                    }

                    if (args.Contains("resolve-activity"))
                    {
                        return FakeVirtualMicAdbRunner.Success(
                            "com.txzing.voiceassistant/.MainActivity");
                    }

                    return FakeVirtualMicAdbRunner.Success(string.Empty);
                }
            };
        }
    }
}
