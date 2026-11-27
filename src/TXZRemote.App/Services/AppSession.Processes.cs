using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Services;

public partial class AppSession
{
    public async Task<IReadOnlyList<ProcessInfo>> LoadProcessesAsync(
        bool force,
        CancellationToken cancellationToken = default)
    {
        if (AdbMissing)
        {
            Log(LogLevel.Warning, "进程读取未执行", "ADB 不可用，请检查连接环境");
            return [];
        }

        var serial = TargetSerial;
        if (serial is null)
        {
            Log(LogLevel.Warning, "无法读取进程", "需要先在左侧选中一台在线设备");
            return [];
        }

        if (!force &&
            string.Equals(ProcessesSerial, serial, StringComparison.Ordinal) &&
            Processes.Count > 0)
        {
            return Processes;
        }

        if (!AcquireBusy())
        {
            return Processes;
        }

        ProcessLoading = true;
        try
        {
            var output = await adb.RunAsync(
                ["-s", serial, "shell", "ps", "-A"],
                TimeSpan.FromSeconds(30),
                cancellationToken);
            var body = output.StdoutText.Length > 0 ? output.StdoutText : output.Combined;
            if (!output.IsSuccess ||
                AdbCommandBuilder.AdbOutputIndicatesFailure(body) ||
                string.IsNullOrWhiteSpace(body))
            {
                output = await adb.RunAsync(
                    ["-s", serial, "shell", "ps"],
                    TimeSpan.FromSeconds(30),
                    cancellationToken);
                body = output.StdoutText.Length > 0 ? output.StdoutText : output.Combined;
            }

            if (!output.IsSuccess || AdbCommandBuilder.AdbOutputIndicatesFailure(body))
            {
                Log(LogLevel.Error, "读取进程失败", output.Combined);
                return [];
            }

            if (!string.Equals(TargetSerial, serial, StringComparison.Ordinal))
            {
                return [];
            }

            Processes = ProcessListParser.Parse(body);
            ProcessesSerial = serial;
            Log(
                LogLevel.Success,
                "进程列表已刷新",
                $"{serial}\n{Processes.Count} 个进程");
            return Processes;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "读取进程出错", error.Message);
            return [];
        }
        finally
        {
            ProcessLoading = false;
            ReleaseBusy();
        }
    }

    public async Task KillProcessAsync(
        string pid,
        CancellationToken cancellationToken = default)
    {
        var process = Processes.FirstOrDefault(
            item => string.Equals(item.Pid, pid, StringComparison.Ordinal));
        if (process is null || !int.TryParse(pid, out var numeric) || numeric <= 0)
        {
            Log(LogLevel.Warning, "进程无法结束", $"无效 PID  {pid}");
            return;
        }

        var serial = TargetSerial;
        if (serial is null)
        {
            Log(LogLevel.Warning, "无法结束进程", DeviceToolBlockingReason);
            return;
        }

        await PerformAsync(
            $"结束进程 {process.Name}",
            ["-s", serial, "shell", "kill", "-9", numeric.ToString()],
            onSuccess: _body =>
            {
                _ = LoadProcessesAsync(force: true, cancellationToken);
                return null;
            },
            cancellationToken: cancellationToken);
    }

    public async Task ForceStopProcessAsync(
        string pid,
        CancellationToken cancellationToken = default)
    {
        var process = Processes.FirstOrDefault(
            item => string.Equals(item.Pid, pid, StringComparison.Ordinal));
        var serial = TargetSerial;
        if (process is null || serial is null)
        {
            Log(LogLevel.Warning, "无法强制停止应用", DeviceToolBlockingReason);
            return;
        }

        var packageName = ProcessListParser.ApplicationPackage(process.Name);
        await PerformAsync(
            $"强制停止 {packageName}",
            ["-s", serial, "shell", "am", "force-stop", packageName],
            onSuccess: _body =>
            {
                _ = LoadProcessesAsync(force: true, cancellationToken);
                return null;
            },
            cancellationToken: cancellationToken);
    }

    public async Task ClearAppDataAsync(
        string pid,
        CancellationToken cancellationToken = default)
    {
        var process = Processes.FirstOrDefault(
            item => string.Equals(item.Pid, pid, StringComparison.Ordinal));
        var serial = TargetSerial;
        if (process is null || serial is null)
        {
            Log(LogLevel.Warning, "无法清除应用数据", "请选择应用进程");
            return;
        }

        var packageName = ProcessListParser.ApplicationPackage(process.Name);
        await PerformAsync(
            $"清除应用数据 {packageName}",
            ["-s", serial, "shell", "pm", "clear", packageName],
            onSuccess: _body =>
            {
                _ = LoadProcessesAsync(force: true, cancellationToken);
                return null;
            },
            cancellationToken: cancellationToken);
    }

    public async Task UninstallAppAsync(
        string pid,
        CancellationToken cancellationToken = default)
    {
        var process = Processes.FirstOrDefault(
            item => string.Equals(item.Pid, pid, StringComparison.Ordinal));
        var serial = TargetSerial;
        if (process is null || serial is null)
        {
            Log(LogLevel.Warning, "无法卸载应用", "请选择应用进程");
            return;
        }

        var packageName = ProcessListParser.ApplicationPackage(process.Name);
        await PerformAsync(
            $"卸载应用 {packageName}",
            ["-s", serial, "uninstall", packageName],
            refreshDevices: true,
            timeout: TimeSpan.FromSeconds(120),
            cancellationToken: cancellationToken);
    }

    public async Task InstallApkAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var serial = TargetSerial;
        if (serial is null)
        {
            Log(LogLevel.Warning, "安装未执行", "需要先在左侧选中一台在线设备");
            return;
        }

        if (!File.Exists(path))
        {
            Log(LogLevel.Warning, "安装未执行", $"文件不存在\n{path}");
            return;
        }

        await PerformAsync(
            "安装 APK",
            ["-s", serial, "install", "-r", "-t", "-d", path],
            onSuccess: _ => Path.GetFileName(path),
            timeout: TimeSpan.FromSeconds(300),
            cancellationToken: cancellationToken);
    }
}
