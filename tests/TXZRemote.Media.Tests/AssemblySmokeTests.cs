using Xunit;

namespace TXZRemote.Media.Tests;

public sealed class AssemblySmokeTests
{
    [Fact]
    public void MediaAssemblyLoads()
    {
        Assert.Equal(
            "TXZRemote.Media",
            typeof(TXZRemote.Media.MediaAssemblyMarker).Assembly.GetName().Name);
    }
}
