using SSHMini.Core.Models;
using SSHMini.Core.Validation;

namespace SSHMini.Core.Tests;

public sealed class ProxyDefinitionValidatorTests
{
    [Fact]
    public void Validate_ReportsRequiredFieldsInvalidTypeAndPort()
    {
        var definition = new ProxyDefinition
        {
            Type = (ProxyType)99,
            Port = 0
        };

        var issues = ProxyDefinitionValidator.Validate(definition);

        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "代理名称不能为空。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "代理类型无效。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "代理主机不能为空。");
        Assert.Contains(issues, issue => issue.Severity == ValidationSeverity.Error && issue.Message == "代理端口必须在 1 到 65535 之间。");
    }

    [Fact]
    public void Normalize_TrimsFieldsAndCreatesMissingIdentity()
    {
        var definition = new ProxyDefinition
        {
            Id = " ",
            Name = "  Build proxy  ",
            Host = "  proxy.example.com  ",
            Port = 8080
        };

        ProxyDefinitionValidator.Normalize(definition);

        Assert.Matches("^[a-f0-9]{32}$", definition.Id);
        Assert.Equal("Build proxy", definition.Name);
        Assert.Equal("proxy.example.com", definition.Host);
    }
}
