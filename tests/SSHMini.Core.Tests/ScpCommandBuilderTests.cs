using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ScpCommandBuilderTests
{
    private readonly ScpCommandBuilder _builder = new();

    [Fact]
    public void BuildUpload_UsesSeparateArgumentsWithKeyAndBracketedIpv6()
    {
        var profile = new ServerProfile
        {
            Host = "2001:db8::9",
            Port = 2202,
            Username = "deploy",
            AuthType = AuthType.PrivateKey,
            PrivateKeyPath = "/Users/example/Keys/id with spaces"
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/scp",
            new ScpTransferRequest(ScpTransferDirection.Upload, "/Users/example/build archive.zip", "/srv/releases"));

        Assert.Equal("/usr/bin/scp", command.Executable);
        Assert.Equal(
        [
            "-P", "2202",
            "-i", "/Users/example/Keys/id with spaces",
            "/Users/example/build archive.zip",
            "deploy@[2001:db8::9]:/srv/releases"
        ], command.Arguments);
    }

    [Fact]
    public void BuildDownload_DoesNotIncludePrivateKeyArgumentForPasswordAuthentication()
    {
        var profile = new ServerProfile
        {
            Host = "files.example.com",
            Port = 22,
            Username = "backup",
            AuthType = AuthType.Password
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/scp",
            new ScpTransferRequest(ScpTransferDirection.Download, "/Users/example/Downloads/database.sql", "/var/backups/database.sql"));

        Assert.Equal(
        [
            "-P", "22",
            "backup@files.example.com:/var/backups/database.sql",
            "/Users/example/Downloads/database.sql"
        ], command.Arguments);
        Assert.DoesNotContain("-i", command.Arguments);
    }

    [Fact]
    public void Build_NonInteractiveUpload_DisablesPromptsAndUsesOnlyTheSelectedPrivateKey()
    {
        var profile = new ServerProfile
        {
            Host = "files.example.com",
            Username = "backup",
            AuthType = AuthType.PrivateKey,
            PrivateKeyPath = "/Users/example/.ssh/id_backup"
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/scp",
            new ScpTransferRequest(ScpTransferDirection.Upload, "/Users/example/archive.zip", "/srv/archive.zip"),
            nonInteractive: true);

        Assert.Equal(
        [
            "-P", "22",
            "-o", "BatchMode=yes",
            "-o", "PasswordAuthentication=no",
            "-o", "KbdInteractiveAuthentication=no",
            "-o", "NumberOfPasswordPrompts=0",
            "-o", "StrictHostKeyChecking=yes",
            "-o", "IdentitiesOnly=yes",
            "-i", "/Users/example/.ssh/id_backup",
            "/Users/example/archive.zip",
            "backup@files.example.com:/srv/archive.zip"
        ],
        command.Arguments);
    }

    [Theory]
    [InlineData(ProxyType.Http, "connect", 8080)]
    [InlineData(ProxyType.Socks5, "5", 1080)]
    public void Build_AddsNetworkProxyCommandAsIsolatedArgument(ProxyType type, string connectType, int proxyPort)
    {
        var profile = new ServerProfile
        {
            Host = "files.example.com",
            Username = "backup",
            AuthType = AuthType.SshAgent
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/scp",
            new ScpTransferRequest(
                ScpTransferDirection.Upload,
                "/Users/example/archive.zip",
                "/srv/archive.zip",
                new ResolvedProxy.Network(type, "proxy.example.com", proxyPort)));

        Assert.Equal(
        [
            "-P", "22",
            "-o", $"ProxyCommand=nc -X {connectType} -x proxy.example.com:{proxyPort} %h %p",
            "/Users/example/archive.zip",
            "backup@files.example.com:/srv/archive.zip"
        ], command.Arguments);
    }

    [Fact]
    public void Build_AddsBracketedIpv6JumpHostAsIsolatedArgument()
    {
        var profile = new ServerProfile
        {
            Host = "files.example.com",
            Username = "backup",
            AuthType = AuthType.SshAgent
        };

        var command = _builder.Build(
            profile,
            "/usr/bin/scp",
            new ScpTransferRequest(
                ScpTransferDirection.Download,
                "/Users/example/archive.zip",
                "/srv/archive.zip",
                new ResolvedProxy.JumpHost("bridge", "2001:db8::10", 2201)));

        Assert.Equal(
        [
            "-P", "22",
            "-J", "bridge@[2001:db8::10]:2201",
            "backup@files.example.com:/srv/archive.zip",
            "/Users/example/archive.zip"
        ], command.Arguments);
    }
}
