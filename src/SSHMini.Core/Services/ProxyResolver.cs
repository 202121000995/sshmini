using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Resolves a profile's proxy selection into details consumable by OpenSSH command builders.</summary>
public static class ProxyResolver
{
    public static ResolvedProxy? Resolve(
        ServerProfile profile,
        IEnumerable<ProxyDefinition> managedProxies,
        IEnumerable<ServerProfile> serverProfiles,
        ResolvedProxy.Network? systemProxy = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(managedProxies);
        ArgumentNullException.ThrowIfNull(serverProfiles);

        return profile.ProxyMode switch
        {
            ProxyMode.None => null,
            ProxyMode.System => systemProxy,
            ProxyMode.Managed => ResolveManagedProxy(profile, managedProxies),
            ProxyMode.JumpHost => ResolveJumpHost(profile, serverProfiles),
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile.ProxyMode, "Proxy mode is invalid.")
        };
    }

    private static ResolvedProxy.Network ResolveManagedProxy(
        ServerProfile profile,
        IEnumerable<ProxyDefinition> managedProxies)
    {
        if (string.IsNullOrWhiteSpace(profile.ManagedProxyId))
        {
            throw new InvalidOperationException("A managed proxy must be selected.");
        }

        var proxy = managedProxies.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, profile.ManagedProxyId, StringComparison.Ordinal));
        if (proxy is null)
        {
            throw new InvalidOperationException("The selected managed proxy no longer exists.");
        }

        return new ResolvedProxy.Network(
            proxy.Type,
            proxy.Host,
            proxy.Port,
            proxy.Username,
            proxy.Password,
            proxy.Method);
    }

    private static ResolvedProxy.JumpHost ResolveJumpHost(
        ServerProfile profile,
        IEnumerable<ServerProfile> serverProfiles)
    {
        if (string.IsNullOrWhiteSpace(profile.JumpHostServerId))
        {
            throw new InvalidOperationException("A jump host must be selected.");
        }

        var jumpHost = serverProfiles.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, profile.JumpHostServerId, StringComparison.Ordinal));
        if (jumpHost is null)
        {
            throw new InvalidOperationException("The selected jump host no longer exists.");
        }

        return new ResolvedProxy.JumpHost(jumpHost.Username, jumpHost.Host, jumpHost.Port);
    }
}
