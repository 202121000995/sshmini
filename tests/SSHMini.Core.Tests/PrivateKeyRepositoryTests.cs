using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class PrivateKeyRepositoryTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsNamedPrivateKeyReferencesWithoutContents()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new PrivateKeyRepository(new JsonConfigurationStore(directory));
            await repository.SaveAsync(
                [new PrivateKeyIdentity
                {
                    Id = "identity-1",
                    Name = "Production ED25519",
                    PrivateKeyPath = "/Users/example/.ssh/id_ed25519",
                    SourceType = PrivateKeySourceType.File
                }],
                CancellationToken.None);

            var result = await repository.LoadAsync(CancellationToken.None);
            var identity = Assert.Single(result.Value);
            Assert.Equal("Production ED25519", identity.Name);
            Assert.Equal("/Users/example/.ssh/id_ed25519", identity.PrivateKeyPath);
            Assert.Equal(PrivateKeySourceType.File, identity.SourceType);
            var json = await File.ReadAllTextAsync(Path.Combine(directory, "private-keys.json"), CancellationToken.None);
            Assert.DoesNotContain("PRIVATE KEY", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
