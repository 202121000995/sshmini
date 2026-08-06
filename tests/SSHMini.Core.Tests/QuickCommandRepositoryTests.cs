using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class QuickCommandRepositoryTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsGlobalQuickCommandsWithoutServerIds()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new QuickCommandRepository(new JsonConfigurationStore(directory));
            await repository.SaveAsync(
                [
                    new QuickCommand { Id = "command-1", Name = "状态", Command = "uptime", SortOrder = 20 },
                    new QuickCommand { Id = "command-2", Name = "磁盘", Command = "df -h", SortOrder = 10 }
                ],
                CancellationToken.None);

            var result = await repository.LoadAsync(CancellationToken.None);

            Assert.Equal(2, result.Value.Count);
            Assert.Contains(result.Value, command =>
                command.Id == "command-1"
                && command.Name == "状态"
                && command.Command == "uptime"
                && command.SortOrder == 20);
            var persistedJson = await File.ReadAllTextAsync(Path.Combine(directory, "commands.json"));
            Assert.DoesNotContain("serverId", persistedJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
