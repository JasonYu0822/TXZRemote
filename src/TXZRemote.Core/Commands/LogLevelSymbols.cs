using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public static class LogLevelSymbols
{
    public static string For(LogLevel level)
    {
        return level switch
        {
            LogLevel.Info => "›",
            LogLevel.Success => "✓",
            LogLevel.Warning => "!",
            LogLevel.Error => "✕",
            _ => "›"
        };
    }
}
