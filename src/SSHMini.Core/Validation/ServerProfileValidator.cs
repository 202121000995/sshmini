using SSHMini.Core.Models;

namespace SSHMini.Core.Validation;

/// <summary>Validates user-provided SSH server settings before they are saved.</summary>
public static class ServerProfileValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(ServerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "名称不能为空。"));
        }

        if (string.IsNullOrWhiteSpace(profile.Host))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "主机不能为空。"));
        }
        else if (profile.Host.Any(char.IsWhiteSpace))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "主机不能包含空白字符。"));
        }

        if (string.IsNullOrWhiteSpace(profile.Username))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "用户名不能为空。"));
        }

        if (profile.Port is < 1 or > 65535)
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "端口必须在 1 到 65535 之间。"));
        }

        if (!Enum.IsDefined(profile.ProxyMode))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "代理模式无效。"));
        }
        else if (profile.ProxyMode == ProxyMode.Managed && string.IsNullOrWhiteSpace(profile.ManagedProxyId))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "托管代理模式需要选择代理。"));
        }
        else if (profile.ProxyMode == ProxyMode.JumpHost && string.IsNullOrWhiteSpace(profile.JumpHostServerId))
        {
            issues.Add(new ValidationIssue(ValidationSeverity.Error, "跳板机模式需要选择服务器。"));
        }

        if (profile.AuthType == AuthType.PrivateKey)
        {
            if (string.IsNullOrWhiteSpace(profile.PrivateKeyPath))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "私钥认证需要填写私钥路径。"));
            }
            else if (!File.Exists(profile.PrivateKeyPath))
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Warning, "所选私钥文件不存在。"));
            }
        }

        return issues;
    }

    public static void Normalize(ServerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        profile.Id = string.IsNullOrWhiteSpace(profile.Id) ? Guid.NewGuid().ToString("N") : profile.Id.Trim();
        profile.Name = profile.Name.Trim();
        profile.Host = profile.Host.Trim();
        profile.Username = profile.Username.Trim();
        profile.PrivateKeyPath = NormalizeOptional(profile.PrivateKeyPath);
        profile.Password = string.IsNullOrEmpty(profile.Password) ? null : profile.Password;
        profile.Group = NormalizeOptional(profile.Group);
        profile.Remarks = NormalizeOptional(profile.Remarks);
        profile.ManagedProxyId = profile.ProxyMode == ProxyMode.Managed
            ? NormalizeOptional(profile.ManagedProxyId)
            : null;
        profile.JumpHostServerId = profile.ProxyMode == ProxyMode.JumpHost
            ? NormalizeOptional(profile.JumpHostServerId)
            : null;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
