using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Stores non-secret manual sync destinations. Credentials are runtime-only.</summary>
public sealed class SyncRemoteRepository
{
    private const string FileName = "sync-remotes.json";
    private readonly JsonConfigurationStore _store;

    public SyncRemoteRepository(JsonConfigurationStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<ConfigurationReadResult<List<SyncRemoteConnection>>> LoadAsync(CancellationToken cancellationToken) =>
        _store.LoadAsync<List<SyncRemoteConnection>>(FileName, static () => [], cancellationToken);

    public Task SaveAsync(IEnumerable<SyncRemoteConnection> connections, CancellationToken cancellationToken) =>
        _store.SaveAsync(FileName, connections.Select(Clone).ToList(), cancellationToken);

    public static SyncRemoteConnection Clone(SyncRemoteConnection connection) => new()
    {
        Id = connection.Id,
        Name = connection.Name,
        Provider = connection.Provider,
        RemoteEndpoint = connection.RemoteEndpoint,
        ObjectKey = connection.ObjectKey,
        RemoteDirectory = connection.RemoteDirectory,
        S3Bucket = connection.S3Bucket,
        S3Region = connection.S3Region,
        S3UsePathStyleAddressing = connection.S3UsePathStyleAddressing
    };
}
