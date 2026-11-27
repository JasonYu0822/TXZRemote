using TXZRemote.Core.Lifecycle;
using Xunit;

namespace TXZRemote.Core.Tests.Lifecycle;

public sealed class ShutdownCoordinatorTests
{
    [Fact]
    public async Task RunsParticipantsInOrder()
    {
        var events = new List<string>();
        var coordinator = new ShutdownCoordinator(
        [
            new Participant("second", 2, TimeSpan.FromSeconds(1), _ =>
            {
                events.Add("second");
                return Task.CompletedTask;
            }),
            new Participant("first", 1, TimeSpan.FromSeconds(1), _ =>
            {
                events.Add("first");
                return Task.CompletedTask;
            })
        ]);

        var result = await coordinator.RunAsync(TimeSpan.FromSeconds(2));

        Assert.False(result.TimedOut);
        Assert.Equal(["first", "second"], events);
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public async Task StepTimeoutDoesNotBlockRemainingParticipants()
    {
        var completed = false;
        var coordinator = new ShutdownCoordinator(
        [
            new Participant(
                "slow",
                1,
                TimeSpan.FromMilliseconds(30),
                async token =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                }),
            new Participant(
                "fast",
                2,
                TimeSpan.FromSeconds(1),
                _ =>
                {
                    completed = true;
                    return Task.CompletedTask;
                })
        ]);

        var result = await coordinator.RunAsync(TimeSpan.FromSeconds(2));

        Assert.True(completed);
        Assert.True(result.Steps[0].TimedOut);
        Assert.False(result.Steps[1].TimedOut);
    }

    [Fact]
    public async Task ExceptionsAreRecordedAndContinue()
    {
        var completed = false;
        var coordinator = new ShutdownCoordinator(
        [
            new Participant(
                "bad",
                1,
                TimeSpan.FromSeconds(1),
                _ => throw new InvalidOperationException("boom")),
            new Participant(
                "good",
                2,
                TimeSpan.FromSeconds(1),
                _ =>
                {
                    completed = true;
                    return Task.CompletedTask;
                })
        ]);

        var result = await coordinator.RunAsync(TimeSpan.FromSeconds(2));

        Assert.True(completed);
        Assert.True(result.Steps[0].Failed);
        Assert.Equal("boom", result.Steps[0].Error);
    }

    private sealed class Participant(
        string name,
        int order,
        TimeSpan timeout,
        Func<CancellationToken, Task> action) : IShutdownParticipant
    {
        public string Name => name;
        public int Order => order;
        public TimeSpan Timeout => timeout;

        public Task ShutdownAsync(CancellationToken cancellationToken) =>
            action(cancellationToken);
    }
}
