using System.Text.Json.Serialization;

namespace TXZRemote.Platform.Resources;

public sealed record RuntimeResourceManifest(
    int Version,
    IReadOnlyList<RuntimeResourceDescriptor> Files);

public sealed record RuntimeResourceDescriptor(
    string Path,
    string LogicalName,
    string Sha256);

public sealed record RuntimeResourcePaths(
    string Root,
    string AdbPath,
    string ScrcpyServerPath,
    string VirtualMicJarPath,
    string LicensePath,
    string AppIconPath);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RuntimeResourceManifest))]
internal sealed partial class RuntimeResourceJsonContext : JsonSerializerContext
{
}
