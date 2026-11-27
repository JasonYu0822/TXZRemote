namespace TXZRemote.Core.Commands;

internal static class JsText
{
    public static string Trim(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var start = 0;
        while (start < value.Length && IsWhitespace(value[start]))
        {
            start += 1;
        }

        var end = value.Length;
        while (end > start && IsWhitespace(value[end - 1]))
        {
            end -= 1;
        }

        return start == 0 && end == value.Length ? value : value[start..end];
    }

    public static bool ContainsWhitespace(string value)
    {
        foreach (var character in value)
        {
            if (IsWhitespace(character))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsWhitespace(char value)
    {
        return char.IsWhiteSpace(value) || value == '\uFEFF';
    }
}
