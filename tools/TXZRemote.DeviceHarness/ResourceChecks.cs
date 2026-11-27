namespace TXZRemote.DeviceHarness;

internal static class ResourceChecks
{
    public static void Add(
        HarnessReport report,
        string checkName,
        ResourceVerification resource)
    {
        if (!resource.Exists)
        {
            report.Fail(
                checkName,
                $"缺少资源 {resource.RelativePath}；manifest={resource.ManifestPath}");
            return;
        }

        if (resource.ActualSha256 is null)
        {
            report.Fail(
                checkName,
                $"无法读取资源 {resource.Path}；{resource.Error}");
            return;
        }

        if (resource.ManifestError is not null &&
            !resource.ManifestError.Contains(
                "不存在",
                StringComparison.Ordinal))
        {
            report.Fail(
                checkName,
                $"资源 manifest 无效: {resource.ManifestError}");
            return;
        }

        if (resource.ExpectedSha256 is null)
        {
            report.Warn(
                checkName,
                $"path={resource.Path} size={resource.SizeBytes} " +
                $"sha256={resource.ActualSha256[..12]}… manifest 未提供校验值" +
                $"{(resource.ManifestError is null ? "" : $" ({resource.ManifestError})")}");
            return;
        }

        if (!resource.HashMatches)
        {
            report.Fail(
                checkName,
                $"资源校验失败 path={resource.Path} size={resource.SizeBytes} " +
                $"expected={resource.ExpectedSha256} actual={resource.ActualSha256}");
            return;
        }

        report.Pass(
            checkName,
            $"path={resource.Path} size={resource.SizeBytes} " +
            $"sha256={resource.ActualSha256[..12]}…");
    }
}
