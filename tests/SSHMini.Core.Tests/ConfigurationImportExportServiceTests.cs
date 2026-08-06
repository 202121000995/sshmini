using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ConfigurationImportExportServiceTests
{
    [Fact]
    public async Task ExportAsync_ExcludesPrivateKeyContents()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            await servers.SaveAsync(
                [new ServerProfile
                {
                    Id = "server-1",
                    Name = "Production",
                    Host = "ssh.example.com",
                    Username = "deploy",
                    AuthType = AuthType.PrivateKey,
                    PrivateKeyPath = "/Users/example/.ssh/id_ed25519",
                    Password = "local-plaintext-password",
                    Group = "生产"
                }],
                CancellationToken.None);
            await groups.SaveAsync([new ServerGroup { Id = "group-1", Name = "生产", SortOrder = 0 }], CancellationToken.None);
            await commands.SaveAsync(
                [new QuickCommand { Id = "command-1", Name = "状态", Command = "uptime" }],
                CancellationToken.None);
            await settings.SaveAsync(new AppSettings { TerminalFontSize = 15 }, CancellationToken.None);

            var exportPath = Path.Combine(directory, "sshmini-export.json");
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);
            await service.ExportAsync(exportPath, CancellationToken.None);

            var export = await service.ReadImportAsync(exportPath, CancellationToken.None);
            var json = await File.ReadAllTextAsync(exportPath, CancellationToken.None);
            Assert.Equal("SSHMiniExport", export.Format);
            Assert.Equal(1, export.Version);
            Assert.Contains(export.Groups, group => group.Name == "生产");
            Assert.Contains(export.Commands, command => command.Id == "command-1" && command.Name == "状态");
            Assert.DoesNotContain("local-plaintext-password", json);
            Assert.False(json.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CreateExportAsync_ExportsGlobalCommandsWithoutServers()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            await commands.SaveAsync(
                [new QuickCommand { Id = "command-1", Name = "状态", Command = "uptime" }],
                CancellationToken.None);
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);

            var export = await service.CreateExportAsync(CancellationToken.None);

            Assert.Empty(export.Servers);
            Assert.Contains(export.Commands, command => command.Id == "command-1" && command.Name == "状态");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task PreviewImportAsync_DetectsHostPortUsernameDuplicatesIgnoringCaseAndWhitespace()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            await servers.SaveAsync(
                [new ServerProfile
                {
                    Name = "Existing",
                    Host = " SSH.EXAMPLE.COM ",
                    Port = 2202,
                    Username = " deploy ",
                    AuthType = AuthType.SshAgent
                }],
                CancellationToken.None);
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);
            var export = CreateExport(new SSHMiniExportServer
            {
                Id = "imported-server",
                Name = "Imported",
                Host = "ssh.example.com",
                Port = 2202,
                Username = "DEPLOY",
                AuthType = AuthType.SshAgent
            });

            var preview = await service.PreviewImportAsync(export, CancellationToken.None);

            Assert.Equal(1, preview.DuplicateServerCount);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportAsync_ImportsGlobalCommandsWithoutServers()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);
            var export = CreateExport();
            export.Commands.Add(new SSHMiniExportCommand
            {
                Id = "command-1",
                Name = "状态",
                Command = "uptime"
            });

            var result = await service.ImportAsync(export, ImportDuplicateResolution.KeepBoth, CancellationToken.None);
            var importedCommands = await commands.LoadAsync(CancellationToken.None);

            Assert.Equal(0, result.AddedServerCount);
            var importedCommand = Assert.Single(importedCommands.Value);
            Assert.Equal("状态", importedCommand.Name);
            Assert.Equal("uptime", importedCommand.Command);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportAsync_OverwritePreservesExistingPassword()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            await servers.SaveAsync(
                [new ServerProfile
                {
                    Id = "existing-server",
                    Name = "Existing",
                    Host = "ssh.example.com",
                    Port = 22,
                    Username = "deploy",
                    AuthType = AuthType.Password,
                    Password = "retain-this-password"
                }],
                CancellationToken.None);
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);
            var export = CreateExport(new SSHMiniExportServer
            {
                Id = "imported-server",
                Name = "Imported",
                Host = "ssh.example.com",
                Port = 22,
                Username = "deploy",
                AuthType = AuthType.Password
            });

            await service.ImportAsync(export, ImportDuplicateResolution.Overwrite, CancellationToken.None);

            var profile = Assert.Single((await servers.LoadAsync(CancellationToken.None)).Value);
            Assert.Equal("Imported", profile.Name);
            Assert.Equal("retain-this-password", profile.Password);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportAsync_RollsBackEarlierFilesWhenAReplacementFails()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new JsonConfigurationStore(directory);
            var servers = new ServerProfileRepository(store);
            var groups = new ServerGroupRepository(store);
            var commands = new QuickCommandRepository(store);
            var settings = new AppSettingsRepository(store);
            await servers.SaveAsync(
                [new ServerProfile
                {
                    Id = "existing-server",
                    Name = "Existing",
                    Host = "existing.example.com",
                    Username = "deploy",
                    AuthType = AuthType.SshAgent
                }],
                CancellationToken.None);
            Directory.CreateDirectory(Path.Combine(directory, "groups.json"));
            var service = new ConfigurationImportExportService(servers, groups, commands, settings, store);
            var export = CreateExport(new SSHMiniExportServer
            {
                Id = "imported-server",
                Name = "Imported",
                Host = "imported.example.com",
                Username = "deploy",
                AuthType = AuthType.SshAgent
            });

            await Assert.ThrowsAsync<IOException>(() =>
                service.ImportAsync(export, ImportDuplicateResolution.KeepBoth, CancellationToken.None));

            var profile = Assert.Single((await servers.LoadAsync(CancellationToken.None)).Value);
            Assert.Equal("existing-server", profile.Id);
            Assert.Empty((await commands.LoadAsync(CancellationToken.None)).Value);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static SSHMiniExport CreateExport(params SSHMiniExportServer[] servers) => new()
    {
        ExportedAt = DateTimeOffset.UtcNow,
        Servers = servers.ToList(),
        Settings = new SSHMiniExportSettings
        {
            Theme = ApplicationTheme.System,
            TerminalFontSize = 14,
            TerminalLineHeight = 1.1,
            ScrollbackLines = 5000,
            CursorStyle = CursorStyle.Block,
            CursorBlink = true,
            ConfirmMultilinePaste = true,
            ServerAliveIntervalSeconds = 30,
            ServerAliveCountMax = 3,
            ShowRecentServersOnStartup = true,
            ConnectOnDoubleClick = true,
            CloseWindowExits = true
        }
    };

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
