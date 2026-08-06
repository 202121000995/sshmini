namespace SSHMini.Core.Models;

/// <summary>Contains proxy connection details already resolved from a profile's selected mode.</summary>
public abstract record ResolvedProxy
{
    private ResolvedProxy()
    {
    }

    public sealed record Network(
        ProxyType Type,
        string Host,
        int Port,
        string? Username = null,
        string? Password = null,
        string? Method = null) : ResolvedProxy;

    public sealed record JumpHost(string Username, string Host, int Port) : ResolvedProxy;
}
