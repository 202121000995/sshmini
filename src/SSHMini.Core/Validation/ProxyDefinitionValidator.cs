using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Validation;

/// <summary>Validates user-provided proxy definitions before they are saved.</summary>
public static class ProxyDefinitionValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(ProxyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var issues = new List<ValidationIssue>();
        if (string.IsNullOrWhiteSpace(definition.Name))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理名称不能为空。"));
        }

        if (!Enum.IsDefined(definition.Type))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理类型无效。"));
        }

        if (string.IsNullOrWhiteSpace(definition.Host))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理主机不能为空。"));
        }
        else if (definition.Host.Any(char.IsWhiteSpace) || definition.Host.Any(static character =>
            !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '-' and not ':' and not '[' and not ']'))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理主机包含无效字符。"));
        }

        if (definition.Port is < 1 or > 65535)
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理端口必须在 1 到 65535 之间。"));
        }

        if (definition.Type == ProxyType.Shadowsocks)
        {
            if (string.IsNullOrWhiteSpace(definition.Method))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "Shadowsocks 需要选择加密方式。"));
            }
            else if (!ShadowsocksCipher.IsSupportedMethod(definition.Method)
                     && !Shadowsocks2022Cipher.IsSupportedMethod(definition.Method))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, $"不支持的 Shadowsocks 加密方式：{definition.Method}。"));
            }

            if (string.IsNullOrWhiteSpace(definition.Password))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "Shadowsocks 密码不能为空。"));
            }
        }

        return issues;
    }

    public static void Normalize(ProxyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        definition.Id = string.IsNullOrWhiteSpace(definition.Id) ? Guid.NewGuid().ToString("N") : definition.Id.Trim();
        definition.Name = definition.Name.Trim();
        definition.Host = definition.Host.Trim();
    }
}
