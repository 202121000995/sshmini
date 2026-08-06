using SSHMini.Core.Models;
using SSHMini.Core.Validation;

namespace SSHMini.Core.Tests;

public sealed class ServerProfileValidatorTests
{
    [Fact]
    public void Validate_ReportsRequiredFieldsAndInvalidPort()
    {
        var profile = new ServerProfile
        {
            Port = 0,
            AuthType = AuthType.SshAgent
        };

        var issues = ServerProfileValidator.Validate(profile);

        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "名称不能为空。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "主机不能为空。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "用户名不能为空。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "端口必须在 1 到 65535 之间。");
    }

    [Fact]
    public void Validate_PrivateKeyThatIsMissingProducesWarning()
    {
        var profile = CreateValidProfile();
        profile.AuthType = AuthType.PrivateKey;
        profile.PrivateKeyPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}");

        var issues = ServerProfileValidator.Validate(profile);

        Assert.DoesNotContain(issues, issue => issue.Severity == ValidationSeverity.Error);
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Warning);
    }

    [Fact]
    public void Normalize_TrimsOptionalFieldsAndKeepsIdentity()
    {
        var profile = CreateValidProfile();
        profile.Id = " id ";
        profile.Group = "  Production  ";
        profile.Remarks = "   ";
        profile.ProxyMode = ProxyMode.Managed;
        profile.ManagedProxyId = " proxy-1 ";
        profile.JumpHostServerId = " jump-1 ";

        ServerProfileValidator.Normalize(profile);

        Assert.Equal("id", profile.Id);
        Assert.Equal("Production", profile.Group);
        Assert.Null(profile.Remarks);
        Assert.Equal("proxy-1", profile.ManagedProxyId);
        Assert.Null(profile.JumpHostServerId);
    }

    [Fact]
    public void Validate_RequiresSelectedProxyReferenceForManagedAndJumpHostModes()
    {
        var managed = CreateValidProfile();
        managed.ProxyMode = ProxyMode.Managed;
        var jumpHost = CreateValidProfile();
        jumpHost.ProxyMode = ProxyMode.JumpHost;

        var managedIssues = ServerProfileValidator.Validate(managed);
        var jumpHostIssues = ServerProfileValidator.Validate(jumpHost);

        Assert.Contains(managedIssues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "托管代理模式需要选择代理。");
        Assert.Contains(jumpHostIssues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "跳板机模式需要选择服务器。");
    }

    [Fact]
    public void Clone_CopiesProxySettings()
    {
        var profile = CreateValidProfile();
        profile.ProxyMode = ProxyMode.JumpHost;
        profile.JumpHostServerId = "jump-1";

        var clone = profile.Clone();

        Assert.Equal(ProxyMode.JumpHost, clone.ProxyMode);
        Assert.Equal("jump-1", clone.JumpHostServerId);
        Assert.Null(clone.ManagedProxyId);
    }

    private static ServerProfile CreateValidProfile() => new()
    {
        Name = "Example",
        Host = "example.com",
        Username = "root",
        AuthType = AuthType.SshAgent
    };
}
