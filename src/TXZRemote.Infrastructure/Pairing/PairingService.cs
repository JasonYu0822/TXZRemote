using System.Security.Cryptography;
using System.Text.RegularExpressions;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Commands;

namespace TXZRemote.Infrastructure.Pairing;

public enum PairingField
{
    PairHost,
    PairPort,
    PairCode,
    ConnectHost,
    ConnectPort
}

public enum QrPairingPhase
{
    Idle,
    Waiting,
    Discovered,
    Pairing,
    Paired,
    Connecting,
    Connected,
    Failed
}

public sealed record QrPairingPayload(
    string ServiceName,
    string Password,
    string StringValue);

public sealed record QrPairingRequest(
    QrPairingPayload Payload,
    long Generation);

public sealed record QrPairingState(
    QrPairingPhase Phase,
    string? Address = null,
    string? Message = null);

public sealed record PairingOperationResult(
    bool Succeeded,
    string Message,
    string? Detail = null);

public sealed record PairingSnapshot(
    bool AdbMissing,
    bool Busy,
    string PairHost,
    string PairPort,
    string PairCode,
    string ConnectHost,
    string ConnectPort,
    string? PairAddress,
    string? ConnectAddress,
    string PairBlockingReason,
    string ConnectBlockingReason,
    string PairPreview,
    string ConnectPreview,
    QrPairingPayload? QrPayload,
    QrPairingState QrState,
    bool QrRunning);

public sealed record PairingOptions
{
    public static PairingOptions Default { get; } = new();

    public TimeSpan AdbTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan MdnsPollInterval { get; init; } = TimeSpan.FromSeconds(1.5);
    public TimeSpan PairingDiscoveryTimeout { get; init; } = TimeSpan.FromSeconds(120);
    public TimeSpan ConnectDiscoveryTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public Func<bool>? IsBusy { get; init; }
    public Func<string>? ServiceNameFactory { get; init; }
    public Func<string>? PasswordFactory { get; init; }
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; init; }
}

public sealed class PairingService
{
    private const string ServiceAlphabet =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private static readonly Regex LineBreakPattern = new(
        @"\r?\n",
        RegexOptions.CultureInvariant);

    private static readonly Regex MdnsSeparatorPattern = new(
        @"[ \t]+",
        RegexOptions.CultureInvariant);

    private readonly IAdbRunner adb;
    private readonly PairingOptions options;
    private readonly object sync = new();
    private readonly object qrSync = new();

    private string pairHost = string.Empty;
    private string pairPort = string.Empty;
    private string pairCode = string.Empty;
    private string connectHost = string.Empty;
    private string connectPort = string.Empty;
    private QrPairingPayload? qrPayload;
    private QrPairingState qrState = new(QrPairingPhase.Idle);
    private long qrGeneration;
    private Func<bool>? tryEnterBusy;
    private Action? exitBusy;

    public PairingService(
        IAdbRunner adb,
        PairingOptions? options = null)
    {
        this.adb = adb ?? throw new ArgumentNullException(nameof(adb));
        this.options = options ?? PairingOptions.Default;
        if (this.options.AdbTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (this.options.MdnsPollInterval < TimeSpan.Zero ||
            this.options.PairingDiscoveryTimeout <= TimeSpan.Zero ||
            this.options.ConnectDiscoveryTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
    }

    public event Action<PairingSnapshot>? Changed;
    public event Action? RefreshRequested;

    public bool AdbMissing => adb.BinaryPath is null;

    public void UseBusyGate(Func<bool> enterBusy, Action exitBusy)
    {
        ArgumentNullException.ThrowIfNull(enterBusy);
        ArgumentNullException.ThrowIfNull(exitBusy);
        tryEnterBusy = enterBusy;
        this.exitBusy = exitBusy;
    }

    public string PairHost => GetField(PairingField.PairHost);
    public string PairPort => GetField(PairingField.PairPort);
    public string PairCode => GetField(PairingField.PairCode);
    public string ConnectHost => GetField(PairingField.ConnectHost);
    public string ConnectPort => GetField(PairingField.ConnectPort);

    public string? PairAddress
    {
        get
        {
            lock (sync)
            {
                return AdbEndpoint.MakeAddress(pairHost, pairPort);
            }
        }
    }

    public string? ConnectAddress
    {
        get
        {
            lock (sync)
            {
                return AdbEndpoint.MakeAddress(connectHost, connectPort);
            }
        }
    }

    public QrPairingPayload? QrPayload
    {
        get
        {
            lock (qrSync)
            {
                return qrPayload;
            }
        }
    }

    public QrPairingState QrState
    {
        get
        {
            lock (qrSync)
            {
                return qrState;
            }
        }
    }

    public void SetField(PairingField field, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (sync)
        {
            switch (field)
            {
                case PairingField.PairHost:
                    pairHost = value;
                    break;
                case PairingField.PairPort:
                    pairPort = value;
                    break;
                case PairingField.PairCode:
                    pairCode = value;
                    break;
                case PairingField.ConnectHost:
                    connectHost = value;
                    break;
                case PairingField.ConnectPort:
                    connectPort = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }
        }

        Publish();
    }

    public PairingSnapshot Snapshot()
    {
        var busy = options.IsBusy?.Invoke() ?? false;
        lock (sync)
        {
            QrPairingState state;
            QrPairingPayload? payload;
            lock (qrSync)
            {
                state = qrState;
                payload = qrPayload;
            }

            var pairAddress = AdbEndpoint.MakeAddress(pairHost, pairPort);
            var connectAddress = AdbEndpoint.MakeAddress(connectHost, connectPort);
            var pairReason = CommandBlockingRules.PairReason(new PairBlockingState(
                AdbMissing,
                busy,
                pairHost,
                pairPort,
                pairCode));
            var connectReason = CommandBlockingRules.ConnectReason(new ConnectBlockingState(
                AdbMissing,
                busy,
                connectHost,
                connectPort));
            return new PairingSnapshot(
                AdbMissing,
                busy,
                pairHost,
                pairPort,
                pairCode,
                connectHost,
                connectPort,
                pairAddress,
                connectAddress,
                pairReason,
                connectReason,
                pairAddress is not null && Trim(pairCode).Length > 0
                    ? adb.Display(["pair", pairAddress, Trim(pairCode)])
                    : string.Empty,
                connectAddress is not null
                    ? adb.Display(["connect", connectAddress])
                    : string.Empty,
                payload,
                state,
                state.Phase != QrPairingPhase.Idle &&
                    state.Phase != QrPairingPhase.Failed);
        }
    }

    public async Task<PairingOperationResult> PairAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = Snapshot();
        if (snapshot.PairBlockingReason.Length > 0 || snapshot.PairAddress is null)
        {
            return new PairingOperationResult(
                false,
                "无法开始配对",
                snapshot.PairBlockingReason.Length > 0
                    ? snapshot.PairBlockingReason
                    : "配对地址无效");
        }

        if (tryEnterBusy is not null && !tryEnterBusy())
        {
            return new PairingOperationResult(false, "无法开始配对", "等待当前操作完成");
        }

        var code = Trim(snapshot.PairCode);
        try
        {
            AdbResult result;
            try
            {
                result = await adb.RunAsync(
                    ["pair", snapshot.PairAddress, code],
                    options.AdbTimeout,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                return new PairingOperationResult(
                    false,
                    "配对出错",
                    error.Message);
            }

            if (!result.IsSuccess ||
                AdbCommandBuilder.AdbOutputIndicatesFailure(result.Combined))
            {
                return new PairingOperationResult(
                    false,
                    "配对失败",
                    result.Combined.Length > 0
                        ? result.Combined
                        : $"adb exit {result.ExitCode}");
            }

            RememberConnectHost(snapshot.PairAddress);
            Publish();
            RefreshRequested?.Invoke();
            return new PairingOperationResult(
                true,
                $"已与 {snapshot.PairAddress} 建立信任，后续只需 adb connect",
                result.Combined);
        }
        finally
        {
            if (tryEnterBusy is not null)
            {
                exitBusy?.Invoke();
            }
        }
    }

    public async Task<PairingOperationResult> ConnectAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = Snapshot();
        if (snapshot.ConnectBlockingReason.Length > 0 ||
            snapshot.ConnectAddress is null)
        {
            return new PairingOperationResult(
                false,
                "无法连接设备",
                snapshot.ConnectBlockingReason.Length > 0
                    ? snapshot.ConnectBlockingReason
                    : "连接地址无效");
        }

        if (tryEnterBusy is not null && !tryEnterBusy())
        {
            return new PairingOperationResult(false, "无法连接设备", "等待当前操作完成");
        }

        try
        {
            AdbResult result;
            try
            {
                result = await adb.RunAsync(
                    ["connect", snapshot.ConnectAddress],
                    options.AdbTimeout,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                return new PairingOperationResult(
                    false,
                    "连接出错",
                    error.Message);
            }

            if (!result.IsSuccess ||
                AdbCommandBuilder.AdbOutputIndicatesFailure(result.Combined))
            {
                return new PairingOperationResult(
                    false,
                    "连接失败",
                    result.Combined.Length > 0
                        ? result.Combined
                        : $"adb exit {result.ExitCode}");
            }

            RememberConnectionEndpoint(snapshot.ConnectAddress);
            Publish();
            RefreshRequested?.Invoke();
            return new PairingOperationResult(
                true,
                result.Combined.Contains("already connected", StringComparison.Ordinal)
                    ? "已处于连接状态"
                    : $"通道 {snapshot.ConnectAddress} 已建立",
                result.Combined);
        }
        finally
        {
            if (tryEnterBusy is not null)
            {
                exitBusy?.Invoke();
            }
        }
    }

    public QrPairingRequest? StartQrPairing()
    {
        if (AdbMissing)
        {
            SetQrState(new QrPairingState(
                QrPairingPhase.Failed,
                Message: "ADB 不可用，请检查连接环境"));
            Publish();
            return null;
        }

        if (options.IsBusy?.Invoke() ?? false)
        {
            return null;
        }

        var payload = new QrPairingPayload(
            GenerateServiceName(),
            GeneratePassword(),
            string.Empty);
        payload = payload with
        {
            StringValue = $"WIFI:T:ADB;S:{payload.ServiceName};P:{payload.Password};;"
        };

        QrPairingRequest request;
        lock (qrSync)
        {
            qrGeneration += 1;
            qrPayload = payload;
            qrState = new QrPairingState(QrPairingPhase.Waiting);
            request = new QrPairingRequest(payload, qrGeneration);
        }

        Publish();
        return request;
    }

    public void CancelQrPairing()
    {
        lock (qrSync)
        {
            qrGeneration += 1;
            qrPayload = null;
            qrState = new QrPairingState(QrPairingPhase.Idle);
        }

        Publish();
    }

    public async Task RunQrPairingAsync(
        QrPairingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsCurrentGeneration(request.Generation))
        {
            return;
        }

        var pairAddress = await WaitForMdnsAsync(
            request.Payload.ServiceName,
            "_adb-tls-pairing._tcp",
            null,
            options.PairingDiscoveryTimeout,
            "扫码等待超时。请确认设备与电脑在同一 Wi-Fi，并用设备扫描二维码。",
            request.Generation,
            cancellationToken).ConfigureAwait(false);
        if (pairAddress is null || !IsCurrentGeneration(request.Generation))
        {
            return;
        }

        SetQrStateForGeneration(
            request.Generation,
            new QrPairingState(QrPairingPhase.Discovered, pairAddress));
        Publish();
        SetQrStateForGeneration(
            request.Generation,
            new QrPairingState(QrPairingPhase.Pairing));
        Publish();

        AdbResult pairResult;
        try
        {
            pairResult = await adb.RunAsync(
                ["pair", pairAddress, request.Payload.Password],
                options.AdbTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            SetFailedIfCurrent(
                request.Generation,
                $"配对未完成\n{error.Message}");
            return;
        }

        if (!IsCurrentGeneration(request.Generation))
        {
            return;
        }

        if (!pairResult.IsSuccess ||
            AdbCommandBuilder.AdbOutputIndicatesFailure(pairResult.Combined))
        {
            SetFailedIfCurrent(
                request.Generation,
                $"配对未完成\n{(pairResult.Combined.Length > 0
                    ? pairResult.Combined
                    : "adb pair 执行失败")}");
            return;
        }

        SetQrStateForGeneration(
            request.Generation,
            new QrPairingState(QrPairingPhase.Paired, pairAddress));
        Publish();

        var ip = AdbEndpoint.Parse(pairAddress)?.Host ?? pairAddress;
        var connectAddress = await WaitForMdnsAsync(
            null,
            "_adb-tls-connect._tcp",
            ip,
            options.ConnectDiscoveryTimeout,
            "配对已完成，未发现连接服务。请在连接设备区域填写无线调试首页的地址和端口。",
            request.Generation,
            cancellationToken).ConfigureAwait(false);
        if (connectAddress is null || !IsCurrentGeneration(request.Generation))
        {
            return;
        }

        SetQrStateForGeneration(
            request.Generation,
            new QrPairingState(QrPairingPhase.Connecting));
        Publish();

        AdbResult connectResult;
        try
        {
            connectResult = await adb.RunAsync(
                ["connect", connectAddress],
                options.AdbTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            SetFailedIfCurrent(
                request.Generation,
                $"配对已完成，连接失败\n{error.Message}");
            return;
        }

        if (!IsCurrentGeneration(request.Generation))
        {
            return;
        }

        if (!connectResult.IsSuccess ||
            AdbCommandBuilder.AdbOutputIndicatesFailure(connectResult.Combined))
        {
            var reason = connectResult.Combined.Length > 0
                ? connectResult.Combined
                : "adb connect 执行失败";
            SetFailedIfCurrent(
                request.Generation,
                $"配对已完成，连接失败\n{reason}");
            return;
        }

        RememberConnectionEndpoint(connectAddress);
        SetQrStateForGeneration(
            request.Generation,
            new QrPairingState(QrPairingPhase.Connected, connectAddress));
        Publish();
        RefreshRequested?.Invoke();
    }

    public async Task<string?> FindMdnsServiceAsync(
        string? instance,
        string type,
        string? matchingIP,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        try
        {
            var output = await adb.RunAsync(
                ["mdns", "services"],
                options.AdbTimeout,
                cancellationToken).ConfigureAwait(false);
            foreach (var line in LineBreakPattern.Split(output.StdoutText))
            {
                var parts = MdnsSeparatorPattern
                    .Split(line)
                    .Where(part => part.Length > 0)
                    .ToArray();
                if (parts.Length < 3 ||
                    !string.Equals(parts[1], type, StringComparison.Ordinal) ||
                    (!string.IsNullOrEmpty(instance) &&
                        !string.Equals(parts[0], instance, StringComparison.Ordinal)))
                {
                    continue;
                }

                var address = parts[2];
                if (!string.IsNullOrEmpty(matchingIP) &&
                    !string.Equals(
                        AdbEndpoint.Parse(address)?.Host,
                        matchingIP,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                return address;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }

        return null;
    }

    private async Task<string?> WaitForMdnsAsync(
        string? instance,
        string type,
        string? matchingIP,
        TimeSpan timeout,
        string failure,
        long generation,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentGeneration(generation))
            {
                return null;
            }

            var address = await FindMdnsServiceAsync(
                instance,
                type,
                matchingIP,
                cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(address))
            {
                return address;
            }

            if (options.Delay is { } delay)
            {
                await delay(options.MdnsPollInterval, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(options.MdnsPollInterval, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        SetFailedIfCurrent(generation, failure);
        return null;
    }

    private void SetFailedIfCurrent(long generation, string message)
    {
        SetQrStateForGeneration(
            generation,
            new QrPairingState(
                QrPairingPhase.Failed,
                Message: message));
        Publish();
    }

    private void SetQrStateForGeneration(long generation, QrPairingState state)
    {
        lock (qrSync)
        {
            if (generation == qrGeneration)
            {
                qrState = state;
            }
        }
    }

    private void SetQrState(QrPairingState state)
    {
        lock (qrSync)
        {
            qrState = state;
        }
    }

    private bool IsCurrentGeneration(long generation)
    {
        lock (qrSync)
        {
            return generation == qrGeneration;
        }
    }

    private void RememberConnectHost(string address)
    {
        var endpoint = AdbEndpoint.Parse(address);
        if (endpoint is null)
        {
            return;
        }

        lock (sync)
        {
            connectHost = endpoint.Host;
        }
    }

    private void RememberConnectionEndpoint(string address)
    {
        var endpoint = AdbEndpoint.Parse(address);
        if (endpoint is null)
        {
            return;
        }

        lock (sync)
        {
            connectHost = endpoint.Host;
            connectPort = endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private string GetField(PairingField field)
    {
        lock (sync)
        {
            return field switch
            {
                PairingField.PairHost => pairHost,
                PairingField.PairPort => pairPort,
                PairingField.PairCode => pairCode,
                PairingField.ConnectHost => connectHost,
                PairingField.ConnectPort => connectPort,
                _ => string.Empty
            };
        }
    }

    private string GenerateServiceName()
    {
        if (options.ServiceNameFactory is not null)
        {
            return options.ServiceNameFactory();
        }

        var bytes = RandomNumberGenerator.GetBytes(10);
        return new string(bytes.Select(value => ServiceAlphabet[value % ServiceAlphabet.Length]).ToArray());
    }

    private string GeneratePassword()
    {
        if (options.PasswordFactory is not null)
        {
            return options.PasswordFactory();
        }

        var digits = new char[10];
        for (var index = 0; index < digits.Length; index += 1)
        {
            digits[index] = (char)('0' + RandomNumberGenerator.GetInt32(0, 10));
        }

        return new string(digits);
    }

    private static string Trim(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && IsWhitespace(value[start]))
        {
            start += 1;
        }

        while (end > start && IsWhitespace(value[end - 1]))
        {
            end -= 1;
        }

        return start == 0 && end == value.Length ? value : value[start..end];
    }

    private static bool IsWhitespace(char value)
    {
        return char.IsWhiteSpace(value) || value == '\uFEFF';
    }

    private void Publish()
    {
        Changed?.Invoke(Snapshot());
    }
}
