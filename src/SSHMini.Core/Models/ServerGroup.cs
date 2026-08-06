namespace SSHMini.Core.Models;

/// <summary>Represents a user-managed server group.</summary>
public sealed class ServerGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public ServerGroup Clone() => new()
    {
        Id = Id,
        Name = Name,
        SortOrder = SortOrder
    };
}
