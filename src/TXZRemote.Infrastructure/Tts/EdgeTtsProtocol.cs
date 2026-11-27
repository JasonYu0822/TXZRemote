using System.Globalization;
using System.Text;
using TXZRemote.Core.Tts;

namespace TXZRemote.Infrastructure.Tts;

public sealed record EdgeAudioFrame(string Header, byte[] Payload);

public static class EdgeTtsProtocol
{
    public const string Endpoint =
        "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1";
    public const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0";
    public const string Origin = "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold";
    public const string AcceptLanguage = "en-US,en;q=0.9";
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    private static readonly string[] Weekdays =
    [
        "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"
    ];

    private static readonly string[] Months =
    [
        "Jan", "Feb", "Mar", "Apr", "May", "Jun",
        "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"
    ];

    public static string NewRequestId()
    {
        return Guid.NewGuid().ToString("N").ToLowerInvariant();
    }

    public static string NewMuid()
    {
        return Guid.NewGuid().ToString("N").ToUpperInvariant();
    }

    public static string EdgeTimestamp(DateTimeOffset? date = null)
    {
        var utc = (date ?? DateTimeOffset.UtcNow).ToUniversalTime();
        return string.Concat(
            Weekdays[(int)utc.DayOfWeek],
            " ",
            Months[utc.Month - 1],
            " ",
            utc.Day.ToString("D2", CultureInfo.InvariantCulture),
            " ",
            utc.Year.ToString("D4", CultureInfo.InvariantCulture),
            " ",
            utc.Hour.ToString("D2", CultureInfo.InvariantCulture),
            ":",
            utc.Minute.ToString("D2", CultureInfo.InvariantCulture),
            ":",
            utc.Second.ToString("D2", CultureInfo.InvariantCulture),
            " GMT+0000 (Coordinated Universal Time)"
        );
    }

    public static string EscapeSsmlXml(string text)
    {
        var output = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case 0x26:
                    output.Append("&amp;");
                    break;
                case 0x3c:
                    output.Append("&lt;");
                    break;
                case 0x3e:
                    output.Append("&gt;");
                    break;
                case 0x27:
                    output.Append("&apos;");
                    break;
                case 0x22:
                    output.Append("&quot;");
                    break;
                default:
                    if (rune.Value is >= 0x00 and <= 0x08
                        || rune.Value is 0x0b or 0x0c
                        || rune.Value is >= 0x0e and <= 0x1f)
                    {
                        break;
                    }

                    output.Append(rune.ToString());
                    break;
            }
        }

        return output.ToString();
    }

    public static string BuildSsml(string text, string voiceId)
    {
        var voice = EdgeTtsVoiceCatalog.EdgeVoice(voiceId);
        return string.Concat(
            "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' ",
            "xml:lang='en-US'>",
            "<voice name='",
            EscapeSsmlXml(voice.Id),
            "'>",
            "<prosody pitch='+0Hz' rate='+0%' volume='+0%'>",
            EscapeSsmlXml(text.Trim()),
            "</prosody></voice></speak>"
        );
    }

    public static string BuildSpeechConfigFrame(string? timestamp = null)
    {
        return string.Concat(
            "X-Timestamp:",
            timestamp ?? EdgeTimestamp(),
            "\r\n",
            "Content-Type:application/json; charset=utf-8\r\n",
            "Path:speech.config\r\n\r\n",
            "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":",
            "{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},",
            "\"outputFormat\":\"",
            OutputFormat,
            "\"}}}}",
            "\r\n"
        );
    }

    public static string BuildSsmlFrame(
        string text,
        string voiceId,
        string? requestId = null,
        string? timestamp = null)
    {
        return string.Concat(
            "X-RequestId:",
            requestId ?? NewRequestId(),
            "\r\n",
            "Content-Type:application/ssml+xml\r\n",
            "X-Timestamp:",
            timestamp ?? EdgeTimestamp(),
            "Z\r\n",
            "Path:ssml\r\n\r\n",
            BuildSsml(text, voiceId)
        );
    }

    public static string BuildRequestUrl(double nowSeconds)
    {
        var connectionId = NewRequestId();
        var token = EdgeToken.Value(nowSeconds);
        return string.Concat(
            Endpoint,
            "?TrustedClientToken=",
            Uri.EscapeDataString(EdgeToken.TrustedClientToken),
            "&ConnectionId=",
            Uri.EscapeDataString(connectionId),
            "&Sec-MS-GEC=",
            Uri.EscapeDataString(token),
            "&Sec-MS-GEC-Version=",
            Uri.EscapeDataString(EdgeToken.ClientVersion)
        );
    }

    public static EdgeAudioFrame? ParseAudioFrame(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return null;
        }

        var headerLength = (data[0] << 8) | data[1];
        var headerStart = 2;
        var headerEnd = headerStart + headerLength;
        if (headerEnd > data.Length)
        {
            return null;
        }

        return new EdgeAudioFrame(
            Encoding.UTF8.GetString(data.Slice(headerStart, headerLength)),
            data[headerEnd..].ToArray()
        );
    }
}
