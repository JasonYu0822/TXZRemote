using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Logging;

namespace TXZRemote.App.Services;

public partial class AppSession
{
    public async Task SendBroadcastAsync(CancellationToken cancellationToken = default)
    {
        var reason = BroadcastBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, "无法发送文字", reason);
            return;
        }

        var submitted = VoiceText;
        await PerformAsync(
            "发送广播",
            BroadcastArgs,
            onSuccess: _ =>
            {
                RecordVoiceUse(submitted);
                return null;
            },
            failureIf: AdbCommandBuilder.AdbOutputIndicatesFailure,
            cancellationToken: cancellationToken);
    }

    public void ToggleVoiceFavorite(string text)
    {
        var next = TXZRemote.Core.Commands.VoiceHistory.ToggleFavorite(
            VoiceHistory.ToArray(),
            text).ToArray();
        ReplaceVoiceHistory(next);
    }

    public async Task RunQuickActionAsync(
        QuickActionId action,
        CancellationToken cancellationToken = default)
    {
        var definition = DeviceToolCommands.QuickActions.First(
            item => item.Id == action);
        var args = DeviceToolCommands.QuickActionArgs(action, TargetSerial);
        if (args.Length == 0)
        {
            Log(LogLevel.Warning, $"无法执行 {definition.Title}", DeviceToolBlockingReason);
            return;
        }

        await PerformAsync(
            definition.Title,
            args,
            cancellationToken: cancellationToken);
    }

    public async Task PressRemoteKeyAsync(
        RemoteKeyId key,
        CancellationToken cancellationToken = default)
    {
        var definition = DeviceToolCommands.RemoteKeys.First(item => item.Id == key);
        var reason = DeviceToolBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, $"无法发送按键 {definition.Title}", reason);
            return;
        }

        await PerformAsync(
            $"发送按键 {definition.Title}",
            DeviceToolCommands.RemoteKeyArgs(key, TargetSerial),
            cancellationToken: cancellationToken);
    }

    public async Task SendCallEventAsync(
        CallEventKind kind,
        string name,
        string number,
        CancellationToken cancellationToken = default)
    {
        var reason = DeviceToolBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, "无法发送通话事件", reason);
            return;
        }

        var title = kind switch
        {
            CallEventKind.Incoming => "模拟来电",
            CallEventKind.MakeCall => "模拟呼出",
            CallEventKind.Offhook => "模拟接听",
            _ => "结束模拟通话"
        };
        var args = DeviceToolCommands.CallEventArgs(kind, name, number, TargetSerial);
        if (args.Length == 0)
        {
            Log(LogLevel.Warning, $"无法{title}", "姓名或号码不完整");
            return;
        }

        await PerformAsync(title, args, cancellationToken: cancellationToken);
    }

    public async Task RunFreeCommandAsync(CancellationToken cancellationToken = default)
    {
        var reason = FreeCommandBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, "无法执行 adb 指令", reason);
            return;
        }

        var args = AdbCommandBuilder.CommandArgsFor(FreeCommand, TargetSerial);
        await PerformAsync(
            "执行",
            args,
            refreshDevices: true,
            cancellationToken: cancellationToken);
    }

    public async Task<bool> PerformAsync(
        string label,
        IReadOnlyList<string> args,
        Func<string, string?>? onSuccess = null,
        Func<string, bool>? failureIf = null,
        Action<string>? onFailure = null,
        bool refreshDevices = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (!AcquireBusy())
        {
            Log(LogLevel.Warning, "等待当前操作完成");
            return false;
        }

        var commandLine = adb.Display(args);
        var captureLogcat =
            Logcat.IsTargetedAdbArgs(args) &&
            args.Count > 1 &&
            string.Equals(args[1], TargetSerial, StringComparison.Ordinal);
        try
        {
            var output = await adb.RunAsync(
                args,
                timeout ?? TimeSpan.FromSeconds(15),
                cancellationToken);
            var body = output.Combined;
            if (output.IsSuccess && (failureIf?.Invoke(body) ?? false))
            {
                var detail = body.Length > 0 ? body : "adb 返回失败状态";
                Log(
                    LogLevel.Error,
                    $"{label}失败",
                    Join(commandLine, detail),
                    captureLogcat);
                onFailure?.Invoke(detail);
                return false;
            }

            if (output.IsSuccess)
            {
                var extra = onSuccess?.Invoke(body);
                Log(
                    LogLevel.Success,
                    $"{label}成功",
                    Join(extra, body, commandLine),
                    captureLogcat);
                if (refreshDevices)
                {
                    await RefreshDevicesAsync(cancellationToken);
                }

                return true;
            }

            var failure = body.Length > 0 ? body : $"adb exit {output.ExitCode}";
            Log(
                LogLevel.Error,
                $"{label}失败（exit {output.ExitCode}）",
                Join(commandLine, body),
                captureLogcat);
            onFailure?.Invoke(failure);
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(
                LogLevel.Error,
                $"{label}出错",
                Join(commandLine, error.Message),
                captureLogcat);
            onFailure?.Invoke(error.Message);
            return false;
        }
        finally
        {
            ReleaseBusy();
        }
    }

    private void RecordVoiceUse(string text)
    {
        var next = TXZRemote.Core.Commands.VoiceHistory.Update(
            VoiceHistory.ToArray(),
            text,
            DateTimeOffset.UtcNow).ToArray();
        ReplaceVoiceHistory(next);
    }

    private void ReplaceVoiceHistory(IReadOnlyList<VoiceHistoryEntry> entries)
    {
        VoiceHistory.Clear();
        foreach (var entry in entries)
        {
            VoiceHistory.Add(entry);
        }

        settings.Update(value => value with
        {
            VoiceHistory = entries.ToList()
        });
        OnPropertyChanged(nameof(VoiceHistory));
    }

    private static string? Join(params string?[] values)
    {
        var parts = values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        return parts.Length == 0 ? null : string.Join("\n", parts);
    }
}
