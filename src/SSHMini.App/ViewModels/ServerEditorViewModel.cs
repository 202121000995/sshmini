using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class ServerEditorViewModel
{
    public ServerEditorViewModel(
        ServerProfile profile,
        IEnumerable<string> groupNames,
        IEnumerable<PrivateKeyIdentity> privateKeys,
        IEnumerable<ProxyDefinition> proxies,
        IEnumerable<ServerProfile> jumpHosts)
    {
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        GroupNames = groupNames?.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase).ToList()
            ?? throw new ArgumentNullException(nameof(groupNames));
        PrivateKeys = privateKeys?
            .OrderBy(static identity => identity.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static identity => new PrivateKeyOption(identity.Name, identity.PrivateKeyPath))
            .ToList()
            ?? throw new ArgumentNullException(nameof(privateKeys));
        ManagedProxies = proxies?
            .OrderBy(static proxy => proxy.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static proxy => new ProxyOption(proxy.Id, proxy.Name, proxy.Type))
            .ToList()
            ?? throw new ArgumentNullException(nameof(proxies));
        JumpHosts = jumpHosts?
            .Where(candidate => !string.Equals(candidate.Id, Profile.Id, StringComparison.Ordinal))
            .OrderBy(static candidate => candidate.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static candidate => new JumpHostOption(
                candidate.Id,
                string.IsNullOrWhiteSpace(candidate.Group) ? candidate.Name : $"{candidate.Group} / {candidate.Name}",
                $"{candidate.Username}@{candidate.Host}:{candidate.Port}"))
            .ToList()
            ?? throw new ArgumentNullException(nameof(jumpHosts));
    }

    public ServerProfile Profile { get; }

    public IReadOnlyList<string> GroupNames { get; }

    public IReadOnlyList<PrivateKeyOption> PrivateKeys { get; }

    public IReadOnlyList<ProxyOption> ManagedProxies { get; }

    public IReadOnlyList<JumpHostOption> JumpHosts { get; }

    public IReadOnlyList<AuthTypeOption> AuthTypes { get; } =
    [
        new(AuthType.PrivateKey, "私钥"),
        new(AuthType.SshAgent, "SSH Agent"),
        new(AuthType.Password, "密码")
    ];

    public IReadOnlyList<ProxyModeOption> ProxyModes { get; } =
    [
        new(ProxyMode.None, "不使用代理"),
        new(ProxyMode.System, "系统代理"),
        new(ProxyMode.Managed, "已保存代理"),
        new(ProxyMode.JumpHost, "SSH 跳板机")
    ];
}

public sealed record AuthTypeOption(AuthType Value, string DisplayName);

public sealed record PrivateKeyOption(string Name, string Path);

public sealed record ProxyOption(string Id, string Name, ProxyType Type)
{
    public string DisplayName => $"{Name} ({Type})";
}

public sealed record JumpHostOption(string Id, string Name, string Endpoint)
{
    public string DisplayName => $"{Name}  {Endpoint}";
}

public sealed record ProxyModeOption(ProxyMode Value, string DisplayName);
