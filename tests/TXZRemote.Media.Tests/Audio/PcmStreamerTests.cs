using TXZRemote.Media.Audio;
using Xunit;

namespace TXZRemote.Media.Tests.Audio;

public sealed class PcmStreamerTests
{
    [Fact]
    public async Task WritesSilenceFrameWhenQueueIsEmpty()
    {
        var output = new MemoryStream();
        var streamer = new PcmStreamer(output);

        Assert.True(await streamer.WriteNextFrameAsync());

        var frame = output.ToArray();
        Assert.Equal(PcmStreamer.FrameBytes, frame.Length);
        Assert.All(frame, value => Assert.Equal((byte)0, value));
        Assert.Equal(1L, streamer.TotalFrames);
        await streamer.DisposeAsync();
    }

    [Fact]
    public async Task WritesQueuedSamplesInLittleEndian20MillisecondFrames()
    {
        var output = new MemoryStream();
        var streamer = new PcmStreamer(output);
        streamer.Enqueue(new short[] { 1234 });

        Assert.True(await streamer.WriteNextFrameAsync());

        var firstFrame = output.ToArray();
        Assert.Equal((byte)0xD2, firstFrame[0]);
        Assert.Equal((byte)0x04, firstFrame[1]);
        Assert.Equal((byte)0, firstFrame[2]);
        Assert.Equal((byte)0, firstFrame[3]);

        streamer.Clear();
        streamer.Enqueue(Enumerable.Repeat((short)-1, 480).ToArray());
        output.SetLength(0);
        output.Position = 0;
        Assert.True(await streamer.WriteNextFrameAsync());

        var secondFrame = output.ToArray();
        Assert.Equal((byte)0xFF, secondFrame[0]);
        Assert.Equal((byte)0xFF, secondFrame[1]);
        Assert.Equal((byte)0xFF, secondFrame[958]);
        Assert.Equal((byte)0xFF, secondFrame[959]);
        Assert.Equal((byte)0, secondFrame[960]);
        Assert.Equal((byte)0, secondFrame[961]);
        await streamer.DisposeAsync();
    }

    [Fact]
    public async Task BoundsQueuedPcmSamples()
    {
        var streamer = new PcmStreamer(new MemoryStream());
        var samples = Enumerable.Repeat(
                (short)1,
                PcmStreamer.MaxQueuedSamples + 100)
            .ToArray();

        streamer.Enqueue(samples);

        Assert.Equal(
            PcmStreamer.MaxQueuedSamples,
            streamer.QueuedSamples);
        await streamer.DisposeAsync();
    }

    [Fact]
    public async Task ReportsWriteFailureOnlyOnce()
    {
        var output = new ThrowingWriteStream();
        var failureCount = 0;
        var streamer = new PcmStreamer(
            output,
            new PcmStreamerOptions
            {
                OnFailure = _ => failureCount++
            });

        Assert.False(await streamer.WriteNextFrameAsync());
        Assert.False(await streamer.WriteNextFrameAsync());

        Assert.Equal(1, failureCount);
        Assert.True(streamer.IsFaulted);
        Assert.NotNull(streamer.FailureDetail);
        await streamer.DisposeAsync();
    }

    [Fact]
    public async Task StartWritesImmediatelyAndStopPreventsFurtherFrames()
    {
        var output = new MemoryStream();
        var streamer = new PcmStreamer(
            output,
            new PcmStreamerOptions
            {
                FrameInterval = TimeSpan.FromMilliseconds(10)
            });

        await streamer.StartAsync();
        await Task.Delay(35);
        await streamer.StopAsync();

        Assert.False(streamer.IsRunning);
        Assert.True(output.Length >= PcmStreamer.FrameBytes);
        Assert.False(await streamer.WriteNextFrameAsync());
        await streamer.DisposeAsync();
    }

    private sealed class ThrowingWriteStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new IOException("fake write failure");
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            throw new IOException("fake write failure");
        }
    }
}
