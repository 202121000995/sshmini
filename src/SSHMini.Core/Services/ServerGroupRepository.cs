using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Loads and stores the user-managed server group collection.</summary>
public sealed class ServerGroupRepository
{
    private const string FileName = "groups.json";
    private readonly JsonConfigurationStore _store;

    public ServerGroupRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<ServerGroup>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<ServerGroup>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<ServerGroup> groups, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, groups.ToList(), cancellationToken);
}
