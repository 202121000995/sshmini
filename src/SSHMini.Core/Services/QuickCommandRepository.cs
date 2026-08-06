using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Loads and stores quick commands separately from server connection data.</summary>
public sealed class QuickCommandRepository
{
    private const string FileName = "commands.json";
    private readonly JsonConfigurationStore _store;

    public QuickCommandRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<QuickCommand>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<QuickCommand>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<QuickCommand> commands, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, commands.ToList(), cancellationToken);
}
