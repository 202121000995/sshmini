using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ProxyResolverTests
{
    [Fact]
    public void Resolve_MapsManagedAndSystemNetworkProxies()
    {
        var managedProfile = CreateProfile();
        managedProfile.ProxyMode = ProxyMode.Managed;
        managedProfile.ManagedProxyId = "proxy-1";
        var managedProxy = new ProxyDefinition
        {
            Id = "proxy-1",
            Type = ProxyType.Http,
            Host = "proxy.example.com",
            Port = 8080
        };

        var managed = Assert.IsType<ResolvedProxy.Network>(
            ProxyResolver.Resolve(managedProfile, [managedProxy], [managedProfile]));

        Assert.Equal(ProxyType.Http, managed.Type);
        Assert.Equal("proxy.example.com", managed.Host);
        Assert.Equal(8080, managed.Port);

        var systemProfile = CreateProfile();
        systemProfile.ProxyMode = ProxyMode.System;
        var systemProxy = new ResolvedProxy.Network(ProxyType.Socks5, "127.0.0.1", 1080);

        var system = ProxyResolver.Resolve(systemProfile, [], [], systemProxy);

        Assert.Same(systemProxy, system);
    }

    [Fact]
    public void Resolve_MapsJumpHostProfile()
    {
        var profile = CreateProfile();
        profile.ProxyMode = ProxyMode.JumpHost;
        profile.JumpHostServerId = "jump-1";
        var jumpHost = new ServerProfile
        {
            Id = "jump-1",
            Name = "Jump",
            Host = "2001:db8::10",
            Port = 2201,
            Username = "bridge",
            AuthType = AuthType.SshAgent
        };

        var resolved = Assert.IsType<ResolvedProxy.JumpHost>(
            ProxyResolver.Resolve(profile, [], [jumpHost]));

        Assert.Equal("bridge", resolved.Username);
        Assert.Equal("2001:db8::10", resolved.Host);
        Assert.Equal(2201, resolved.Port);
    }

    private static ServerProfile CreateProfile() => new()
    {
        Name = "Target",
        Host = "target.example.com",
        Username = "deploy",
        AuthType = AuthType.SshAgent
    };
}
