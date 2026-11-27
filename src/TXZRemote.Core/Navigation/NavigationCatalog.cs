using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Navigation;

public sealed record NavigationGroupDefinition(
    NavigationGroup Group,
    string Label);

public static class NavigationCatalog
{
    public static IReadOnlyList<NavigationGroupDefinition> Groups { get; } =
        Array.AsReadOnly(new[]
        {
            new NavigationGroupDefinition(NavigationGroup.Debug, "调试"),
            new NavigationGroupDefinition(NavigationGroup.Device, "设备"),
            new NavigationGroupDefinition(NavigationGroup.Tools, "工具")
        });

    public static IReadOnlyList<NavigationItem> Items { get; } =
        Array.AsReadOnly(new[]
        {
            new NavigationItem(
                SectionId.Broadcast,
                "文字指令",
                NavigationGroup.Debug,
                "发送文本广播并查看命令预览"),
            new NavigationItem(
                SectionId.VirtualMic,
                "语音注入",
                NavigationGroup.Debug,
                "检测能力、启动虚拟麦克风并注入语音"),
            new NavigationItem(
                SectionId.Mirror,
                "设备画面",
                NavigationGroup.Debug,
                "查看设备画面并转发键鼠操作"),
            new NavigationItem(
                SectionId.Pairing,
                "连接管理",
                NavigationGroup.Device,
                "管理 ADB 来源、无线连接与首次配对"),
            new NavigationItem(
                SectionId.Location,
                "位置模拟",
                NavigationGroup.Device,
                "设置测试坐标并恢复设备定位状态"),
            new NavigationItem(
                SectionId.Tools,
                "场景测试",
                NavigationGroup.Device,
                "倒车、调试页、通话与录音限制工具"),
            new NavigationItem(
                SectionId.Applications,
                "应用管理",
                NavigationGroup.Device,
                "查看进程并执行应用级操作"),
            new NavigationItem(
                SectionId.Files,
                "文件与录音",
                NavigationGroup.Tools,
                "截图、采集、导出与录音处理"),
            new NavigationItem(
                SectionId.Command,
                "ADB 命令",
                NavigationGroup.Tools,
                "输入自由 ADB 子命令并使用快捷操作"),
            new NavigationItem(
                SectionId.Logs,
                "操作记录",
                NavigationGroup.Tools,
                "查看调用明细、状态与输出")
        });
}
