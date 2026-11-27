using Xunit;

namespace TXZRemote.Core.Tests;

public sealed class AssemblySmokeTests
{
    [Fact]
    public void CoreAssemblyLoads()
    {
        Assert.Equal("TXZRemote.Core", typeof(CoreAssemblyMarker).Assembly.GetName().Name);
    }
}
