using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Runtime credential values for one managed proxy. The credential vault is their only persistent owner.</summary>
public sealed class ProxyCredentials
{
    [JsonIgnore]
    public string? Username { get; set; }

    [JsonIgnore]
    public string? Password { get; set; }

    [JsonIgnore]
    public string? Method { get; set; }

    public ProxyCredentials Clone() => new()
    {
        Username = Username,
        Password = Password,
        Method = Method
    };
}