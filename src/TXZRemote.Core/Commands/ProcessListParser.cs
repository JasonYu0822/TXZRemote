using System.Globalization;
using System.Text.RegularExpressions;
using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public static class ProcessListParser
{
    private static readonly Regex LineBreakPattern = new(
        @"\r?\n",
        RegexOptions.CultureInvariant);

    private static readonly Regex WhitespacePattern = new(
        @"\s+",
        RegexOptions.CultureInvariant);

    private static readonly Regex DigitsPattern = new(
        @"^[0-9]+$",
        RegexOptions.CultureInvariant);

    public static IReadOnlyList<ProcessInfo> Parse(string output)
    {
        var result = new List<ProcessInfo>();

        foreach (var rawLine in LineBreakPattern.Split(output))
        {
            var line = JsText.Trim(rawLine);
            if (line.Length == 0)
            {
                continue;
            }

            var fields = WhitespacePattern
                .Split(line)
                .Where(field => field.Length > 0)
                .ToArray();
            if (fields.Length < 2)
            {
                continue;
            }

            var firstUpper = fields[0].ToUpperInvariant();
            if (firstUpper == "USER" || firstUpper == "PID")
            {
                continue;
            }

            if (fields.Length == 2 && DigitsPattern.IsMatch(fields[0]))
            {
                result.Add(new ProcessInfo(
                    string.Empty,
                    fields[0],
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    fields[1]));
                continue;
            }

            if (fields.Length >= 6 && DigitsPattern.IsMatch(fields[1]))
            {
                result.Add(new ProcessInfo(
                    fields[0],
                    fields[1],
                    fields[2],
                    fields[3],
                    fields[4],
                    fields[^1]));
            }
        }

        return result
            .OrderBy(process => process, ProcessInfoComparer.Instance)
            .ToList();
    }

    public static string ApplicationPackage(string name)
    {
        var separator = name.IndexOf(':');
        return separator >= 0 ? name[..separator] : name;
    }

    public static bool IsApplicationProcess(ProcessInfo process)
    {
        return process.Name.IndexOf('.') >= 0 &&
            !process.Name.StartsWith("[", StringComparison.Ordinal);
    }

    private sealed class ProcessNameComparer : IComparer<string>
    {
        public static ProcessNameComparer Instance { get; } = new();

        public int Compare(string? left, string? right)
        {
            left ??= string.Empty;
            right ??= string.Empty;

            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length && rightIndex < right.Length)
            {
                var leftDigit = char.IsDigit(left[leftIndex]);
                var rightDigit = char.IsDigit(right[rightIndex]);
                if (leftDigit && rightDigit)
                {
                    var comparison = CompareNumericRun(
                        left,
                        ref leftIndex,
                        right,
                        ref rightIndex);
                    if (comparison != 0)
                    {
                        return comparison;
                    }

                    continue;
                }

                var leftEnd = leftIndex;
                while (leftEnd < left.Length && !char.IsDigit(left[leftEnd]))
                {
                    leftEnd += 1;
                }

                var rightEnd = rightIndex;
                while (rightEnd < right.Length && !char.IsDigit(right[rightEnd]))
                {
                    rightEnd += 1;
                }

                var textComparison = CultureInfo.CurrentCulture.CompareInfo.Compare(
                    left[leftIndex..leftEnd],
                    right[rightIndex..rightEnd],
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
                if (textComparison != 0)
                {
                    return textComparison;
                }

                leftIndex = leftEnd;
                rightIndex = rightEnd;
            }

            if (leftIndex < left.Length)
            {
                return 1;
            }

            if (rightIndex < right.Length)
            {
                return -1;
            }

            return 0;
        }

        private static int CompareNumericRun(
            string left,
            ref int leftIndex,
            string right,
            ref int rightIndex)
        {
            var leftEnd = leftIndex;
            while (leftEnd < left.Length && char.IsDigit(left[leftEnd]))
            {
                leftEnd += 1;
            }

            var rightEnd = rightIndex;
            while (rightEnd < right.Length && char.IsDigit(right[rightEnd]))
            {
                rightEnd += 1;
            }

            var leftSignificant = leftIndex;
            while (leftSignificant < leftEnd && left[leftSignificant] == '0')
            {
                leftSignificant += 1;
            }

            var rightSignificant = rightIndex;
            while (rightSignificant < rightEnd && right[rightSignificant] == '0')
            {
                rightSignificant += 1;
            }

            var leftLength = leftEnd - leftSignificant;
            var rightLength = rightEnd - rightSignificant;
            var comparison = leftLength.CompareTo(rightLength);
            if (comparison != 0)
            {
                leftIndex = leftEnd;
                rightIndex = rightEnd;
                return comparison;
            }

            comparison = string.CompareOrdinal(
                left,
                leftSignificant,
                right,
                rightSignificant,
                leftLength);
            leftIndex = leftEnd;
            rightIndex = rightEnd;
            return comparison;
        }
    }

    private sealed class ProcessInfoComparer : IComparer<ProcessInfo>
    {
        public static ProcessInfoComparer Instance { get; } = new();

        public int Compare(ProcessInfo? left, ProcessInfo? right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }

            if (left is null)
            {
                return -1;
            }

            if (right is null)
            {
                return 1;
            }

            if (string.Equals(left.Name, right.Name, StringComparison.Ordinal))
            {
                return PidValue(left.Pid).CompareTo(PidValue(right.Pid));
            }

            return ProcessNameComparer.Instance.Compare(left.Name, right.Name);
        }

        private static long PidValue(string pid)
        {
            return long.TryParse(
                pid,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var value)
                ? value
                : 9_007_199_254_740_991L;
        }
    }
}
