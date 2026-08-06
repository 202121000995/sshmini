namespace SSHMini.Core.Models;

/// <summary>Persistable remote location details for a manual sync archive. Credentials are intentionally excluded.</summary>
public sealed class SyncRemoteConnection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public SyncProvider Provider { get; set; }

    /// <summary>An absolute WebDAV URL or an optional S3-compatible service endpoint.</summary>
    public string RemoteEndpoint { get; set; } = string.Empty;

    /// <summary>The remote WebDAV path or S3 object key for the encrypted archive.</summary>
    public string ObjectKey { get; set; } = string.Empty;

    /// <summary>An optional remote directory/prefix so archives are not stored at the storage root.</summary>
    public string? RemoteDirectory { get; set; }

    public string? S3Bucket { get; set; }

    public string? S3Region { get; set; }

    /// <summary>Uses path-style bucket addressing for S3-compatible endpoints.</summary>
    public bool S3UsePathStyleAddressing { get; set; }
}
