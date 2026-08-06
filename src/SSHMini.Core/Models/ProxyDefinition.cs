using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Represents a user-managed HTTP, SOCKS5, or Shadowsocks proxy endpoint.</summary>
public sealed class ProxyDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public ProxyType Type { get; set; }

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; }

    /// <summary>Runtime-only SOCKS5 authentication username. Never persisted to <c>proxies.json</c>.</summary>
    [JsonIgnore]
    public string? Username { get; set; }

    /// <summary>Runtime-only password for SOCKS5 authentication or the Shadowsocks payload password.</summary>
    [JsonIgnore]
    public string? Password { get; set; }

    /// <summary>Runtime-only cipher name for Shadowsocks (for example <c>aes-128-gcm</c>).</summary>
    [JsonIgnore]
    public string? Method { get; set; }

    public ProxyDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Type = Type,
        Host = Host,
        Port = Port,
        Username = Username,
        Password = Password,
        Method = Method
    };
}
