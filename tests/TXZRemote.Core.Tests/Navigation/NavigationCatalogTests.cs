using TXZRemote.Core.Domain;
using TXZRemote.Core.Navigation;
using Xunit;

namespace TXZRemote.Core.Tests.Navigation;

public sealed class NavigationCatalogTests
{
    [Fact]
    public void ContainsTheTenOriginalEntriesInTheirGroups()
    {
        Assert.Equal(10, NavigationCatalog.Items.Count);
        Assert.Equal(
            new[]
            {
                "文字指令",
                "语音注入",
                "设备画面",
                "连接管理",
                "位置模拟",
                "场景测试",
                "应用管理",
                "文件与录音",
                "ADB 命令",
                "操作记录"
            },
            NavigationCatalog.Items.Select(item => item.Label).ToArray());
        Assert.Equal(
            new[]
            {
                SectionId.Broadcast,
                SectionId.VirtualMic,
                SectionId.Mirror,
                SectionId.Pairing,
                SectionId.Location,
                SectionId.Tools,
                SectionId.Applications,
                SectionId.Files,
                SectionId.Command,
                SectionId.Logs
            },
            NavigationCatalog.Items.Select(item => item.Id).ToArray());
        Assert.Equal(
            new[] { NavigationGroup.Debug, NavigationGroup.Device, NavigationGroup.Tools },
            NavigationCatalog.Items.Select(item => item.Group).Distinct().ToArray());
        Assert.Equal(
            new[] { "调试", "设备", "工具" },
            NavigationCatalog.Groups.Select(group => group.Label).ToArray());
    }
}
