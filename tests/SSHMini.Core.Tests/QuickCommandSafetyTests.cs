using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class QuickCommandSafetyTests
{
    [Theory]
    [InlineData("rm -rf /tmp/cache")]
    [InlineData("sudo shutdown now")]
    [InlineData("iptables -L")]
    public void RequiresExecutionConfirmation_DetectsConfiguredDangerKeywords(string command)
    {
        Assert.True(QuickCommandSafety.RequiresExecutionConfirmation(command));
    }

    [Theory]
    [InlineData("df -h")]
    [InlineData("rmdir staging")]
    [InlineData("")]
    public void RequiresExecutionConfirmation_IgnoresOtherCommands(string command)
    {
        Assert.False(QuickCommandSafety.RequiresExecutionConfirmation(command));
    }
}
