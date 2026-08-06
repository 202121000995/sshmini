using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class JsonConfigurationStoreTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsServerProfiles()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var profiles = new List<ServerProfile>
            {
                new()
                {
                    Name = "Tokyo",
                    Host = "2001:db8::10",
                    Port = 2202,
                    Username = "deploy",
                    Group = "Asia",
                    AuthType = AuthType.PrivateKey,
                    PrivateKeyPath = "/Users/example/Keys/id with spaces",
                    Password = "local-only-password"
                }
            };

            await store.SaveAsync("servers.json", profiles, CancellationToken.None);
            var result = await store.LoadAsync<List<ServerProfile>>("servers.json", static () => [], CancellationToken.None);

            var profile = Assert.Single(result.Value);
            Assert.Equal("Tokyo", profile.Name);
            Assert.Equal("2001:db8::10", profile.Host);
            Assert.Equal(2202, profile.Port);
            Assert.Equal("/Users/example/Keys/id with spaces", profile.PrivateKeyPath);
            Assert.Equal("local-only-password", profile.Password);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_KeepsPreviousVersionAsBackup()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            await store.SaveAsync("settings.json", new AppSettings { TerminalFontSize = 12 }, CancellationToken.None);
            await store.SaveAsync("settings.json", new AppSettings { TerminalFontSize = 16 }, CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(directory, "settings.json.bak")));
            var current = await store.LoadAsync("settings.json", static () => new AppSettings(), CancellationToken.None);
            Assert.Equal(16, current.Value.TerminalFontSize);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_RecoversFromBackupWithoutOverwritingCorruptFile()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            await store.SaveAsync("settings.json", new AppSettings { TerminalFontSize = 12 }, CancellationToken.None);
            await store.SaveAsync("settings.json", new AppSettings { TerminalFontSize = 16 }, CancellationToken.None);

            var path = Path.Combine(directory, "settings.json");
            await File.WriteAllTextAsync(path, "{ invalid json", CancellationToken.None);
            var result = await store.LoadAsync("settings.json", static () => new AppSettings(), CancellationToken.None);

            Assert.True(result.RecoveredFromBackup);
            Assert.Equal(12, result.Value.TerminalFontSize);
            Assert.Equal("{ invalid json", await File.ReadAllTextAsync(path, CancellationToken.None));
            Assert.NotEmpty(Directory.GetFiles(directory, "settings.json.corrupt.*.json"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
