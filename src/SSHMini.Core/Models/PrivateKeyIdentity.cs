using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Names a file-referenced or locally managed OpenSSH private key.</summary>
public sealed class PrivateKeyIdentity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public string PrivateKeyPath { get; set; } = string.Empty;

    public PrivateKeySourceType SourceType { get; set; } = PrivateKeySourceType.File;

    [JsonIgnore]
    public string SourceTypeDisplayName => SourceType == PrivateKeySourceType.Text ? "文本" : "文件";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public PrivateKeyIdentity Clone() => new()
    {
        Id = Id,
        Name = Name,
        PrivateKeyPath = PrivateKeyPath,
        SourceType = SourceType,
        CreatedAt = CreatedAt
    };
}
