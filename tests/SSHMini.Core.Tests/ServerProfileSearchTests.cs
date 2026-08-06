using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ServerProfileSearchTests
{
    [Theory]
    [InlineData("production")]
    [InlineData("10.10.0.8")]
    [InlineData("deploy")]
    [InlineData("Europe")]
    [InlineData("customer-api")]
    public void Matches_SearchesEveryServerField(string term)
    {
        var profile = new ServerProfile
        {
            Name = "Production API",
            Host = "10.10.0.8",
            Username = "deploy",
            Group = "Europe",
            Remarks = "customer-api",
            AuthType = AuthType.SshAgent
        };

        Assert.True(ServerProfileSearch.Matches(profile, term));
    }

    [Fact]
    public void Matches_DoesNotMatchAnUnrelatedTerm()
    {
        var profile = new ServerProfile { Name = "Build", Host = "build.example", Username = "ci" };

        Assert.False(ServerProfileSearch.Matches(profile, "database"));
    }
}
