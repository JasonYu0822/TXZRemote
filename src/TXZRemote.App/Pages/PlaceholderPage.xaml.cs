using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Navigation;

namespace TXZRemote.App.Pages;

public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var section = e.Parameter switch
        {
            PageNavigationContext context => context.Section,
            SectionId value => value,
            _ => SectionId.Pairing
        };
        var item = NavigationCatalog.Items.First(entry => entry.Id == section);
        TitleText.Text = item.Label;
        SummaryText.Text = item.Group switch
        {
            NavigationGroup.Debug => $"调试 · {item.Summary}",
            NavigationGroup.Device => $"设备 · {item.Summary}",
            _ => $"工具 · {item.Summary}"
        };
        SectionKeyText.Text = $"Section = {section}";
    }
}
