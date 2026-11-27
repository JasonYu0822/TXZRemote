using TXZRemote.Core.Domain;
using TXZRemote.Core.Logging;

namespace TXZRemote.App.Services;

public partial class AppSession
{
    public string Log(LogLevel level, string text, string? detail = null, bool? captureLogcat = null)
    {
        var id = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..22];
        var entry = new LogEntry(id, DateTimeOffset.UtcNow, level, text, detail);
        Logs.Add(entry);
        while (Logs.Count > LogLimit)
        {
            Logs.RemoveAt(0);
        }

        OnPropertyChanged(nameof(Logs));
        if (Logcat.ShouldCaptureForLog(level, captureLogcat))
        {
            ScheduleLogcatCapture(id);
        }

        return id;
    }

    private void ScheduleLogcatCapture(string entryId)
    {
        if (stopped || !CaptureLogcatOnLog || adb.BinaryPath is null || TargetSerial is null)
        {
            return;
        }

        var serial = TargetSerial;
        lock (logcatSync)
        {
            if (pendingLogcat >= LogcatQueueGate.MaximumQueued)
            {
                AppendLogDetail(entryId, Logcat.QueueFullSection);
                return;
            }

            pendingLogcat += 1;
        }

        var previous = logcatTail;
        logcatTail = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            try
            {
                if (stopped || !CaptureLogcatOnLog)
                {
                    return;
                }

                string section;
                try
                {
                    var output = await adb.RunAsync(
                        Logcat.Args(serial),
                        TimeSpan.FromSeconds(4),
                        CancellationToken.None).ConfigureAwait(false);
                    section = Logcat.FormatSection(new LogcatOutput(
                        output.IsSuccess,
                        output.ExitCode,
                        output.Combined));
                }
                catch (Exception error)
                {
                    section = $"--- logcat 最近 {Logcat.LineLimit} 行 ---\n读取失败\n{error.Message}";
                }

                Dispatch(() => AppendLogDetail(entryId, section));
            }
            finally
            {
                lock (logcatSync)
                {
                    pendingLogcat = Math.Max(0, pendingLogcat - 1);
                }
            }
        });
    }

    private void AppendLogDetail(string entryId, string section)
    {
        for (var index = 0; index < Logs.Count; index += 1)
        {
            if (!string.Equals(Logs[index].Id, entryId, StringComparison.Ordinal))
            {
                continue;
            }

            var entry = Logs[index];
            Logs[index] = entry with
            {
                Detail = string.Join(
                    "\n",
                    new[] { entry.Detail, section }.Where(value => !string.IsNullOrEmpty(value)))
            };
            OnPropertyChanged(nameof(Logs));
            return;
        }
    }
}
