namespace SSHMini.Core.Models;

public sealed class ServerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 22;

    public string Username { get; set; } = string.Empty;

    public AuthType AuthType { get; set; }

    public string? PrivateKeyPath { get; set; }

    public string? Password { get; set; }

    public string? Group { get; set; }

    public string? Remarks { get; set; }

    public ProxyMode ProxyMode { get; set; } = ProxyMode.None;

    public string? ManagedProxyId { get; set; }

    public string? JumpHostServerId { get; set; }

    public DateTimeOffset? LastConnectedAt { get; set; }

    public ServerProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Host = Host,
        Port = Port,
        Username = Username,
        AuthType = AuthType,
        PrivateKeyPath = PrivateKeyPath,
        Password = Password,
        Group = Group,
        Remarks = Remarks,
        ProxyMode = ProxyMode,
        ManagedProxyId = ManagedProxyId,
        JumpHostServerId = JumpHostServerId,
        LastConnectedAt = LastConnectedAt
    };
}
