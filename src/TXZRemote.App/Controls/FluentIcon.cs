using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace TXZRemote.App.Controls;

public sealed class FluentIcon : FontIcon
{
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(
            nameof(Icon),
            typeof(string),
            typeof(FluentIcon),
            new PropertyMetadata("", OnIconChanged));

    private static readonly IReadOnlyDictionary<string, string> Glyphs =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Activity"] = "\uE9D9",
            ["Accept"] = "\uE8FB",
            ["Add"] = "\uE710",
            ["Back"] = "\uE72B",
            ["Home"] = "\uE80F",
            ["PowerButton"] = "\uE7E8",
            ["VolumeUp"] = "\uE995",
            ["VolumeDown"] = "\uE993",
            ["Calendar"] = "\uE787",
            ["Camera"] = "\uE722",
            ["Car"] = "\uE804",
            ["CheckMark"] = "\uE73E",
            ["ChevronDown"] = "\uE70D",
            ["ChevronLeft"] = "\uE76B",
            ["ChevronRight"] = "\uE76C",
            ["ChevronUp"] = "\uE70E",
            ["CircleRing"] = "\uEA3A",
            ["Clock"] = "\uE917",
            ["Contact"] = "\uE77B",
            ["Copy"] = "\uE8C8",
            ["Delete"] = "\uE74D",
            ["Document"] = "\uE8A5",
            ["Download"] = "\uE896",
            ["Edit"] = "\uE70F",
            ["Error"] = "\uE783",
            ["FavoriteStar"] = "\uE734",
            ["FavoriteStarFill"] = "\uE735",
            ["FileExplorerApp"] = "\uEC51",
            ["Folder"] = "\uE8B7",
            ["Forward"] = "\uE72A",
            ["FullScreen"] = "\uE740",
            ["Help"] = "\uE897",
            ["History"] = "\uE81C",
            ["Info"] = "\uE946",
            ["KeyboardClassic"] = "\uE765",
            ["Link"] = "\uE71B",
            ["List"] = "\uEA37",
            ["Location"] = "\uE81D",
            ["Lock"] = "\uE72E",
            ["MapPin"] = "\uE707",
            ["MapPin2"] = "\uE7B7",
            ["MapLayers"] = "\uE81E",
            ["Message"] = "\uE8BD",
            ["MicOff"] = "\uEC54",
            ["MicOn"] = "\uEC71",
            ["Microphone"] = "\uE720",
            ["More"] = "\uE712",
            ["Network"] = "\uE968",
            ["OpenFile"] = "\uE8E5",
            ["OpenPane"] = "\uE8A0",
            ["Pause"] = "\uE769",
            ["Phone"] = "\uE717",
            ["Photo"] = "\uE91B",
            ["Pin"] = "\uE718",
            ["Play"] = "\uE768",
            ["Refresh"] = "\uE72C",
            ["Remove"] = "\uE738",
            ["Repair"] = "\uE90F",
            ["Search"] = "\uE721",
            ["Send"] = "\uE724",
            ["Settings"] = "\uE713",
            ["Shield"] = "\uEA18",
            ["Speakers"] = "\uE7F5",
            ["Stop"] = "\uE71A",
            ["Stopwatch"] = "\uE916",
            ["Sync"] = "\uE895",
            ["Tablet"] = "\uE70A",
            ["TVMonitor"] = "\uE7F4",
            ["Undo"] = "\uE7A7",
            ["Unlock"] = "\uE785",
            ["Video"] = "\uE714",
            ["View"] = "\uE890",
            ["Warning"] = "\uE7BA",
            ["Wifi"] = "\uE701",
            ["World"] = "\uE909",
            ["ZoomIn"] = "\uE8A3",
            ["ZoomOut"] = "\uE71F",
            ["activity"] = "\uE9D9",
            ["alignLeft"] = "\uE8E4",
            ["archive"] = "\uEA35",
            ["arrowDown"] = "\uE74B",
            ["arrowLeft"] = "\uE72B",
            ["arrowRight"] = "\uE72A",
            ["arrowUp"] = "\uE74A",
            ["audio"] = "\uE8D6",
            ["bug"] = "\uEBE8",
            ["camera"] = "\uE722",
            ["car"] = "\uE804",
            ["carRear"] = "\uE804",
            ["check"] = "\uE73E",
            ["chevronDown"] = "\uE70D",
            ["chevronLeft"] = "\uE76B",
            ["chevronRight"] = "\uE76C",
            ["chevronUp"] = "\uE70E",
            ["circle"] = "\uEA3A",
            ["clock"] = "\uE917",
            ["close"] = "\uE711",
            ["confirm"] = "\uE930",
            ["copy"] = "\uE8C8",
            ["disc"] = "\uE90B",
            ["download"] = "\uE896",
            ["favorite"] = "\uE734",
            ["fileAudio"] = "\uE8B7",
            ["fileSearch"] = "\uE8B7",
            ["history"] = "\uE81C",
            ["independent"] = "\uE7F4",
            ["info"] = "\uE946",
            ["location"] = "\uE81D",
            ["locate"] = "\uE81D",
            ["lock"] = "\uE72E",
            ["mic"] = "\uE720",
            ["moon"] = "\uE708",
            ["monitor"] = "\uE7F4",
            ["monitorOff"] = "\uE7F4",
            ["monitorPlay"] = "\uE768",
            ["navApplications"] = "\uE71D",
            ["navBroadcast"] = "\uE8BD",
            ["navCommand"] = "\uE756",
            ["navFiles"] = "\uE8B7",
            ["navLocation"] = "\uE81D",
            ["navLogs"] = "\uE81C",
            ["navMirror"] = "\uE7F4",
            ["navPairing"] = "\uE703",
            ["navTools"] = "\uE90F",
            ["navVirtualMic"] = "\uE720",
            ["pause"] = "\uE769",
            ["pencil"] = "\uE70F",
            ["play"] = "\uE768",
            ["qr"] = "\uED14",
            ["reapply"] = "\uE72C",
            ["refresh"] = "\uE72C",
            ["search"] = "\uE721",
            ["send"] = "\uE724",
            ["sidebarCollapse"] = "\uE8A0",
            ["sidebarExpand"] = "\uE89F",
            ["speaker"] = "\uE7F5",
            ["spinner"] = "\uE895",
            ["stethoscope"] = "\uE95E",
            ["stop"] = "\uE71A",
            ["success"] = "\uE930",
            ["target"] = "\uE718",
            ["unlock"] = "\uE785",
            ["warning"] = "\uE7BA",
            ["wifi"] = "\uE701",
            ["wifiOff"] = "\uE7BA"
        };

    public FluentIcon()
    {
        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons");
        FontSize = 16;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsTabStop = false;
        IsHitTestVisible = false;
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    private static void OnIconChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs args)
    {
        if (sender is FluentIcon icon)
        {
            icon.Glyph = Glyphs.TryGetValue(icon.Icon, out var glyph)
                ? glyph
                : "";
            icon.Visibility = glyph is null || glyph.Length == 0
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }
}
