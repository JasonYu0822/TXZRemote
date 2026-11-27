using System.Diagnostics;

namespace TXZRemote.Core.Lifecycle;

public interface IShutdownParticipant
{
    string Name { get; }
    int Order { get; }
    TimeSpan Timeout { get; }
    Task ShutdownAsync(CancellationToken cancellationToken);
}

public sealed record ShutdownStepResult(
    string Name,
    bool TimedOut,
    bool Failed,
    string? Error,
    TimeSpan Elapsed);

public sealed record ShutdownResult(
    bool TimedOut,
    TimeSpan Elapsed,
    IReadOnlyList<ShutdownStepResult> Steps);

public sealed class ShutdownCoordinator(IReadOnlyList<IShutdownParticipant> participants)
{
    public async Task<ShutdownResult> RunAsync(
        TimeSpan totalTimeout,
        CancellationToken cancellationToken = default)
    {
        if (totalTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(totalTimeout));
        }

        var stopwatch = Stopwatch.StartNew();
        using var totalSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalSource.CancelAfter(totalTimeout);
        var results = new List<ShutdownStepResult>();

        foreach (var participant in participants.OrderBy(item => item.Order))
        {
            if (totalSource.IsCancellationRequested)
            {
                break;
            }

            var stepStopwatch = Stopwatch.StartNew();
            var timeout = participant.Timeout <= TimeSpan.Zero
                ? TimeSpan.FromSeconds(1)
                : participant.Timeout;
            using var stepSource = CancellationTokenSource.CreateLinkedTokenSource(totalSource.Token);
            stepSource.CancelAfter(timeout);
            try
            {
                await participant.ShutdownAsync(stepSource.Token).WaitAsync(timeout, CancellationToken.None);
                results.Add(new ShutdownStepResult(
                    participant.Name,
                    false,
                    false,
                    null,
                    stepStopwatch.Elapsed));
            }
            catch (Exception error) when (
                error is OperationCanceledException or TimeoutException)
            {
                results.Add(new ShutdownStepResult(
                    participant.Name,
                    true,
                    false,
                    null,
                    stepStopwatch.Elapsed));
            }
            catch (Exception error)
            {
                results.Add(new ShutdownStepResult(
                    participant.Name,
                    false,
                    true,
                    error.Message,
                    stepStopwatch.Elapsed));
            }
        }

        stopwatch.Stop();
        return new ShutdownResult(totalSource.IsCancellationRequested, stopwatch.Elapsed, results);
    }
}
