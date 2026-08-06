using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Loads and stores user-managed proxy definitions.</summary>
public sealed class ProxyDefinitionRepository
{
    private const string FileName = "proxies.json";
    private readonly JsonConfigurationStore _store;

    public ProxyDefinitionRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<ProxyDefinition>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<ProxyDefinition>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<ProxyDefinition> definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        return _store.SaveAsync(FileName, definitions.Select(static definition => definition.Clone()).ToList(), cancellationToken);
    }
}
