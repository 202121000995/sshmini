using System.Globalization;
using System.Net;
using System.Net.Sockets;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Adds isolated OpenSSH proxy arguments after validating shell-sensitive proxy command values.</summary>
internal static class OpenSshProxyArguments
{
    public static void AddTo(List<string> arguments, ResolvedProxy? proxy, string targetHost)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetHost);
        if (proxy is null)
        {
            return;
        }

        switch (proxy)
        {
            case ResolvedProxy.Network network:
                AddNetworkProxy(arguments, network, targetHost);
                break;
            case ResolvedProxy.JumpHost jumpHost:
                AddJumpHost(arguments, jumpHost);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(proxy), "Proxy type is invalid.");
        }
    }

    private static void AddNetworkProxy(List<string> arguments, ResolvedProxy.Network proxy, string targetHost)
    {
        if (!Enum.IsDefined(proxy.Type))
        {
            throw new ArgumentOutOfRangeException(nameof(proxy), "Proxy type is invalid.");
        }

        _ = FormatSafeHost(targetHost);
        var proxyHostAndPort = FormatSafeHostAndPort(proxy.Host, proxy.Port);
        var helperPath = Environment.GetEnvironmentVariable("SSHMINI_PROXY_HELPER");
        var proxyCommand = string.IsNullOrWhiteSpace(helperPath)
            ? $"nc -X {(proxy.Type == ProxyType.Http ? "connect" : "5")} -x {proxyHostAndPort} %h %p"
            : BuildWindowsProxyCommand(helperPath, proxy.Type, proxyHostAndPort);
        arguments.Add("-o");
        arguments.Add($"ProxyCommand={proxyCommand}");
    }

    private static void AddJumpHost(List<string> arguments, ResolvedProxy.JumpHost jumpHost)
    {
        if (!IsSafeUsername(jumpHost.Username))
        {
            throw new ArgumentException("Jump-host usernames must contain only letters, digits, '.', '_', or '-'.", nameof(jumpHost));
        }

        arguments.Add("-J");
        arguments.Add($"{jumpHost.Username}@{FormatSafeHostAndPort(jumpHost.Host, jumpHost.Port)}");
    }

    private static string FormatSafeHostAndPort(string host, int port)
    {
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        var normalizedHost = FormatSafeHost(host);
        return $"{normalizedHost}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string FormatSafeHost(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (!string.Equals(host, host.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("Proxy hosts cannot start or end with whitespace.", nameof(host));
        }

        if (host.IndexOf('%') >= 0)
        {
            throw new ArgumentException("Proxy hosts cannot contain percent-encoding or address scopes.", nameof(host));
        }

        var addressCandidate = host.Trim('[', ']');
        if (IPAddress.TryParse(addressCandidate, out var address))
        {
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return $"[{addressCandidate}]";
            }

            return addressCandidate;
        }

        if (!IsSafeHostName(host))
        {
            throw new ArgumentException("Proxy hosts must be a hostname or IP address without shell-sensitive characters.", nameof(host));
        }

        return host;
    }

    private static bool IsSafeHostName(string host) =>
        host.Length > 0
        && host.All(static character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-');

    private static bool IsSafeUsername(string username) =>
        !string.IsNullOrWhiteSpace(username)
        && username.All(static character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static string BuildWindowsProxyCommand(string helperPath, ProxyType type, string proxyHostAndPort)
    {
        var mode = type == ProxyType.Http ? "http" : "socks5";
        return $"\"{helperPath.Replace("\"", "\\\"", StringComparison.Ordinal)}\" --sshmini-proxy-connect {mode} {proxyHostAndPort} %h %p";
    }
}
