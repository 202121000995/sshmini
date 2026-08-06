using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Loads and stores non-sensitive application settings.</summary>
public sealed class AppSettingsRepository
{
    private const string FileName = "settings.json";
    private readonly JsonConfigurationStore _store;

    public AppSettingsRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<AppSettings>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync(FileName, static () => new AppSettings(), cancellationToken);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, settings, cancellationToken);
}
