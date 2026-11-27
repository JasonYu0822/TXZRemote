using TXZRemote.Core.Domain;

namespace TXZRemote.Media.Interop;

public sealed record H264MftPacket(
    byte[] AnnexB,
    bool IsKeyFrame,
    bool ResetDecoder,
    long PresentationTime);

public sealed class H264StreamGate
{
    private readonly object _gate = new();
    private byte[]? _config;
    private bool _configSent;
    private bool _waitingForKeyFrame = true;

    public bool WaitingForKeyFrame
    {
        get
        {
            lock (_gate)
            {
                return _waitingForKeyFrame;
            }
        }
    }

    public byte[]? Config
    {
        get
        {
            lock (_gate)
            {
                return _config is null
                    ? null
                    : (byte[])_config.Clone();
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _config = null;
            _configSent = false;
            _waitingForKeyFrame = true;
        }
    }

    public void RestartAtNextKeyFrame()
    {
        lock (_gate)
        {
            _configSent = false;
            _waitingForKeyFrame = true;
        }
    }

    public void AcceptConfig(ReadOnlySpan<byte> configPayload)
    {
        var config = H264Bitstream.BuildAnnexBConfig(configPayload);
        if (config.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            _config = config;
            _configSent = false;
            _waitingForKeyFrame = true;
        }
    }

    public bool TryPrepare(
        MirrorVideoPacket packet,
        out H264MftPacket? mftPacket)
    {
        mftPacket = null;
        lock (_gate)
        {
            if (packet.IsConfig)
            {
                var config = H264Bitstream.BuildAnnexBConfig(
                    packet.Payload.Span);
                if (config.Length > 0)
                {
                    _config = config;
                    _configSent = false;
                    _waitingForKeyFrame = true;
                }

                return false;
            }

            var isKeyFrame = packet.IsKeyFrame ||
                H264Bitstream.IsKeyFrame(packet.Payload.Span);
            if (_waitingForKeyFrame && !isKeyFrame)
            {
                return false;
            }

            var payload = H264Bitstream.NormalizeToAnnexB(
                packet.Payload.Span);
            if (payload.Length == 0)
            {
                return false;
            }

            var reset = _waitingForKeyFrame;
            var prefix = Array.Empty<byte>();
            if (!_configSent && _config is not null)
            {
                prefix = _config;
                _configSent = true;
            }

            _waitingForKeyFrame = false;
            mftPacket = new H264MftPacket(
                Concat(prefix, payload),
                isKeyFrame,
                reset,
                packet.PresentationTime);
            return true;
        }
    }

    private static byte[] Concat(
        byte[] prefix,
        byte[] payload)
    {
        if (prefix.Length == 0)
        {
            return payload;
        }

        var output = new byte[prefix.Length + payload.Length];
        prefix.CopyTo(output, 0);
        payload.CopyTo(output, prefix.Length);
        return output;
    }
}
