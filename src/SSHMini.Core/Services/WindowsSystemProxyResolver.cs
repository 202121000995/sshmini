using System.Net;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Reads the active Windows system proxy without persisting system credentials.</summary>
public static class WindowsSystemProxyResolver
{
    public static ResolvedProxy.Network? Resolve()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var proxy = WebRequest.DefaultWebProxy;
        if (proxy is null)
        {
            return null;
        }

        var probe = new Uri("https://sshmini.invalid");
        var endpoint = proxy.GetProxy(probe);
        if (endpoint is null || endpoint == probe || !endpoint.IsAbsoluteUri || string.IsNullOrWhiteSpace(endpoint.Host))
        {
            return null;
        }

        var port = endpoint.IsDefaultPort
            ? endpoint.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80
            : endpoint.Port;
        return port is >= 1 and <= 65535
            ? new ResolvedProxy.Network(ProxyType.Http, endpoint.Host, port)
            : null;
    }
}
