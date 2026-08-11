using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class SshCommandBuilderTests
{
    private readonly SshCommandBuilder _builder = new();

    [Fact]
    public void Build_UsesSeparateArgumentsForPrivateKeyAndNonDefaultPort()
    {
        var profile = new ServerProfile
        {
            Name = "Production",
            Host = "203.0.113.10",
            Port = 2202,
            Username = "deploy",
            AuthType = AuthType.PrivateKey,
            PrivateKeyPath = "/Users/example/Keys/id with spaces"
        };

        var command = _builder.Build(profile, "/usr/bin/ssh");

        Assert.Equal("/usr/bin/ssh", command.Executable);
        Assert.Equal(
        [
            "-p", "2202",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-i", "/Users/example/Keys/id with spaces",
            "deploy@203.0.113.10"
        ], command.Arguments);
    }

    [Fact]
    public void Build_DoesNotAddAuthenticationArgumentsForSshAgentOrPassword()
    {
        foreach (var authType in new[] { AuthType.SshAgent, AuthType.Password })
        {
            var profile = new ServerProfile
            {
                Name = "Example",
                Host = "server.example.com",
                Username = "root",
                AuthType = authType
            };

            var command = _builder.Build(profile, "/usr/bin/ssh");

            Assert.DoesNotContain("-i", command.Arguments);
            Assert.Equal("root@server.example.com", command.Arguments[^1]);
        }
    }

    [Fact]
    public void Build_NonInteractiveRemoteCommand_DisablesPromptsAndUsesOnlyTheSelectedPrivateKey()
    {
        var profile = new ServerProfile
        {
            Name = "Production",
            Host = "203.0.113.10",
            Username = "root",
            AuthType = AuthType.PrivateKey,
            PrivateKeyPath = "/Users/example/.ssh/id_production"
        };

        var command = _builder.Build(profile, "/usr/bin/ssh", remoteCommand: "uname -a", nonInteractive: true);

        Assert.Equal(
        [
            "-p", "22",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-o", "BatchMode=yes",
            "-o", "PasswordAuthentication=no",
            "-o", "KbdInteractiveAuthentication=no",
            "-o", "NumberOfPasswordPrompts=0",
            "-o", "StrictHostKeyChecking=yes",
            "-o", "IdentitiesOnly=yes",
            "-i", "/Users/example/.ssh/id_production",
            "root@203.0.113.10",
            "uname -a"
        ],
        command.Arguments);
    }

    [Fact]
    public void FormatRemoteTarget_BracketsIpv6Only()
    {
        Assert.Equal("root@[2001:db8::1]", SshCommandBuilder.FormatRemoteTarget("root", "2001:db8::1"));
        Assert.Equal("root@[2001:db8::1]", SshCommandBuilder.FormatRemoteTarget("root", "[2001:db8::1]"));
        Assert.Equal("root@192.0.2.1", SshCommandBuilder.FormatRemoteTarget("root", "192.0.2.1"));
        Assert.Equal("root@host.example", SshCommandBuilder.FormatRemoteTarget("root", "host.example"));
    }

    [Fact]
    public void Build_DoesNotDisableHostKeyChecking()
    {
        var profile = new ServerProfile
        {
            Name = "Example",
            Host = "host.example",
            Username = "root",
            AuthType = AuthType.SshAgent
        };

        var command = _builder.Build(profile, "/usr/bin/ssh");

        Assert.DoesNotContain(command.Arguments, argument => argument.Contains("StrictHostKeyChecking", StringComparison.Ordinal));
        Assert.DoesNotContain(command.Arguments, argument => argument.Contains("UserKnownHostsFile", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ProxyType.Http, "connect", 8080)]
    [InlineData(ProxyType.Socks5, "5", 1080)]
    public void Build_AddsNetworkProxyCommandAsIsolatedArgument(ProxyType type, string connectType, int proxyPort)
    {
        var profile = new ServerProfile
        {
            Name = "Example",
            Host = "server.example.com",
            Username = "root",
            AuthType = AuthType.SshAgent
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/ssh",
            new SshConnectionOptions(Proxy: new ResolvedProxy.Network(type, "proxy.example.com", proxyPort)));

        var proxyCommand = $"ProxyCommand=nc -X {connectType} -x proxy.example.com:{proxyPort} %h %p";

        Assert.Equal(
        [
            "-p", "22",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-o", proxyCommand,
            "root@server.example.com"
        ], command.Arguments);
    }

    [Fact]
    public void Build_AddsBracketedIpv6JumpHostAsIsolatedArgument()
    {
        var profile = new ServerProfile
        {
            Name = "Example",
            Host = "server.example.com",
            Username = "root",
            AuthType = AuthType.SshAgent
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/ssh",
            new SshConnectionOptions(Proxy: new ResolvedProxy.JumpHost("bridge", "2001:db8::10", 2201)));

        Assert.Equal(
        [
            "-p", "22",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-J", "bridge@[2001:db8::10]:2201",
            "root@server.example.com"
        ], command.Arguments);
    }

    [Fact]
    public void Build_RejectsUnsafeTargetHostWhenUsingProxyCommand()
    {
        var profile = new ServerProfile
        {
            Name = "Example",
            Host = "server.example.com;command",
            Username = "root",
            AuthType = AuthType.SshAgent
        };

        Assert.Throws<ArgumentException>(() => _builder.Build(
            profile,
            "/usr/bin/ssh",
            new SshConnectionOptions(Proxy: new ResolvedProxy.Network(ProxyType.Http, "proxy.example.com", 8080))));
    }
}
