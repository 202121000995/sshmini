using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Contains the connection keepalive options passed to the system SSH client.</summary>
public sealed record SshConnectionOptions(
    int ServerAliveIntervalSeconds = 30,
    int ServerAliveCountMax = 3,
    ResolvedProxy? Proxy = null)
{
    public void Validate()
    {
        if (ServerAliveIntervalSeconds is < 1 or > 3600)
        {
            throw new ArgumentOutOfRangeException(nameof(ServerAliveIntervalSeconds));
        }

        if (ServerAliveCountMax is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(ServerAliveCountMax));
        }
    }
}
