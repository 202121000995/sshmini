using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Loads and stores the saved server profile collection.</summary>
public sealed class ServerProfileRepository
{
    private const string FileName = "servers.json";
    private readonly JsonConfigurationStore _store;

    public ServerProfileRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<ServerProfile>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<ServerProfile>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<ServerProfile> profiles, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, profiles.ToList(), cancellationToken);
}
