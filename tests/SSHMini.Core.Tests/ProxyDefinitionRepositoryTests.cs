using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ProxyDefinitionRepositoryTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsManagedProxyDefinitions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new ProxyDefinitionRepository(new JsonConfigurationStore(directory));
            await repository.SaveAsync(
                [new ProxyDefinition
                {
                    Id = "proxy-1",
                    Name = "Build proxy",
                    Type = ProxyType.Socks5,
                    Host = "proxy.example.com",
                    Port = 1080
                }],
                CancellationToken.None);

            var result = await repository.LoadAsync(CancellationToken.None);

            var proxy = Assert.Single(result.Value);
            Assert.Equal("proxy-1", proxy.Id);
            Assert.Equal("Build proxy", proxy.Name);
            Assert.Equal(ProxyType.Socks5, proxy.Type);
            Assert.Equal("proxy.example.com", proxy.Host);
            Assert.Equal(1080, proxy.Port);

            var json = await File.ReadAllTextAsync(Path.Combine(directory, "proxies.json"));
            Assert.DoesNotContain("username", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ServerProfileRepository_RoundTripsProxySelection()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new ServerProfileRepository(new JsonConfigurationStore(directory));
            await repository.SaveAsync(
                [new ServerProfile
                {
                    Id = "server-1",
                    Name = "Production",
                    Host = "prod.example.com",
                    Username = "deploy",
                    AuthType = AuthType.SshAgent,
                    ProxyMode = ProxyMode.Managed,
                    ManagedProxyId = "proxy-1"
                }],
                CancellationToken.None);

            var result = await repository.LoadAsync(CancellationToken.None);

            var profile = Assert.Single(result.Value);
            Assert.Equal(ProxyMode.Managed, profile.ProxyMode);
            Assert.Equal("proxy-1", profile.ManagedProxyId);
            Assert.Null(profile.JumpHostServerId);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
