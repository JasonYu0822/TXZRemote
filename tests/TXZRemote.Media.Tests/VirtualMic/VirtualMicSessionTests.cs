using TXZRemote.Core.Domain;
using TXZRemote.Core.VirtualMic;
using TXZRemote.Media.Audio;
using TXZRemote.Media.VirtualMic;
using Xunit;

namespace TXZRemote.Media.Tests.VirtualMic;

public sealed class VirtualMicSessionTests
{
    [Fact]
    public async Task WaitsForReadyBeforeConnectingAndWritesImmediateSilence()
    {
        var adb = new FakeVirtualMicAdbRunner();
        var launcher = new FakeVirtualMicProcessLauncher();
        var socket = new FakeVirtualMicSocket();
        var connector = new FakeVirtualMicConnector(socket);
        var session = CreateSession(adb, launcher, connector);

        var start = session.StartAsync();
        await launcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, connector.ConnectCalls);

        launcher.RaiseOutput("TXZ_VMIC_PID=1234");
        launcher.RaiseOutput("TXZ_VMIC_READY");
        await start;

        Assert.Equal(1, connector.ConnectCalls);
        Assert.True(session.IsReady);
        Assert.True(session.IsRunning);
        Assert.Equal(45678, session.ForwardedPort!.Value);
        Assert.Equal(1234, session.RemotePid!.Value);
        var bytes = ((MemoryStream)socket.Buffer).ToArray();
        Assert.True(bytes.Length >= PcmStreamer.FrameBytes);
        Assert.All(
            bytes.Take(PcmStreamer.FrameBytes),
            value => Assert.Equal((byte)0, value));
        await Task.Delay(100);
        Assert.True(
            ((MemoryStream)socket.Buffer).Length >=
            PcmStreamer.FrameBytes * 2);
        Assert.NotNull(launcher.LastArguments);
        Assert.True(
            launcher.LastArguments!.Any(
                argument => argument.Contains(
                    "--uid",
                    StringComparison.Ordinal)));
        Assert.True(
            launcher.LastArguments!.Any(
                argument => argument.Contains(
                    "app_process",
                    StringComparison.Ordinal)));

        await session.StopAsync();

        Assert.False(session.IsRunning);
        Assert.True(launcher.Process.KillCalled);
        Assert.True(
            adb.Calls.Any(
                call => call.Contains("push")));
        Assert.True(
            adb.Calls.Any(
                call => call.Contains("forward") &&
                        call.Contains("tcp:0")));
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[] { "-s", "S", "forward", "--remove", "tcp:45678" })));
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[]
                    {
                        "-s",
                        "S",
                        "shell",
                        "kill",
                        "-9",
                        "1234"
                    })));
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[]
                    {
                        "-s",
                        "S",
                        "shell",
                        "rm",
                        "-f",
                        session.RemoteJarPath,
                        session.RemotePidPath
                    })));
    }

    [Fact]
    public async Task HelperExitBeforeReadyFailsStartAndCleansUp()
    {
        var adb = new FakeVirtualMicAdbRunner();
        var launcher = new FakeVirtualMicProcessLauncher();
        var socket = new FakeVirtualMicSocket();
        var connector = new FakeVirtualMicConnector(socket);
        var session = CreateSession(adb, launcher, connector);

        var start = session.StartAsync();
        await launcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        launcher.RaiseExit(1);

        var error = await Assert.ThrowsAsync<VirtualMicSessionException>(
            () => start.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(
            VirtualMicSessionErrorKind.HelperExited,
            error.Kind);
        Assert.False(session.IsRunning);
        Assert.True(launcher.Process.KillCalled);
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[] { "-s", "S", "forward", "--remove", "tcp:45678" })));
    }

    [Fact]
    public async Task WriteFailureReportsTerminationOnceAndStopsSession()
    {
        var adb = new FakeVirtualMicAdbRunner();
        var launcher = new FakeVirtualMicProcessLauncher();
        var socket = new FakeVirtualMicSocket(
            new FailingVirtualMicStream(failOnWrite: 2));
        var connector = new FakeVirtualMicConnector(socket);
        var session = CreateSession(adb, launcher, connector);
        var terminated = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = 0;
        session.Terminated += message =>
        {
            Interlocked.Increment(ref notifications);
            terminated.TrySetResult(message);
        };

        var start = session.StartAsync();
        await launcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        launcher.RaiseOutput("TXZ_VMIC_READY");
        await start;
        var detail = await terminated.Task.WaitAsync(
            TimeSpan.FromSeconds(2));
        await session.StopAsync();

        Assert.Contains("注入音频流中断", detail);
        Assert.Equal(1, Volatile.Read(ref notifications));
        Assert.False(session.IsRunning);
        Assert.True(launcher.Process.KillCalled);
    }

    [Fact]
    public async Task RecordRoutingParsesTargetUidRecords()
    {
        const string policy = """
            Inputs (
              Port ID: 7; 0x0
              Devices: AUDIO_DEVICE_IN_REMOTE_SUBMIX, 0x0
              Session ID: 12; uid 10123; State: Active
            Total Effects
            """;
        var adb = new FakeVirtualMicAdbRunner
        {
            RoutingOutput = policy
        };
        var launcher = new FakeVirtualMicProcessLauncher();
        var socket = new FakeVirtualMicSocket();
        var connector = new FakeVirtualMicConnector(socket);
        var session = CreateSession(adb, launcher, connector);

        var start = session.StartAsync();
        await launcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        launcher.RaiseOutput("TXZ_VMIC_READY");
        await start;

        var records = await session.RecordRoutingAsync();

        Assert.Single(records);
        Assert.Equal(12, records[0].Session);
        Assert.Equal(
            VirtualMicRoutingKind.Submix,
            VirtualMicRoutingParser.StateFromRecords(records).Kind);
        await session.StopAsync();
    }

    [Fact]
    public async Task StopDuringConnectCancelsStartAndCleansForward()
    {
        var adb = new FakeVirtualMicAdbRunner();
        var launcher = new FakeVirtualMicProcessLauncher();
        var connector = new BlockingVirtualMicConnector();
        var session = CreateSession(adb, launcher, connector);

        var start = session.StartAsync();
        await launcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        launcher.RaiseOutput("TXZ_VMIC_READY");
        await connector.ConnectStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(2));
        var stop = session.StopAsync();

        await Assert.ThrowsAnyAsync<Exception>(
            () => start).WaitAsync(TimeSpan.FromSeconds(3));
        await stop.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(launcher.Process.KillCalled);
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[] { "-s", "S", "forward", "--remove", "tcp:45678" })));
        Assert.True(
            adb.Calls.Any(
                call => call.SequenceEqual(
                    new[]
                    {
                        "-s",
                        "S",
                        "shell",
                        "rm",
                        "-f",
                        session.RemoteJarPath,
                        session.RemotePidPath
                    })));
    }

    private static VirtualMicSession CreateSession(
        FakeVirtualMicAdbRunner adb,
        FakeVirtualMicProcessLauncher launcher,
        IVirtualMicConnector connector)
    {
        return new VirtualMicSession(
            new VirtualMicSessionOptions("S", 10123, adb)
            {
                JarPath = typeof(VirtualMicSessionTests).Assembly.Location,
                ProcessLauncher = launcher,
                Connector = connector,
                ReadyTimeout = TimeSpan.FromSeconds(2),
                ReadyPollInterval = TimeSpan.FromMilliseconds(5),
                ConnectTimeout = TimeSpan.FromSeconds(1),
                ConnectAttemptTimeout = TimeSpan.FromMilliseconds(100),
                ConnectRetryInterval = TimeSpan.FromMilliseconds(5),
                PushTimeout = TimeSpan.FromSeconds(2),
                ForwardTimeout = TimeSpan.FromSeconds(2),
                RoutingTimeout = TimeSpan.FromSeconds(2),
                ProcessExitTimeout = TimeSpan.FromMilliseconds(100),
                CleanupCommandTimeout = TimeSpan.FromSeconds(1)
            });
    }
}
