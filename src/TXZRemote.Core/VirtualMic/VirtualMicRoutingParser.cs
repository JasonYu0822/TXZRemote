using System.Globalization;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.VirtualMic;

public static class VirtualMicRoutingParser
{
    private const string SessionMarker = "Session ID: ";
    private const string UidMarker = "; uid ";
    private const string StateMarker = "; State: ";

    public static bool IsRemoteSubmix(VirtualMicRecord record)
    {
        return record.Device.Contains(
            "AUDIO_DEVICE_IN_REMOTE_SUBMIX",
            StringComparison.Ordinal);
    }

    public static bool IsActiveRecord(VirtualMicRecord record)
    {
        return record.State == "Active";
    }

    public static string RecordDeviceName(VirtualMicRecord record)
    {
        return ShortDevice(record.Device);
    }

    public static string ShortDevice(string device)
    {
        var comma = device.IndexOf(',');
        return comma >= 0 ? device[..comma] : device;
    }

    public static IReadOnlyList<VirtualMicRecord> ParseRecords(
        string dump,
        int uid)
    {
        const string inputsMarker = "Inputs (";
        var inputsIndex = dump.IndexOf(inputsMarker, StringComparison.Ordinal);
        if (inputsIndex < 0)
        {
            return Array.Empty<VirtualMicRecord>();
        }

        var afterInputs = dump[(inputsIndex + inputsMarker.Length)..];
        var totalEffectsIndex = afterInputs.IndexOf(
            "Total Effects",
            StringComparison.Ordinal);
        var section = totalEffectsIndex >= 0
            ? afterInputs[..totalEffectsIndex]
            : afterInputs;

        var device = "UNKNOWN";
        var records = new List<VirtualMicRecord>();
        foreach (var rawLine in section.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Contains("Port ID:", StringComparison.Ordinal) &&
                line.Contains("; 0x", StringComparison.Ordinal))
            {
                device = "UNKNOWN";
            }

            var devicesIndex = line.IndexOf(
                "Devices: ",
                StringComparison.Ordinal);
            if (devicesIndex >= 0)
            {
                device = line[(devicesIndex + "Devices: ".Length)..].Trim();
                continue;
            }

            var sessionIndex = line.IndexOf(
                SessionMarker,
                StringComparison.Ordinal);
            var uidIndex = line.IndexOf(UidMarker, StringComparison.Ordinal);
            var stateIndex = line.IndexOf(
                StateMarker,
                StringComparison.Ordinal);
            if (sessionIndex < 0 ||
                uidIndex < 0 ||
                stateIndex < 0 ||
                uidIndex < sessionIndex ||
                uidIndex < sessionIndex + SessionMarker.Length ||
                stateIndex < uidIndex ||
                stateIndex < uidIndex + UidMarker.Length)
            {
                continue;
            }

            var parsedUidText = line[
                (uidIndex + UidMarker.Length)..stateIndex].Trim();
            if (!int.TryParse(
                    parsedUidText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsedUid) ||
                parsedUid != uid)
            {
                continue;
            }

            var sessionText = line[
                (sessionIndex + SessionMarker.Length)..uidIndex]
                .Trim(' ', ';');
            if (!TryParseJsInteger(sessionText, out var session))
            {
                continue;
            }

            var state = line[(stateIndex + StateMarker.Length)..].Trim();
            records.Add(new VirtualMicRecord(session, device, state));
        }

        return records;
    }

    public static IReadOnlyList<VirtualMicRecord> RecordsFromPolicyDump(
        string dump,
        int uid)
    {
        return ParseRecords(dump, uid);
    }

    public static VirtualMicRoutingState StateFromRecords(
        IReadOnlyList<VirtualMicRecord> records)
    {
        var activeSubmix = records.FirstOrDefault(
            entry => IsRemoteSubmix(entry) && IsActiveRecord(entry));
        if (activeSubmix is not null)
        {
            return new VirtualMicRoutingState(
                VirtualMicRoutingKind.Submix,
                activeSubmix.Device,
                Active: true);
        }

        var active = records.FirstOrDefault(IsActiveRecord);
        if (active is not null)
        {
            return new VirtualMicRoutingState(
                VirtualMicRoutingKind.Physical,
                active.Device);
        }

        var submix = records.FirstOrDefault(IsRemoteSubmix);
        if (submix is not null)
        {
            return new VirtualMicRoutingState(
                VirtualMicRoutingKind.Submix,
                submix.Device,
                Active: false);
        }

        return records.Count > 0
            ? new VirtualMicRoutingState(
                VirtualMicRoutingKind.Physical,
                records[0].Device)
            : new VirtualMicRoutingState(VirtualMicRoutingKind.NoRecord);
    }

    public static string RoutingText(VirtualMicRoutingState state)
    {
        return state.Kind switch
        {
            VirtualMicRoutingKind.Unknown => "等待检查录音来源",
            VirtualMicRoutingKind.NoRecord => "等待目标应用录音",
            VirtualMicRoutingKind.Physical =>
                $"物理麦克风  {ShortDevice(state.Device ?? string.Empty)}",
            VirtualMicRoutingKind.Submix when state.Active =>
                "虚拟输入正在录音",
            VirtualMicRoutingKind.Submix =>
                $"虚拟输入已就绪，等待录音（{ShortDevice(state.Device ?? string.Empty)}）",
            _ => "等待检查录音来源"
        };
    }

    private static bool TryParseJsInteger(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (!double.TryParse(
                text,
                NumberStyles.Float | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            !double.IsFinite(parsed) ||
            Math.Truncate(parsed) != parsed ||
            parsed < int.MinValue ||
            parsed > int.MaxValue)
        {
            return false;
        }

        value = (int)parsed;
        return true;
    }
}
