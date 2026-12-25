using Miharu.Core;

namespace Miharu.Core.Tests;

public sealed class SanityTests
{
    [Fact]
    public void CoreAssembly_IsAccessible()
    {
        Assert.Equal("Miharu.Core", typeof(CoreAssemblyMarker).Assembly.GetName().Name);
    }
}
