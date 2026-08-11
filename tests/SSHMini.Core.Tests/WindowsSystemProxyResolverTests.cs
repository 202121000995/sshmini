using SSHMini.Core.Services;
using Xunit;

namespace SSHMini.Core.Tests;

public sealed class WindowsSystemProxyResolverTests
{
    [Fact]
    public void Resolve_ReturnsNullOutsideWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Null(WindowsSystemProxyResolver.Resolve());
    }
}
