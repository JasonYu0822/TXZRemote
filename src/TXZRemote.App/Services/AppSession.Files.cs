using TXZRemote.Core.Domain;
using TXZRemote.Core.Rf;
using TXZRemote.Infrastructure.Files;

namespace TXZRemote.App.Services;

public partial class AppSession
{
    public async Task CaptureScreenshotAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reason = DeviceToolBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, "无法截图", reason);
            return;
        }

        var serial = TargetSerial;
        if (serial is null || !AcquireBusy())
        {
            return;
        }

        try
        {
            var output = await adb.RunAsync(
                ["-s", serial, "exec-out", "screencap", "-p"],
                TimeSpan.FromSeconds(30),
                cancellationToken);
            if (!output.IsSuccess)
            {
                Log(LogLevel.Error, "截图失败", output.Combined);
                return;
            }

            try
            {
                FileSupport.EnsurePng(output.Stdout);
            }
            catch
            {
                Log(LogLevel.Error, "截图失败", "adb 没有返回 PNG 数据");
                return;
            }

            await File.WriteAllBytesAsync(path, output.Stdout, cancellationToken);
            Log(LogLevel.Success, "截图已保存", path);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "截图出错", error.Message);
        }
        finally
        {
            ReleaseBusy();
        }
    }

    public async Task ExportRemoteZipAsync(
        string remotePath,
        string archivePrefix,
        string directory,
        CancellationToken cancellationToken = default)
    {
        var reason = DeviceToolBlockingReason;
        if (reason.Length > 0)
        {
            Log(LogLevel.Warning, "无法导出", reason);
            return;
        }

        var serial = TargetSerial;
        if (serial is null || !AcquireBusy())
        {
            return;
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            $"TXZRemote-{Guid.NewGuid():N}");
        var contents = Path.Combine(root, archivePrefix);
        try
        {
            Directory.CreateDirectory(root);
            var output = await adb.RunAsync(
                ["-s", serial, "pull", remotePath, contents],
                TimeSpan.FromSeconds(180),
                cancellationToken);
            if (!output.IsSuccess ||
                TXZRemote.Core.Commands.AdbCommandBuilder.AdbOutputIndicatesFailure(output.Combined))
            {
                Log(
                    LogLevel.Error,
                    "导出失败",
                    output.Combined.Length > 0
                        ? output.Combined
                        : $"adb exit {output.ExitCode}");
                return;
            }

            if (!Directory.Exists(contents) && !File.Exists(contents))
            {
                Log(LogLevel.Error, "导出失败", $"设备上没有找到 {remotePath}");
                return;
            }

            if (File.Exists(contents))
            {
                var normalized = Path.Combine(root, archivePrefix);
                Directory.CreateDirectory(normalized);
                File.Move(
                    contents,
                    Path.Combine(normalized, Path.GetFileName(contents)),
                    overwrite: true);
                contents = normalized;
            }

            var archive = FileSupport.UniqueArchivePath(directory, archivePrefix);
            await FileSupport.ZipDirectoryAsync(
                contents,
                archive,
                keepParent: true,
                cancellationToken);
            Log(LogLevel.Success, "导出完成", $"{archive}\n{output.Combined}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "导出出错", error.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch
            {
            }

            ReleaseBusy();
        }
    }

    public async Task DecodeRfAsync(
        string inputPath,
        string outputPath,
        string userKey,
        CancellationToken cancellationToken = default)
    {
        if (!AcquireBusy())
        {
            Log(LogLevel.Warning, "RF 录音解码未执行", "等待当前操作完成");
            return;
        }

        try
        {
            var data = await File.ReadAllBytesAsync(inputPath, cancellationToken);
            var key = userKey.Trim();
            var decoded = await FileSupport.WriteRfWavAsync(
                data,
                outputPath,
                string.IsNullOrEmpty(key) ? RfRecordCodec.DefaultUserKey : key,
                inputPath,
                cancellationToken);
            DecodedAudioPath = outputPath;
            Log(
                LogLevel.Success,
                "RF 录音已解码",
                string.Join(
                    "\n",
                    new[]
                    {
                        $"录音类型  {RfRecordCodec.RecordTypeText(decoded.Record.Metadata.RecordType)}",
                        $"采样率  {decoded.Record.Metadata.SampleRate} Hz",
                        $"UID  {decoded.Record.Metadata.Uid}",
                        decoded.Record.Metadata.Result.Length > 0
                            ? $"识别结果  {System.Text.Encoding.UTF8.GetString(decoded.Record.Metadata.Result)}"
                            : null,
                        $"PCM 大小  {decoded.Pcm.Length} 字节",
                        outputPath
                    }.Where(value => value is not null)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "RF 录音解码失败", error.Message);
        }
        finally
        {
            ReleaseBusy();
        }
    }
}
