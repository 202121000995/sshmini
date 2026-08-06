using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Runtime-only WebDAV credentials and absolute archive URLs.</summary>
public sealed record WebDavSyncRequest(
    Uri UploadUrl,
    Uri DownloadUrl,
    [property: JsonIgnore] string Username,
    [property: JsonIgnore] string Password,
    Uri? BaseUrl = null,
    string? RemoteDirectory = null);

/// <summary>Runtime-only S3 credentials paired with persistable remote location details.</summary>
public sealed record S3SyncRequest(
    SyncRemoteConnection Connection,
    [property: JsonIgnore] string AccessKeyId,
    [property: JsonIgnore] string SecretAccessKey,
    [property: JsonIgnore] string? SessionToken = null);
