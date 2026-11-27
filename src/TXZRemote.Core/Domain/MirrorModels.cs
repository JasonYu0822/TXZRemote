namespace TXZRemote.Core.Domain;

public sealed record VideoSize(int Width, int Height);

public sealed record MirrorVideoPacket(
    ReadOnlyMemory<byte> Payload,
    bool IsConfig,
    bool IsKeyFrame,
    long PresentationTime);
