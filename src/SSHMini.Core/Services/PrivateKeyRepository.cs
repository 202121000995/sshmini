using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Persists named references to local private-key files.</summary>
public sealed class PrivateKeyRepository
{
    private const string FileName = "private-keys.json";
    private readonly JsonConfigurationStore _store;

    public PrivateKeyRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<PrivateKeyIdentity>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<PrivateKeyIdentity>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<PrivateKeyIdentity> identities, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, identities.Select(static identity => identity.Clone()).ToList(), cancellationToken);
}
