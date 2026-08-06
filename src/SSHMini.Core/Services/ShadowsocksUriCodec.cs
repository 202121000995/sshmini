using System.Text;

namespace SSHMini.Core.Services;

/// <summary>Fields parsed from an ss:// subscription link.</summary>
public sealed record ShadowsocksLink(
    string Method,
    string Password,
    string Host,
    int Port,
    string? Tag);

/// <summary>Parses both the legacy base64 and the SIP002 (base64url userinfo) ss:// link formats.</summary>
public static class ShadowsocksUriCodec
{
    public static ShadowsocksLink? Parse(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.StartsWith("ss://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var payload = link[5..];
        string? tag = null;
        var hashIndex = payload.IndexOf('#');
        if (hashIndex >= 0)
        {
            tag = payload[(hashIndex + 1)..];
            payload = payload[..hashIndex];
        }

        var queryIndex = payload.IndexOf('?');
        if (queryIndex >= 0)
        {
            payload = payload[..queryIndex];
        }

        if (payload.Contains('@'))
        {
            var atIndex = payload.LastIndexOf('@');
            var userInfo = DecodeBase64(payload[..atIndex]);
            if (userInfo is null)
            {
                return null;
            }

            var hostPort = payload[(atIndex + 1)..];
            return BuildLink(userInfo, hostPort, tag);
        }

        var whole = DecodeBase64(payload);
        if (whole is null)
        {
            return null;
        }

        var lastAt = whole.LastIndexOf('@');
        if (lastAt <= 0)
        {
            return null;
        }

        return BuildLink(whole[..lastAt], whole[(lastAt + 1)..], tag);
    }

    private static ShadowsocksLink? BuildLink(string userInfo, string hostPort, string? tag)
    {
        var colon = userInfo.IndexOf(':');
        if (colon <= 0 || string.IsNullOrWhiteSpace(userInfo[(colon + 1)..]))
        {
            return null;
        }

        var method = userInfo[..colon].Trim();
        var password = userInfo[(colon + 1)..].Trim();
        if (!TryParseHostPort(hostPort, out var host, out var port))
        {
            return null;
        }

        return new ShadowsocksLink(method, password, host, port, tag);
    }

    private static bool TryParseHostPort(string hostPort, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(hostPort))
        {
            return false;
        }

        var lastColon = hostPort.LastIndexOf(':');
        if (lastColon <= 0)
        {
            return false;
        }

        host = hostPort[..lastColon];
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            host = host[1..^1];
        }

        return !string.IsNullOrWhiteSpace(host)
            && int.TryParse(hostPort[(lastColon + 1)..], out port)
            && port is > 0 and <= 65535;
    }

    private static string? DecodeBase64(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        switch (normalized.Length % 4)
        {
            case 2:
                normalized += "==";
                break;
            case 3:
                normalized += "=";
                break;
            case 1:
                return null;
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(normalized));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}