using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace TXZRemote.Core.Commands;

public sealed record ParsedEndpoint(string Host, int Port);

public static class AdbEndpoint
{
    private static readonly Regex PortPattern = new(
        @"^\+?[0-9]+$",
        RegexOptions.CultureInvariant);

    public static string? MakeAddress(string host, string port)
    {
        var trimmedHost = JsText.Trim(host);
        var trimmedPort = JsText.Trim(port);
        var portNumber = IntegerToken(trimmedPort);
        if (trimmedHost.Length == 0 || portNumber is null)
        {
            return null;
        }

        if (trimmedHost[0] == '[')
        {
            return trimmedHost.Contains("]:", StringComparison.Ordinal)
                ? trimmedHost
                : $"{trimmedHost}:{trimmedPort}";
        }

        var colonCount = trimmedHost.Count(character => character == ':');
        if (colonCount == 1)
        {
            var embedded = trimmedHost[(trimmedHost.LastIndexOf(':') + 1)..];
            return IntegerToken(embedded) is not null ? trimmedHost : null;
        }

        if (colonCount > 1)
        {
            return $"[{trimmedHost}]:{trimmedPort}";
        }

        return $"{trimmedHost}:{trimmedPort}";
    }

    public static ParsedEndpoint? Parse(string address)
    {
        if (address.StartsWith("[", StringComparison.Ordinal))
        {
            var close = address.IndexOf(']');
            if (close < 0)
            {
                return null;
            }

            var host = address[1..close];
            var rest = address[(close + 1)..];
            if (!rest.StartsWith(":", StringComparison.Ordinal))
            {
                return null;
            }

            var port = IntegerToken(rest[1..]);
            return port is null
                ? (ParsedEndpoint?)null
                : new ParsedEndpoint(host, port.Value);
        }

        var colon = address.LastIndexOf(':');
        if (colon < 0)
        {
            return null;
        }

        var parsedHost = address[..colon];
        var parsedPort = IntegerToken(address[(colon + 1)..]);
        if (parsedHost.Length == 0 || parsedPort is null)
        {
            return null;
        }

        return new ParsedEndpoint(parsedHost, parsedPort.Value);
    }

    public static string? HostPart(string address)
    {
        return Parse(address)?.Host;
    }

    private static int? IntegerToken(string value)
    {
        if (!PortPattern.IsMatch(value))
        {
            return null;
        }

        if (!BigInteger.TryParse(
                value,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var number))
        {
            return null;
        }

        return number >= 1 && number <= 65_535
            ? (int)number
            : (int?)null;
    }
}
