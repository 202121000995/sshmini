using Avalonia;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SSHMini.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (ProxyConnectCommand.TryRun(args, out var exitCode))
        {
            Environment.ExitCode = exitCode;
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

internal static class ProxyConnectCommand
{
    private const string Command = "--sshmini-proxy-connect";

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || !string.Equals(args[0], Command, StringComparison.Ordinal))
        {
            return false;
        }

        if (args.Length != 5
            || (args[1] is not "http" and not "socks5")
            || !TryParseEndpoint(args[2], out var proxyHost, out var proxyPort)
            || !TryParsePort(args[4], out var targetPort))
        {
            Console.Error.WriteLine("Invalid SSHMini proxy helper arguments.");
            exitCode = 2;
            return true;
        }

        try
        {
            RunAsync(args[1], proxyHost, proxyPort, args[3], targetPort).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"SSHMini proxy helper failed: {exception.Message}");
            exitCode = 1;
        }

        return true;
    }

    private static async Task RunAsync(string mode, string proxyHost, int proxyPort, string targetHost, int targetPort)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(proxyHost, proxyPort).ConfigureAwait(false);
        await using var stream = client.GetStream();
        if (mode == "http")
        {
            await ConnectHttpAsync(stream, targetHost, targetPort).ConfigureAwait(false);
        }
        else
        {
            await ConnectSocks5Async(stream, targetHost, targetPort).ConfigureAwait(false);
        }

        var inputToProxy = Console.OpenStandardInput().CopyToAsync(stream);
        var proxyToOutput = stream.CopyToAsync(Console.OpenStandardOutput());
        await Task.WhenAny(inputToProxy, proxyToOutput).ConfigureAwait(false);
    }

    private static async Task ConnectHttpAsync(Stream stream, string host, int port)
    {
        var target = host.Contains(':') ? $"[{host}]:{port}" : $"{host}:{port}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n\r\n")).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        var response = new List<byte>();
        var buffer = new byte[1];
        while (response.Count < 16 * 1024)
        {
            if (await stream.ReadAsync(buffer).ConfigureAwait(false) != 1)
            {
                throw new IOException("The HTTP proxy closed the connection.");
            }

            response.Add(buffer[0]);
            if (response.Count >= 4 && response[^4..].SequenceEqual("\r\n\r\n"u8.ToArray()))
            {
                break;
            }
        }

        var status = Encoding.ASCII.GetString([.. response]).Split('\r', 2)[0];
        if (!status.Contains(" 200 ", StringComparison.Ordinal))
        {
            throw new IOException($"The HTTP proxy rejected the connection: {status}");
        }
    }

    private static async Task ConnectSocks5Async(Stream stream, string host, int port)
    {
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }).ConfigureAwait(false);
        var greeting = new byte[2];
        await ReadExactlyAsync(stream, greeting).ConfigureAwait(false);
        if (greeting is not [0x05, 0x00])
        {
            throw new IOException("The SOCKS5 proxy does not allow unauthenticated connections.");
        }

        var request = new List<byte> { 0x05, 0x01, 0x00 };
        if (IPAddress.TryParse(host, out var address))
        {
            var bytes = address.GetAddressBytes();
            request.Add(address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x04);
            request.AddRange(bytes);
        }
        else
        {
            var bytes = Encoding.ASCII.GetBytes(host);
            if (bytes.Length is 0 or > 255)
            {
                throw new ArgumentException("The SOCKS5 target hostname is invalid.");
            }

            request.Add(0x03);
            request.Add((byte)bytes.Length);
            request.AddRange(bytes);
        }

        request.Add((byte)(port >> 8));
        request.Add((byte)port);
        await stream.WriteAsync(request.ToArray()).ConfigureAwait(false);
        var reply = new byte[4];
        await ReadExactlyAsync(stream, reply).ConfigureAwait(false);
        if (reply[0] != 0x05 || reply[1] != 0x00)
        {
            throw new IOException("The SOCKS5 proxy rejected the connection.");
        }

        var remaining = reply[3] switch { 0x01 => 6, 0x04 => 18, 0x03 => -1, _ => throw new IOException("The SOCKS5 reply is invalid.") };
        if (remaining < 0)
        {
            var length = new byte[1];
            await ReadExactlyAsync(stream, length).ConfigureAwait(false);
            remaining = length[0] + 2;
        }

        await ReadExactlyAsync(stream, new byte[remaining]).ConfigureAwait(false);
    }

    private static bool TryParseEndpoint(string value, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (!Uri.TryCreate($"tcp://{value}", UriKind.Absolute, out var endpoint) || string.IsNullOrWhiteSpace(endpoint.Host))
        {
            return false;
        }

        host = endpoint.Host;
        port = endpoint.Port;
        return TryParsePort(port.ToString(), out port);
    }

    private static bool TryParsePort(string value, out int port) => int.TryParse(value, out port) && port is >= 1 and <= 65535;

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..]).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("The proxy closed the connection.");
            }

            offset += read;
        }
    }
}
