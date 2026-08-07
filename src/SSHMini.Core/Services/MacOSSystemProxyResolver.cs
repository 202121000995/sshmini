using System.Diagnostics;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Reads the active macOS SOCKS or HTTP proxy without persisting system credentials.</summary>
public static class MacOSSystemProxyResolver
{
    public static async Task<ResolvedProxy.Network?> ResolveAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "/usr/sbin/scutil",
                ArgumentList = { "--proxy" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.Start();
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            return null;
        }

        var values = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static line => line.Split(':', 2, StringSplitOptions.TrimEntries))
            .Where(static parts => parts.Length == 2)
            .ToDictionary(static parts => parts[0], static parts => parts[1], StringComparer.Ordinal);

        return TryGetProxy(values, "SOCKS", ProxyType.Socks5)
            ?? TryGetProxy(values, "HTTP", ProxyType.Http);
    }

    private static ResolvedProxy.Network? TryGetProxy(
        IReadOnlyDictionary<string, string> values,
        string prefix,
        ProxyType type)
    {
        if (!values.TryGetValue($"{prefix}Enable", out var enabled)
            || enabled != "1"
            || !values.TryGetValue($"{prefix}Proxy", out var host)
            || !values.TryGetValue($"{prefix}Port", out var portText)
            || !int.TryParse(portText, out var port)
            || string.IsNullOrWhiteSpace(host)
            || port is < 1 or > 65535)
        {
            return null;
        }

        return new ResolvedProxy.Network(type, host, port);
    }
}
