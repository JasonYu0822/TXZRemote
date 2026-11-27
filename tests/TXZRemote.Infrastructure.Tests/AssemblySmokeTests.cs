using Xunit;

namespace TXZRemote.Infrastructure.Tests;

public sealed class AssemblySmokeTests
{
    [Fact]
    public void InfrastructureAssemblyLoads()
    {
        Assert.Equal(
            "TXZRemote.Infrastructure",
            typeof(TXZRemote.Infrastructure.InfrastructureAssemblyMarker).Assembly.GetName().Name);
    }
}
