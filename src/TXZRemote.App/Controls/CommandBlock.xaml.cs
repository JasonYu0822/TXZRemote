using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace TXZRemote.App.Controls;

public sealed partial class CommandBlock : UserControl
{
    public static readonly DependencyProperty IsPrimaryProperty =
        DependencyProperty.Register(
            nameof(IsPrimary),
            typeof(bool),
            typeof(CommandBlock),
            new PropertyMetadata(false, OnIsPrimaryChanged));

    private bool expanded;

    public CommandBlock()
    {
        InitializeComponent();
    }

    public string Command
    {
        get => CommandText.Text == "—" ? "" : CommandText.Text;
        set
        {
            var normalized = value ?? "";
            CommandText.Text = normalized.Length == 0 ? "—" : normalized;
            ApplyTextColor(normalized.Length == 0);
            ExpandButton.Visibility = normalized.Length > 88
                ? Visibility.Visible
                : Visibility.Collapsed;
            ExpandSpacer.Visibility = normalized.Length > 88
                ? Visibility.Collapsed
                : Visibility.Visible;
            CopyButton.IsEnabled = normalized.Length > 0;
            expanded = false;
            ApplyExpandedState();
        }
    }

    public bool IsPrimary
    {
        get => (bool)GetValue(IsPrimaryProperty);
        set => SetValue(IsPrimaryProperty, value);
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        expanded = !expanded;
        ExpandGlyph.Glyph = expanded ? "\uE738" : "\uE710";
        ToolTipService.SetToolTip(
            ExpandButton,
            expanded ? "收起命令" : "展开命令");
        ApplyExpandedState();
    }

    private void ApplyExpandedState()
    {
        CommandText.TextWrapping = expanded ? TextWrapping.Wrap : TextWrapping.NoWrap;
        if (expanded)
        {
            CommandText.MaxWidth = Math.Max(200, ActualWidth - 60);
        }
        else
        {
            CommandText.MaxWidth = double.PositiveInfinity;
        }
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Command.Length == 0)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(Command);
        Clipboard.SetContent(package);
        CopyGlyph.Glyph = "\uE73E";
        CopyGlyph.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SuccessBrush"];
        await Task.Delay(TimeSpan.FromSeconds(1.2));
        CopyGlyph.Glyph = "\uE8C8";
        CopyGlyph.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["MutedBrush"];
    }

    private static void OnIsPrimaryChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs args)
    {
        if (sender is CommandBlock block)
        {
            block.ApplyTextColor(block.Command.Length == 0);
        }
    }

    private void ApplyTextColor(bool empty)
    {
        var key = empty
            ? "TertiaryBrush"
            : IsPrimary
                ? "TextBrush"
                : "MutedBrush";
        CommandText.Foreground =
            (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];
    }
}
