namespace SSHMini.Core.Models;

public sealed record ScpTransferRequest(
    ScpTransferDirection Direction,
    string LocalPath,
    string RemotePath,
    ResolvedProxy? Proxy = null);
