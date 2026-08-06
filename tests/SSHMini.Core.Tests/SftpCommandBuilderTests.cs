using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class SftpCommandBuilderTests
{
    private readonly SftpCommandBuilder _builder = new();

    [Fact]
    public void Build_UsesPrivateKeyPortAndIpv6Target()
    {
        var command = _builder.Build(
            new ServerProfile
            {
                Host = "2001:db8::7",
                Port = 2202,
                Username = "deploy",
                AuthType = AuthType.PrivateKey,
                PrivateKeyPath = "/Users/example/Keys/id with spaces"
            },
            "/usr/bin/sftp");

        Assert.Equal("/usr/bin/sftp", command.Executable);
        Assert.Equal(
        [
            "-P", "2202",
            "-i", "/Users/example/Keys/id with spaces",
            "deploy@[2001:db8::7]"
        ], command.Arguments);
    }

    [Theory]
    [InlineData(ProxyType.Http, "connect")]
    [InlineData(ProxyType.Socks5, "5")]
    public void Build_AddsNetworkProxyAsIsolatedArgument(ProxyType type, string connectType)
    {
        var command = _builder.Build(
            new ServerProfile
            {
                Host = "files.example.com",
                Username = "backup",
                AuthType = AuthType.Password
            },
            "/usr/bin/sftp",
            new ResolvedProxy.Network(type, "proxy.example.com", 1080));

        Assert.Equal(
        [
            "-P", "22",
            "-o", $"ProxyCommand=nc -X {connectType} -x proxy.example.com:1080 %h %p",
            "backup@files.example.com"
        ], command.Arguments);
    }
}
