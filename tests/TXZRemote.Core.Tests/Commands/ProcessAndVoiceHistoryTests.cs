using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;
using Xunit;

namespace TXZRemote.Core.Tests.Commands;

public sealed class ProcessAndVoiceHistoryTests
{
    [Fact]
    public void ParsesPsOutputAndStripsApplicationSubprocessSuffixes()
    {
        var processes = ProcessListParser.Parse(
            "USER PID PPID VSZ RSS NAME\n" +
            "root 1 0 100 20 init\n" +
            "u0_a1 200 1 300 40 com.txznet.txz\n");

        Assert.Equal(
            new[] { "com.txznet.txz", "init" },
            processes.Select(process => process.Name).ToArray());
        Assert.Equal("200", processes[0].Pid);
        Assert.Equal("com.txznet.txz", ProcessListParser.ApplicationPackage(
            "com.txznet.txz:remote"));
    }

    [Fact]
    public void UpdatesVoiceHistoryCountsFavoritesAndLimits()
    {
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1_000_000);
        var history = VoiceHistory.Update(Array.Empty<VoiceHistoryEntry>(), "打开空调", start);
        history = VoiceHistory.Update(
            history,
            "打开空调",
            start.AddMilliseconds(1_000));

        var entry = Assert.Single(history);
        Assert.Equal(2, entry.UseCount);

        var favorite = new VoiceHistoryEntry(
            "收藏命令",
            1,
            start,
            true);
        var limited = VoiceHistory.Update(
            new[] { favorite },
            "新命令",
            start.AddMilliseconds(2_000),
            1);

        Assert.Equal("收藏命令", limited[0].Text);
        Assert.Single(limited);
    }

    [Fact]
    public void TogglesFavoritesAndChecksFavoriteLookup()
    {
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1_000_000);
        var history = VoiceHistory.ToggleFavorite(
            Array.Empty<VoiceHistoryEntry>(),
            " 收藏命令 ",
            start);

        var entry = Assert.Single(history);
        Assert.Equal(0, entry.UseCount);
        Assert.True(entry.IsFavorite);
        Assert.True(VoiceHistory.IsFavorite(history, "收藏命令"));

        history = VoiceHistory.ToggleFavorite(history, "收藏命令", start);
        Assert.False(history[0].IsFavorite);
        Assert.False(VoiceHistory.IsFavorite(history, "收藏命令"));
    }

    [Fact]
    public void ParsesTwoFieldPsRowsAndSortsNumericNamesNaturally()
    {
        var processes = ProcessListParser.Parse("12 foo\n2 b10\n1 b2\n");

        Assert.Equal("b2", processes[0].Name);
        Assert.Equal("b10", processes[1].Name);
        Assert.Equal("foo", processes[2].Name);
        Assert.Equal(string.Empty, processes[2].User);
        Assert.Equal("12", processes[2].Pid);

        var duplicateNames = ProcessListParser.Parse(
            "u 10 1 1 1 duplicate\nu 2 1 1 1 duplicate\n");
        Assert.Equal("2", duplicateNames[0].Pid);
        Assert.Equal("10", duplicateNames[1].Pid);
    }
}
