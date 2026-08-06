namespace SSHMini.Core.Models;

/// <summary>The configuration data carried by one encrypted manual-sync archive.</summary>
public sealed class SyncArchiveSnapshot
{
    public List<ServerProfile> Servers { get; set; } = [];

    public List<ServerGroup> Groups { get; set; } = [];

    public List<QuickCommand> GlobalQuickCommands { get; set; } = [];

    public List<ProxyDefinition> Proxies { get; set; } = [];

    public List<SyncPrivateKeyIdentity> PrivateKeyIdentities { get; set; } = [];

    /// <summary>Maps an identity-associated key-file ID to its raw private-key bytes.</summary>
    public Dictionary<string, byte[]> KeyFiles { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Private-key metadata kept in a sync archive without a local filesystem path.</summary>
public sealed class SyncPrivateKeyIdentity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public PrivateKeySourceType SourceType { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Identifies the matching entry in <see cref="SyncArchiveSnapshot.KeyFiles"/>.</summary>
    public string KeyFileId { get; set; } = string.Empty;

    /// <summary>Original local path used to update server references after a remote restore.</summary>
    public string? SourcePath { get; set; }
}
