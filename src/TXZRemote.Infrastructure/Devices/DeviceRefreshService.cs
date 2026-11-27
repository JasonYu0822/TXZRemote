using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;

namespace TXZRemote.Infrastructure.Devices;

public sealed record DeviceRefreshOptions(
    TimeSpan PollInterval,
    TimeSpan DevicesTimeout,
    TimeSpan ScreenTimeout)
{
    public static DeviceRefreshOptions Default { get; } = new(
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(5));
}

public sealed record DeviceRefreshSnapshot(
    IReadOnlyList<AdbDevice> Devices,
    string? SelectedSerial,
    string? SelectedStableKey,
    string? TargetSerial,
    DeviceScreenState ScreenState,
    string? ScreenStateSerial,
    bool AdbMissing);

public sealed class DeviceRefreshService : IAsyncDisposable
{
    private readonly IAdbRunner adb;
    private readonly DeviceRefreshOptions options;
    private readonly object sync = new();
    private readonly object lifecycleSync = new();

    private IReadOnlyList<AdbDevice> devices = Array.Empty<AdbDevice>();
    private string? selectedSerial;
    private string? selectedStableKey;
    private string? preservingStableKey;
    private bool selectionFixed;
    private string? fixedTargetSerial;
    private string? screenStateSerial;
    private DeviceScreenState screenState = DeviceScreenState.Unknown;
    private bool adbMissing;
    private int refreshing;
    private int screenQueryInFlight;
    private CancellationTokenSource? loopCancellation;
    private Task? loopTask;

    public DeviceRefreshService(
        IAdbRunner adb,
        DeviceRefreshOptions? options = null)
    {
        this.adb = adb ?? throw new ArgumentNullException(nameof(adb));
        this.options = options ?? DeviceRefreshOptions.Default;
        if (this.options.PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (this.options.DevicesTimeout <= TimeSpan.Zero ||
            this.options.ScreenTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        adbMissing = adb.BinaryPath is null;
    }

    public IReadOnlyList<AdbDevice> Devices
    {
        get
        {
            lock (sync)
            {
                return devices.ToArray();
            }
        }
    }

    public string? SelectedSerial
    {
        get
        {
            lock (sync)
            {
                return selectedSerial;
            }
        }
    }

    public string? SelectedStableKey
    {
        get
        {
            lock (sync)
            {
                return selectedStableKey;
            }
        }
    }

    public string? TargetSerial
    {
        get
        {
            lock (sync)
            {
                return ResolveTargetSerialCore();
            }
        }
    }

    public DeviceScreenState ScreenState
    {
        get
        {
            lock (sync)
            {
                return screenState;
            }
        }
    }

    public string? ScreenStateSerial
    {
        get
        {
            lock (sync)
            {
                return screenStateSerial;
            }
        }
    }

    public bool AdbMissing
    {
        get
        {
            lock (sync)
            {
                return adbMissing;
            }
        }
    }

    public bool IsRefreshing => Volatile.Read(ref refreshing) != 0;

    public event Action<DeviceRefreshSnapshot>? Changed;

    public void SetSelectionContext(
        string? preservingStableKeyValue,
        bool selectionIsFixed,
        string? fixedTargetSerialValue = null)
    {
        lock (sync)
        {
            preservingStableKey = preservingStableKeyValue;
            selectionFixed = selectionIsFixed;
            fixedTargetSerial = fixedTargetSerialValue;
        }

        Publish();
    }

    public void SelectDevice(AdbDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (sync)
        {
            selectedSerial = device.Serial;
            selectedStableKey = AdbDeviceModel.StableKey(device);
        }

        Publish();
    }

    public DeviceRefreshSnapshot Snapshot()
    {
        lock (sync)
        {
            return CreateSnapshot();
        }
    }

    public async Task<DeviceRefreshSnapshot> PollOnceAsync(
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref refreshing, 1) != 0)
        {
            return Snapshot();
        }

        try
        {
            if (adb.BinaryPath is null)
            {
                lock (sync)
                {
                    devices = Array.Empty<AdbDevice>();
                    adbMissing = true;
                    ClearScreenStateCore();
                }

                return Publish();
            }

            AdbResult result;
            try
            {
                result = await adb.RunAsync(
                    ["devices", "-l"],
                    options.DevicesTimeout,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                lock (sync)
                {
                    adbMissing = adb.BinaryPath is null;
                }

                return Publish();
            }

            lock (sync)
            {
                adbMissing = false;
            }

            if (!result.IsSuccess)
            {
                return Publish();
            }

            var parsed = AdbDeviceModel.Parse(result.StdoutText);
            lock (sync)
            {
                devices = parsed.ToArray();
                ReconcileSelectionCore(parsed);
                AutoSelectIfNeededCore(parsed);
            }

            string? targetSerial;
            lock (sync)
            {
                targetSerial = ResolveTargetSerialCore();
            }

            await RefreshScreenStateAsync(targetSerial, cancellationToken);
            return Publish();
        }
        finally
        {
            Volatile.Write(ref refreshing, 0);
        }
    }

    public void Start()
    {
        lock (lifecycleSync)
        {
            if (loopTask is not null)
            {
                return;
            }

            loopCancellation = new CancellationTokenSource();
            loopTask = RunLoopAsync(loopCancellation.Token);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cancellation;
        Task? task;
        lock (lifecycleSync)
        {
            cancellation = loopCancellation;
            task = loopTask;
            loopCancellation = null;
            loopTask = null;
        }

        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        try
        {
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(options.PollInterval, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                try
                {
                    await Task.Delay(options.PollInterval, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task RefreshScreenStateAsync(
        string? serial,
        CancellationToken cancellationToken)
    {
        if (serial is null)
        {
            lock (sync)
            {
                ClearScreenStateCore();
            }

            return;
        }

        if (Interlocked.Exchange(ref screenQueryInFlight, 1) != 0)
        {
            return;
        }

        try
        {
            AdbResult result;
            try
            {
                result = await adb.RunAsync(
                    ["-s", serial, "shell", "dumpsys", "window"],
                    options.ScreenTimeout,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                PreserveOrResetScreenState(serial);
                return;
            }

            if (!result.IsSuccess || string.IsNullOrEmpty(result.StdoutText))
            {
                PreserveOrResetScreenState(serial);
                return;
            }

            var next = DeviceScreenStateParser.Parse(result.StdoutText);
            lock (sync)
            {
                screenStateSerial = serial;
                screenState = next;
            }
        }
        finally
        {
            Volatile.Write(ref screenQueryInFlight, 0);
        }
    }

    private void PreserveOrResetScreenState(string serial)
    {
        lock (sync)
        {
            if (!string.Equals(screenStateSerial, serial, StringComparison.Ordinal))
            {
                screenStateSerial = serial;
                screenState = DeviceScreenState.Unknown;
            }
        }
    }

    private void ReconcileSelectionCore(IReadOnlyList<AdbDevice> parsed)
    {
        var current = selectedSerial;
        if (current is null)
        {
            return;
        }

        var resolved = AdbDeviceModel.ReconciledSelection(
            parsed,
            current,
            selectedStableKey);
        if (!string.IsNullOrEmpty(resolved) &&
            !string.Equals(resolved, current, StringComparison.Ordinal))
        {
            selectedSerial = resolved;
            selectedStableKey = StableKeyFor(parsed, resolved);
            return;
        }

        var match = parsed.FirstOrDefault(
            device => string.Equals(device.Serial, current, StringComparison.Ordinal));
        if (match is not null)
        {
            selectedStableKey = AdbDeviceModel.StableKey(match);
        }
    }

    private void AutoSelectIfNeededCore(IReadOnlyList<AdbDevice> parsed)
    {
        if (selectionFixed)
        {
            return;
        }

        var next = AdbDeviceModel.AutoSelectedSerial(
            parsed,
            selectedSerial,
            preservingStableKey);
        if (string.IsNullOrEmpty(next) ||
            string.Equals(next, selectedSerial, StringComparison.Ordinal))
        {
            return;
        }

        selectedSerial = next;
        selectedStableKey = StableKeyFor(parsed, next);
    }

    private static string? StableKeyFor(
        IReadOnlyList<AdbDevice> parsed,
        string? serial)
    {
        var match = parsed.FirstOrDefault(
            device => string.Equals(device.Serial, serial, StringComparison.Ordinal));
        return match is null ? null : AdbDeviceModel.StableKey(match);
    }

    private void ClearScreenStateCore()
    {
        screenStateSerial = null;
        screenState = DeviceScreenState.Unknown;
    }

    private DeviceRefreshSnapshot CreateSnapshot()
    {
        var targetSerial = ResolveTargetSerialCore();
        return new DeviceRefreshSnapshot(
            devices.ToArray(),
            selectedSerial,
            selectedStableKey,
            targetSerial,
            screenState,
            screenStateSerial,
            adbMissing);
    }

    private string? ResolveTargetSerialCore()
    {
        return fixedTargetSerial ??
            AdbDeviceModel.ResolveTargetSerial(devices, selectedSerial);
    }

    private DeviceRefreshSnapshot Publish()
    {
        DeviceRefreshSnapshot snapshot;
        lock (sync)
        {
            snapshot = CreateSnapshot();
        }

        Changed?.Invoke(snapshot);
        return snapshot;
    }
}
