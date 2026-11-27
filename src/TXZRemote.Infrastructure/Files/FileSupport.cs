using System.Globalization;
using System.IO.Compression;
using TXZRemote.Core.Rf;

namespace TXZRemote.Infrastructure.Files;

public static class FileSupport
{
    private static readonly byte[] PngSignature =
    [
        0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a
    ];

    public static string Timestamp(DateTime? now = null)
    {
        return (now ?? DateTime.Now).ToString(
            "yyyyMMdd_HHmmss",
            CultureInfo.InvariantCulture
        );
    }

    public static string UniqueArchivePath(
        string directory,
        string prefix,
        DateTime? now = null)
    {
        var baseName = $"{prefix}_{Timestamp(now)}";
        var candidate = Path.Combine(directory, $"{baseName}.zip");
        var index = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{baseName}_{index}.zip");
            index += 1;
        }

        return candidate;
    }

    public static bool IsPng(ReadOnlySpan<byte> data)
    {
        if (data.Length < PngSignature.Length)
        {
            return false;
        }

        for (var index = 0; index < PngSignature.Length; index += 1)
        {
            if (data[index] != PngSignature[index])
            {
                return false;
            }
        }

        return true;
    }

    public static void EnsurePng(ReadOnlySpan<byte> data)
    {
        if (!IsPng(data))
        {
            throw new InvalidDataException("文件不是有效的 PNG 图片");
        }
    }

    public static async Task ZipDirectoryAsync(
        string sourceDirectory,
        string archivePath,
        bool keepParent = true,
        CancellationToken cancellationToken = default)
    {
        var fullSource = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(fullSource))
        {
            throw new DirectoryNotFoundException(
                $"目录不存在：{sourceDirectory}"
            );
        }

        var fullArchive = Path.GetFullPath(archivePath);
        var parent = Path.GetDirectoryName(fullArchive);
        if (string.IsNullOrEmpty(parent))
        {
            throw new ArgumentException("归档路径没有父目录", nameof(archivePath));
        }

        Directory.CreateDirectory(parent);
        var temporary = $"{fullArchive}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             useAsync: true))
            {
                using (var archive = new ZipArchive(
                           file,
                           ZipArchiveMode.Create,
                           leaveOpen: true))
                {
                    var parentName = Path.GetFileName(
                        Path.TrimEndingDirectorySeparator(fullSource)
                    );
                    foreach (var path in Directory.EnumerateFiles(
                                 fullSource,
                                 "*",
                                 SearchOption.AllDirectories))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var relative = Path.GetRelativePath(fullSource, path)
                            .Replace('\\', '/');
                        var entryName = keepParent
                            ? $"{parentName}/{relative}"
                            : relative;
                        var entry = archive.CreateEntry(
                            entryName,
                            CompressionLevel.SmallestSize
                        );
                        await using var input = new FileStream(
                            path,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.Read,
                            64 * 1024,
                            useAsync: true
                        );
                        await using var output = entry.Open();
                        await input.CopyToAsync(
                            output,
                            64 * 1024,
                            cancellationToken
                        );
                    }
                }
            }

            File.Move(temporary, fullArchive, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    public static async Task<RfDecodedRecord> WriteRfWavAsync(
        ReadOnlyMemory<byte> rfData,
        string outputPath,
        string userKey = RfRecordCodec.DefaultUserKey,
        string sourceName = "",
        CancellationToken cancellationToken = default)
    {
        var decoded = RfRecordCodec.Decode(
            rfData.Span,
            userKey,
            sourceName
        );
        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(
            fullPath,
            decoded.Wav,
            cancellationToken
        ).ConfigureAwait(false);
        return decoded;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}
