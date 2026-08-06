namespace SSHMini.Core.Models;

public enum SessionState
{
    Created,
    Connecting,
    Connected,
    Disconnecting,
    Disconnected,
    Failed
}
