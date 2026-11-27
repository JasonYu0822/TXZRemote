using TXZRemote.Media.Interop;
using Xunit;

namespace TXZRemote.Media.Tests.Interop;

public sealed class MirrorFrameQueueTests
{
    [Fact]
    public void KeepsLatestFramesWithinCapacity()
    {
        var queue = new MirrorFrameQueue(
            new FakePresenter(),
            new FakeProbe(),
            capacity: 2);
        try
        {
            queue.TryEnqueueFrame(Frame(1));
            queue.TryEnqueueFrame(Frame(2));
            queue.TryEnqueueFrame(Frame(3));

            Assert.Equal(2, queue.Status.FramesQueued);
            Assert.Equal(1, queue.Status.FramesDropped);
            Assert.True(queue.TryDequeueFrame(out var first));
            Assert.True(queue.TryDequeueFrame(out var second));
            Assert.Equal(2L, first!.PresentationTime);
            Assert.Equal(3L, second!.PresentationTime);
            Assert.False(queue.TryDequeueFrame(out _));
        }
        finally
        {
            queue.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    [Fact]
    public void ResetClearsQueuedFrames()
    {
        var queue = new MirrorFrameQueue(
            new FakePresenter(),
            new FakeProbe());
        try
        {
            queue.TryEnqueueFrame(Frame(10));
            queue.Reset();
            Assert.Equal(0, queue.Status.FramesQueued);
            Assert.False(queue.TryDequeueFrame(out _));
        }
        finally
        {
            queue.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static Nv12Frame Frame(long time)
    {
        return new Nv12Frame(
            new byte[] { 0, 1, 2, 3 },
            2,
            2,
            2,
            time);
    }

    private sealed class FakePresenter : INv12Presenter
    {
        public event Action<string>? Failed
        {
            add { }
            remove { }
        }

        public bool IsReady => true;

        public string Backend => "fake";

        public void Present(Nv12Frame frame)
        {
        }

        public void Clear()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeProbe : IH264DecoderProbe
    {
        public Task<MfProbeResult> ProbeAsync(
            H264ProbeRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new MfProbeResult(
                MfProbeStatus.Unsupported,
                "fake",
                null,
                null,
                0,
                0,
                0,
                0,
                ""));
        }
    }
}
