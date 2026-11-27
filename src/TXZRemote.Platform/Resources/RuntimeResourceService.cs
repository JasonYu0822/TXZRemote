using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace TXZRemote.Platform.Resources;

public sealed class RuntimeResourceService
{
    private const string ManifestLogicalName = "TXZRemote.Platform.Resources.runtime-manifest.json";
    private static readonly Assembly ResourceAssembly = typeof(RuntimeResourceService).Assembly;
    private readonly SemaphoreSlim extractionGate = new(1, 1);
    private RuntimeResourcePaths? prepared;

    public static string DefaultRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TXZRemote",
            "runtime");

    public async Task<RuntimeResourcePaths> PrepareAsync(CancellationToken cancellationToken)
    {
        if (prepared is { } existing)
        {
            return existing;
        }

        await extractionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (prepared is not null)
            {
                return prepared;
            }

            var manifest = LoadManifest();
            var root = Path.GetFullPath(DefaultRoot);
            Directory.CreateDirectory(root);

            foreach (var file in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ExtractFileAsync(root, file, cancellationToken).ConfigureAwait(false);
            }

            prepared = new RuntimeResourcePaths(
                root,
                Path.Combine(root, "platform-tools", "adb.exe"),
                Path.Combine(root, "scrcpy-server"),
                Path.Combine(root, "txz-vmic.jar"),
                Path.Combine(root, "licenses", "scrcpy-LICENSE.txt"),
                Path.Combine(root, "app-icon.png"));
            return prepared;
        }
        finally
        {
            extractionGate.Release();
        }
    }

    private static RuntimeResourceManifest LoadManifest()
    {
        using var stream = ResourceAssembly.GetManifestResourceStream(ManifestLogicalName)
            ?? throw new InvalidOperationException($"缺少资源清单 {ManifestLogicalName}");
        return JsonSerializer.Deserialize(stream, RuntimeResourceJsonContext.Default.RuntimeResourceManifest)
            ?? throw new InvalidOperationException("运行时资源清单格式无效");
    }

    private static async Task ExtractFileAsync(
        string root,
        RuntimeResourceDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        var targetPath = ResolveTargetPath(root, descriptor.Path);
        if (File.Exists(targetPath)
            && string.Equals(
                await ComputeSha256Async(targetPath, cancellationToken).ConfigureAwait(false),
                descriptor.Sha256,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var source = ResourceAssembly.GetManifestResourceStream(descriptor.LogicalName)
            ?? throw new InvalidOperationException($"缺少嵌入资源 {descriptor.LogicalName}");
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        var bytes = buffer.ToArray();
        var actualHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!string.Equals(actualHash, descriptor.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"嵌入资源校验失败 {descriptor.Path}\n期望 {descriptor.Sha256}\n实际 {actualHash}");
        }

        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidOperationException($"资源目标路径无效 {targetPath}");
        Directory.CreateDirectory(directory);
        var temporary = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, targetPath, overwrite: true);
    }

    private static string ResolveTargetPath(string root, string relativePath)
    {
        var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var target = Path.GetFullPath(Path.Combine(root, normalized));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"资源路径越界 {relativePath}");
        }

        return target;
    }

    private static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 128,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}
