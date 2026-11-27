using System.Text.RegularExpressions;
using TXZRemote.Core.Commands;
using TXZRemote.Infrastructure.Pairing;

namespace TXZRemote.DeviceHarness;

internal static partial class PairSuite
{
    public static async Task RunAsync(HarnessContext context)
    {
        if (!await context.EnsureAdbAsync())
        {
            return;
        }

        var report = context.Report;
        var settings = context.EnsureSettingsLoaded();

        var check = await context.ProbeAsync(
            ["mdns", "check"],
            context.Options.Timeout);
        if (check.Ok && check.Result is not null)
        {
            report.Pass(
                "pair.mdns.check",
                HarnessText.FirstNonEmptyLine(check.Result.Combined));
        }
        else
        {
            report.Fail(
                "pair.mdns.check",
                check.Error ?? "adb mdns check 失败");
        }

        var services = await context.ProbeAsync(
            ["mdns", "services"],
            context.Options.Timeout);
        if (!services.Ok || services.Result is null)
        {
            report.Fail(
                "pair.mdns.services",
                services.Error ?? "adb mdns services 失败");
        }
        else
        {
            var records = DeviceProbe.ParseMdnsServices(
                services.Result.StdoutText);
            report.Pass(
                "pair.mdns.services",
                $"total={records.Count}");
            AddServiceCheck(
                report,
                records,
                "_adb-tls-pairing._tcp",
                "pair.mdns.pairing");
            AddServiceCheck(
                report,
                records,
                "_adb-tls-connect._tcp",
                "pair.mdns.connect");
        }

        CheckSavedAddress(
            report,
            "pair.params",
            settings.Value.PairHost ?? "",
            settings.Value.PairPort ?? "",
            "pair");
        CheckSavedAddress(
            report,
            "pair.connect.params",
            settings.Value.ConnectHost ?? "",
            settings.Value.ConnectPort ?? "",
            "connect");

        var pairing = new PairingService(
            context.Adb,
            new PairingOptions
            {
                AdbTimeout = context.Options.Timeout
            });
        var request = pairing.StartQrPairing();
        if (request is null)
        {
            report.Fail(
                "pair.qr.payload",
                "无法生成二维码配对请求");
        }
        else
        {
            var payload = request.Payload.StringValue;
            if (QrPayloadRegex().IsMatch(payload))
            {
                report.Pass(
                    "pair.qr.payload",
                    $"service={request.Payload.ServiceName} password=<redacted> " +
                    $"format=WIFI:T:ADB");
            }
            else
            {
                report.Fail(
                    "pair.qr.payload",
                    $"二维码 payload 格式无效: {payload}");
            }

            pairing.CancelQrPairing();
        }
    }

    private static void AddServiceCheck(
        HarnessReport report,
        IReadOnlyList<MdnsService> records,
        string type,
        string checkName)
    {
        var matches = records
            .Where(record => string.Equals(
                record.Type,
                type,
                StringComparison.Ordinal))
            .ToArray();
        if (matches.Length == 0)
        {
            report.Warn(
                checkName,
                $"未发现 {type}；没有设备正在配对或连接时属于正常状态");
            return;
        }

        var preview = string.Join(
            "; ",
            matches.Take(5).Select(
                record => $"{record.Instance} -> {record.Address}"));
        report.Pass(
            checkName,
            $"count={matches.Length} {preview}");
    }

    private static void CheckSavedAddress(
        HarnessReport report,
        string checkName,
        string host,
        string port,
        string command)
    {
        if (host.Trim().Length == 0 && port.Trim().Length == 0)
        {
            report.Pass(
                checkName,
                "未保存手动地址；二维码/mDNS 路径不依赖该字段");
            return;
        }

        var address = AdbEndpoint.MakeAddress(host, port);
        if (address is null)
        {
            report.Fail(
                checkName,
                $"保存的 {command} 地址无效: host={host} port={port}");
            return;
        }

        var preview = command == "pair"
            ? $"pair address={address} code=<not persisted>"
            : $"connect address={address}";
        report.Pass(checkName, preview);
    }

    [GeneratedRegex(@"^WIFI:T:ADB;S:[^;]+;P:\d{6,10};;$")]
    private static partial Regex QrPayloadRegex();
}
