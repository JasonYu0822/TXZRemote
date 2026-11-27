using TXZRemote.Core.Abstractions;
using TXZRemote.Media.Scrcpy;

namespace TXZRemote.Media.Mirror;

public sealed class MirrorControllerFactory
{
    private readonly IAdbRunner adb;
    private readonly MirrorControllerOptions options;

    public MirrorControllerFactory(IAdbRunner adb, MirrorControllerOptions options)
    {
        this.adb = adb;
        this.options = options;
    }

    public MirrorController Create(IMirrorHost host, bool controlEnabled) =>
        new(host, new MirrorControllerOptions
        {
            ServerPath = options.ServerPath,
            MaxSize = options.MaxSize,
            MaxFps = options.MaxFps,
            BitRate = options.BitRate,
            ControlEnabled = controlEnabled,
            SessionFactory = (sessionOptions) =>
            {
                sessionOptions = sessionOptions with { Adb = adb };
                return new ScrcpySession(sessionOptions);
            }
        });
}
