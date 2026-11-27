namespace TXZRemote.App;

public sealed record ShellDeviceItem(
    string Serial,
    string DisplayName,
    string StateText,
    bool IsWireless,
    bool IsOnline,
    bool IsSelected,
    bool IsCopied)
{
    public bool HasState => StateText.Length > 0;

    public string CopyIcon => IsCopied ? "check" : "copy";

    public string CopyGlyph => IsCopied ? "\uE73E" : "\uE8C8";
}
