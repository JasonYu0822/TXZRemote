using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TXZRemote.Core.Abstractions;
using TXZRemote.Core.Devices;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Settings;
using TXZRemote.Infrastructure.Adb;
using TXZRemote.Infrastructure.Settings;

namespace TXZRemote.DeviceHarness;

internal sealed record AdbProbe(
    bool Ok,
    AdbResult? Result,
    string? Error,
    bool Threw);

internal sealed record DeviceInventory(
    IReadOnlyList<AdbDevice> Devices,
    string? Error);

internal sealed record HarnessSettings(
    string Path,
    bool Exists,
    PersistedSettings Value,
    string? Error);

internal sealed record ResourceVerification(
    string RelativePath,
    string? Path,
    long SizeBytes,
    string? ActualSha256,
    string? ExpectedSha256,
    string? ManifestPath,
    string? Error,
    string? ManifestError)
{
    public bool Exists => Path is not null;

    public bool HashMatches =>
        ActualSha256 is not null &&
        ExpectedSha256 is not null &&
        string.Equals(
            ActualSha256,
            ExpectedSha256,
            StringComparison.OrdinalIgnoreCase);
}

internal sealed record ProcessProbe(
    IReadOnlyList<RemoteProcess> Processes,
    string? Error);

internal sealed class HarnessContext
{
    private readonly HarnessReport report;
    private readonly Dictionary<string, string> manifestHashes =
        new(StringComparer.OrdinalIgnoreCase);
    private bool adbChecked;
    private bool adbReady;
    private bool devicesLoaded;
    private DeviceInventory devices = new([], null);
    private HarnessSettings? settings;
    private bool manifestLoaded;
    private string? manifestError;

    public HarnessContext(
        HarnessOptions options,
        HarnessReport report,
        CancellationToken cancellationToken)
    {
        Options = options;
        this.report = report;
        CancellationToken = cancellationToken;
        RepoRoot = FindRepoRoot();
        ResourcesRoot = FindResourcesRoot();
        Adb = new AdbRunner();

        if (options.AdbPath is not null)
        {
            Adb.Configure(AdbMode.Custom, options.AdbPath);
        }
        else
        {
            var bundled = FindExistingFile(
                System.IO.Path.Combine(
                    RepoRoot,
                    "resources",
                    "platform-tools",
                    "adb.exe"),
                System.IO.Path.Combine(
                    Environment.CurrentDirectory,
                    "resources",
                    "platform-tools",
                    "adb.exe"),
                System.IO.Path.Combine(
                    RepoRoot,
                    "WindowsPort",
                    "resources",
                    "platform-tools",
                    "adb.exe"));
            if (bundled is not null)
            {
                Adb.ConfigureBundledPath(bundled);
            }

            Adb.Configure(AdbMode.Bundled, "");
        }
    }

    public HarnessOptions Options { get; }

    public HarnessReport Report => report;

    public CancellationToken CancellationToken { get; }

    public string RepoRoot { get; }

    public string ResourcesRoot { get; }

    public AdbRunner Adb { get; }

    public TimeSpan CleanupTimeout
    {
        get
        {
            var seconds = Math.Clamp(
                Options.Timeout.TotalSeconds,
                1,
                5);
            return TimeSpan.FromSeconds(seconds);
        }
    }

    public async Task<bool> EnsureAdbAsync()
    {
        if (adbChecked)
        {
            return adbReady;
        }

        adbChecked = true;
        var binary = Adb.BinaryPath;
        if (string.IsNullOrWhiteSpace(binary))
        {
            report.Fail(
                "adb.binary",
                $"未找到 adb；检查路径 {Adb.FoundPathDescription()}");
            return false;
        }

        report.Pass(
            "adb.binary",
            $"path={binary} source={Adb.SourceName}");
        var probe = await ProbeAsync(["version"], Options.Timeout);
        if (!probe.Ok || probe.Result is null)
        {
            report.Fail("adb.version", probe.Error ?? "adb version 失败");
            return false;
        }

        var text = probe.Result.StdoutText;
        var versionLine = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(
                line => line.Length > 0 &&
                    line.Contains("Version", StringComparison.OrdinalIgnoreCase));
        versionLine ??= HarnessText.FirstNonEmptyLine(text);
        if (versionLine.Length == 0)
        {
            report.Fail(
                "adb.version",
                $"adb version 没有输出；command={probe.Result.Command}");
            return false;
        }

        report.Pass("adb.version", versionLine);
        adbReady = true;
        return true;
    }

    public async Task<AdbProbe> ProbeAsync(
        IReadOnlyList<string> args,
        TimeSpan? timeout = null)
    {
        var display = Adb.Display(args);
        try
        {
            var result = await Adb.RunAsync(
                args,
                timeout ?? Options.Timeout,
                CancellationToken);
            if (!result.IsSuccess)
            {
                var body = result.Combined.Trim();
                var detail = body.Length > 0
                    ? body
                    : $"adb exit {result.ExitCode}";
                return new AdbProbe(
                    false,
                    result,
                    $"{display} | exit={result.ExitCode} | {detail}",
                    Threw: false);
            }

            return new AdbProbe(true, result, null, Threw: false);
        }
        catch (OperationCanceledException) when (CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return new AdbProbe(
                false,
                null,
                $"{display} | {error.GetType().Name}: {error.Message}",
                Threw: true);
        }
    }

    public async Task<DeviceInventory> LoadDevicesAsync()
    {
        if (devicesLoaded)
        {
            return devices;
        }

        devicesLoaded = true;
        var probe = await ProbeAsync(["devices", "-l"], Options.Timeout);
        if (!probe.Ok || probe.Result is null)
        {
            devices = new DeviceInventory(
                [],
                probe.Error ?? "adb devices -l 失败");
            return devices;
        }

        var parsed = AdbDeviceModel.Parse(probe.Result.StdoutText);
        devices = new DeviceInventory(parsed, null);
        return devices;
    }

    public async Task<AdbDevice?> SelectTargetAsync()
    {
        var inventory = await LoadDevicesAsync();
        if (inventory.Error is not null)
        {
            report.Fail("device.discovery", inventory.Error);
            return null;
        }

        if (Options.Serial is not null)
        {
            var requested = inventory.Devices.FirstOrDefault(
                device => string.Equals(
                    device.Serial,
                    Options.Serial,
                    StringComparison.Ordinal));
            if (requested is null)
            {
                report.Fail(
                    "device.target",
                    $"指定设备不在 adb devices -l 结果中: {Options.Serial}");
                report.ForceExitCode(2);
                return null;
            }

            if (!AdbDeviceModel.IsOnline(requested))
            {
                report.Fail(
                    "device.target",
                    $"指定设备不在线: serial={requested.Serial} state={requested.State}");
                report.ForceExitCode(2);
                return null;
            }

            report.Pass("device.target", DescribeDevice(requested));
            return requested;
        }

        var online = inventory.Devices
            .Where(AdbDeviceModel.IsOnline)
            .ToArray();
        if (online.Length == 0)
        {
            report.Fail(
                "device.target",
                "没有在线设备；连接设备或检查 adb devices -l");
            report.ForceExitCode(2);
            return null;
        }

        if (online.Length > 1)
        {
            report.Warn(
                "device.select",
                $"检测到 {online.Length} 台在线设备，未指定 --serial，使用第一台 " +
                $"{online[0].Serial}");
        }

        report.Pass("device.target", DescribeDevice(online[0]));
        return online[0];
    }

    public HarnessSettings EnsureSettingsLoaded()
    {
        if (settings is not null)
        {
            return settings;
        }

        var path = SettingsStore.DefaultPath;
        if (!File.Exists(path))
        {
            settings = new HarnessSettings(
                path,
                Exists: false,
                new PersistedSettings(),
                Error: null);
            report.Pass(
                "settings.file",
                $"path={path} | 不存在，使用默认设置");
            return settings;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var value = SettingsJson.Deserialize(json);
            settings = new HarnessSettings(
                path,
                Exists: true,
                value,
                Error: null);
            report.Pass("settings.file", $"path={path}");
        }
        catch (Exception error)
        {
            settings = new HarnessSettings(
                path,
                Exists: true,
                new PersistedSettings(),
                Error: error.Message);
            report.Fail(
                "settings.file",
                $"path={path} | {error.GetType().Name}: {error.Message}");
        }

        return settings;
    }

    public async Task<ProcessProbe> ProbeProcessesAsync(string serial)
    {
        var attempts = new[]
        {
            new[]
            {
                "-s",
                serial,
                "shell",
                "ps",
                "-A",
                "-o",
                "PID,NAME,ARGS"
            },
            new[]
            {
                "-s",
                serial,
                "shell",
                "ps",
                "-A"
            }
        };

        string? lastError = null;
        foreach (var args in attempts)
        {
            var probe = await ProbeAsync(args, Options.Timeout);
            if (probe.Ok && probe.Result is not null)
            {
                return new ProcessProbe(
                    DeviceProbe.ParseProcesses(probe.Result.StdoutText),
                    Error: null);
            }

            lastError = probe.Error ?? "ps 执行失败";
        }

        return new ProcessProbe([], lastError);
    }

    public ResourceVerification CheckResource(string relativePath)
    {
        LoadManifest();
        var normalized = relativePath.Replace('\\', '/');
        var path = FindExistingFile(
            System.IO.Path.Combine(ResourcesRoot, relativePath),
            System.IO.Path.Combine(
                Environment.CurrentDirectory,
                "resources",
                relativePath),
            System.IO.Path.Combine(
                RepoRoot,
                "resources",
                relativePath),
            System.IO.Path.Combine(
                RepoRoot,
                "WindowsPort",
                "resources",
                relativePath));
        if (path is null)
        {
            return new ResourceVerification(
                normalized,
                null,
                0,
                null,
                manifestHashes.GetValueOrDefault(normalized),
                ResourcesRoot,
                Error: "文件不存在",
                ManifestError: manifestError);
        }

        try
        {
            var info = new FileInfo(path);
            using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(stream))
                .ToLowerInvariant();
            return new ResourceVerification(
                normalized,
                path,
                info.Length,
                hash,
                manifestHashes.GetValueOrDefault(normalized),
                ResourcesRoot,
                Error: null,
                ManifestError: manifestError);
        }
        catch (Exception error)
        {
            return new ResourceVerification(
                normalized,
                path,
                0,
                null,
                manifestHashes.GetValueOrDefault(normalized),
                ResourcesRoot,
                Error: $"{error.GetType().Name}: {error.Message}",
                ManifestError: manifestError);
        }
    }

    private void LoadManifest()
    {
        if (manifestLoaded)
        {
            return;
        }

        manifestLoaded = true;
        var path = FindExistingFile(
            System.IO.Path.Combine(ResourcesRoot, "runtime-manifest.json"),
            System.IO.Path.Combine(
                RepoRoot,
                "resources",
                "runtime-manifest.json"));
        if (path is null)
        {
            manifestError = "runtime-manifest.json 不存在";
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(
                File.ReadAllText(path, Encoding.UTF8));
            if (!document.RootElement.TryGetProperty("files", out var files) ||
                files.ValueKind != JsonValueKind.Array)
            {
                manifestError = "runtime-manifest.json 缺少 files 数组";
                return;
            }

            foreach (var file in files.EnumerateArray())
            {
                if (!file.TryGetProperty("path", out var filePath) ||
                    !file.TryGetProperty("sha256", out var sha256) ||
                    filePath.ValueKind != JsonValueKind.String ||
                    sha256.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var key = (filePath.GetString() ?? "")
                    .Replace('\\', '/');
                var value = sha256.GetString() ?? "";
                if (key.Length > 0 && value.Length > 0)
                {
                    manifestHashes[key] = value.ToLowerInvariant();
                }
            }
        }
        catch (Exception error)
        {
            manifestError =
                $"runtime-manifest.json 解析失败: {error.GetType().Name}: {error.Message}";
        }
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[]
                 {
                     Environment.CurrentDirectory,
                     AppContext.BaseDirectory
                 })
        {
            try
            {
                var directory = new DirectoryInfo(start);
                while (directory is not null)
                {
                    if (File.Exists(
                            System.IO.Path.Combine(
                                directory.FullName,
                                "TXZRemote.sln")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }
            catch (Exception error) when (
                error is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return Environment.CurrentDirectory;
    }

    private string FindResourcesRoot()
    {
        var candidates = new[]
        {
            System.IO.Path.Combine(RepoRoot, "resources"),
            System.IO.Path.Combine(
                Environment.CurrentDirectory,
                "resources"),
            System.IO.Path.Combine(
                RepoRoot,
                "WindowsPort",
                "resources"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "resources")
        };
        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate) &&
                (File.Exists(
                     System.IO.Path.Combine(
                         candidate,
                         "runtime-manifest.json")) ||
                 File.Exists(
                     System.IO.Path.Combine(
                         candidate,
                         "scrcpy-server"))))
            {
                return candidate;
            }
        }

        return candidates[0];
    }

    private static string? FindExistingFile(params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                if (File.Exists(candidate))
                {
                    return System.IO.Path.GetFullPath(candidate);
                }
            }
            catch (Exception error) when (
                error is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return null;
    }

    private static string DescribeDevice(AdbDevice device)
    {
        return $"serial={device.Serial} state={device.State} " +
            $"stableKey={AdbDeviceModel.StableKey(device)} " +
            $"model={device.Model ?? ""} product={device.Product ?? ""} " +
            $"transport={device.TransportId ?? ""}";
    }
}
