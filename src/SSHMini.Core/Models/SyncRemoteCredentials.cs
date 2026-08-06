using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Runtime credential values for one sync remote. The vault is the only persistent owner of these values.</summary>
public sealed class SyncRemoteCredentials
{
    [JsonIgnore]
    public string? WebDavUsername { get; set; }

    [JsonIgnore]
    public string? WebDavPassword { get; set; }

    [JsonIgnore]
    public string? S3AccessKeyId { get; set; }

    [JsonIgnore]
    public string? S3SecretAccessKey { get; set; }

    [JsonIgnore]
    public string? S3SessionToken { get; set; }

    [JsonIgnore]
    public string? ArchivePassword { get; set; }

    public SyncRemoteCredentials Clone() => new()
    {
        WebDavUsername = WebDavUsername,
        WebDavPassword = WebDavPassword,
        S3AccessKeyId = S3AccessKeyId,
        S3SecretAccessKey = S3SecretAccessKey,
        S3SessionToken = S3SessionToken,
        ArchivePassword = ArchivePassword
    };
}
