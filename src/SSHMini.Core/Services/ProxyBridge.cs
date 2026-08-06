using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>
/// Runs a loopback SOCKS5 server that forwards connections through an authenticated SOCKS5 server
/// or a Shadowsocks tunnel. OpenSSH uses <c>ProxyCommand=nc -X 5 -x 127.0.0.1:&lt;port&gt;</c> to reach it.
/// </summary>
public sealed class ProxyBridge : IAsyncDisposable
{
    private const byte Socks5Version = 0x05;
    private const byte MethodNoAuth = 0x00;
    private const byte MethodUserPass = 0x02;
    private const byte CommandConnect = 0x01;
    private const byte AddressTypeIpv4 = 0x01;
    private const byte AddressTypeDomain = 0x03;
    private const byte AddressTypeIpv6 = 0x04;

    private readonly TcpListener _listener;
    private readonly ResolvedProxy.Network _upstream;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<Task> _connections = [];
    private ResolvedProxy.Network? _localNetwork;
    private bool _disposed;

    private ProxyBridge(TcpListener listener, ResolvedProxy.Network upstream)
    {
        _listener = listener;
        _upstream = upstream;
    }

    public static bool RequiresBridge(ResolvedProxy? proxy) =>
        proxy is ResolvedProxy.Network network
        && (network.Type == ProxyType.Shadowsocks
            || (network.Type == ProxyType.Socks5
                && (!string.IsNullOrEmpty(network.Username) || !string.IsNullOrEmpty(network.Password))));

    public static Task<ProxyBridge> StartAsync(ResolvedProxy.Network upstream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var bridge = new ProxyBridge(listener, upstream)
        {
            _localNetwork = new ResolvedProxy.Network(ProxyType.Socks5, "127.0.0.1", port)
        };
        _ = bridge.AcceptLoopAsync();
        return Task.FromResult(bridge);
    }

    /// <summary>Starts a bridge only when the selected proxy cannot be expressed by <c>nc</c>.</summary>
    public static async Task<ProxyBridge?> StartIfNeededAsync(ResolvedProxy? proxy, CancellationToken cancellationToken) =>
        proxy is ResolvedProxy.Network network && RequiresBridge(network)
            ? await StartAsync(network, cancellationToken).ConfigureAwait(false)
            : null;

    public ResolvedProxy.Network LocalNetwork => _localNetwork
        ?? throw new InvalidOperationException("The proxy bridge has not been started.");

    public async Task StopAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
            // The listener may already be closed.
        }

        Task[] connections;
        lock (_connections)
        {
            connections = _connections.ToArray();
        }

        await Task.WhenAll(connections).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_lifetime.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_lifetime.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            var task = HandleClientAsync(client);
            lock (_connections)
            {
                _connections.Add(task);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using var clientStream = client.GetStream();
            client.NoDelay = true;

            var (targetHost, targetPort) = await ReadSocks5ConnectAsync(clientStream, _lifetime.Token).ConfigureAwait(false);
            if (targetHost is null)
            {
                return;
            }

            using TcpClient upstream = new();
            await upstream.ConnectAsync(_upstream.Host, _upstream.Port, _lifetime.Token).ConfigureAwait(false);
            upstream.NoDelay = true;
            var upstreamStream = upstream.GetStream();

            if (_upstream.Type == ProxyType.Shadowsocks)
            {
                var method = _upstream.Method ?? "aes-128-gcm";
                if (Shadowsocks2022Cipher.IsSupportedMethod(method))
                {
                    using var cipher = Shadowsocks2022Cipher.Connect(upstreamStream, _upstream.Password ?? string.Empty, method);
                    cipher.SendRequest(targetHost, targetPort);
                    await WriteSocks5SuccessAsync(clientStream).ConfigureAwait(false);
                    await RelayShadowsocks2022Async(clientStream, cipher, _lifetime.Token).ConfigureAwait(false);
                }
                else
                {
                    using var cipher = ShadowsocksCipher.Create(upstreamStream, _upstream.Password ?? string.Empty, method);
                    cipher.Write(EncodeTargetAddress(targetHost, targetPort));
                    await WriteSocks5SuccessAsync(clientStream).ConfigureAwait(false);
                    await RelayShadowsocksAsync(clientStream, cipher, _lifetime.Token).ConfigureAwait(false);
                }
            }
            else
            {
                await AuthenticateUpstreamSocks5Async(upstreamStream, targetHost, targetPort, _lifetime.Token).ConfigureAwait(false);
                await WriteSocks5SuccessAsync(clientStream).ConfigureAwait(false);
                await RelayPlainAsync(clientStream, upstreamStream, _lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The bridge is shutting down.
        }
        catch (SocketException)
        {
            // A single client failure must not break the bridge.
        }
        catch (IOException)
        {
        }
        catch (CryptographicException)
        {
        }
        finally
        {
            client.Dispose();
        }
    }

    private async Task AuthenticateUpstreamSocks5Async(
        Stream stream,
        string targetHost,
        int targetPort,
        CancellationToken cancellationToken)
    {
        stream.Write([Socks5Version, 0x01, MethodUserPass]);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        var methodReply = new byte[2];
        await ReadExactlyAsync(stream, methodReply, cancellationToken).ConfigureAwait(false);
        if (methodReply[1] != MethodUserPass)
        {
            throw new InvalidOperationException("The upstream SOCKS5 server does not accept username/password authentication.");
        }

        var usernameBytes = Encoding.UTF8.GetBytes(_upstream.Username ?? string.Empty);
        var passwordBytes = Encoding.UTF8.GetBytes(_upstream.Password ?? string.Empty);
        try
        {
            var auth = new byte[1 + 1 + usernameBytes.Length + 1 + passwordBytes.Length];
            auth[0] = 0x01;
            auth[1] = (byte)usernameBytes.Length;
            usernameBytes.CopyTo(auth, 2);
            auth[2 + usernameBytes.Length] = (byte)passwordBytes.Length;
            passwordBytes.CopyTo(auth, 3 + usernameBytes.Length);
            stream.Write(auth);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Array.Clear(usernameBytes);
            Array.Clear(passwordBytes);
        }

        var authReply = new byte[2];
        await ReadExactlyAsync(stream, authReply, cancellationToken).ConfigureAwait(false);
        if (authReply[0] != 0x01 || authReply[1] != 0x00)
        {
            throw new InvalidOperationException("The upstream SOCKS5 server rejected the username/password credentials.");
        }

        var connect = EncodeConnectRequest(targetHost, targetPort);
        stream.Write(connect);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        var connectReply = new byte[4];
        await ReadExactlyAsync(stream, connectReply, cancellationToken).ConfigureAwait(false);
        if (connectReply[0] != Socks5Version || connectReply[1] != 0x00)
        {
            throw new InvalidOperationException("The upstream SOCKS5 server rejected the target connection.");
        }

        var addressLength = connectReply[3] switch
        {
            AddressTypeIpv4 => 4,
            AddressTypeIpv6 => 16,
            AddressTypeDomain => (await ReadDomainLengthAsync(stream, cancellationToken).ConfigureAwait(false)) + 1,
            _ => 0
        };
        var remainder = new byte[addressLength + 2];
        await ReadExactlyAsync(stream, remainder, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ReadDomainLengthAsync(Stream stream, CancellationToken cancellationToken)
    {
        var lengthBuffer = new byte[1];
        await ReadExactlyAsync(stream, lengthBuffer, cancellationToken).ConfigureAwait(false);
        return lengthBuffer[0];
    }

    private static async Task<(string? Host, int Port)> ReadSocks5ConnectAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var methodBuffer = new byte[2];
        await ReadExactlyAsync(stream, methodBuffer, cancellationToken).ConfigureAwait(false);
        if (methodBuffer[0] != Socks5Version)
        {
            return (null, 0);
        }

        var methods = new byte[methodBuffer[1]];
        await ReadExactlyAsync(stream, methods, cancellationToken).ConfigureAwait(false);
        stream.WriteByte(Socks5Version);
        stream.WriteByte(MethodNoAuth);

        var requestHeader = new byte[4];
        await ReadExactlyAsync(stream, requestHeader, cancellationToken).ConfigureAwait(false);
        if (requestHeader[0] != Socks5Version || requestHeader[1] != CommandConnect)
        {
            return (null, 0);
        }

        var host = requestHeader[3] switch
        {
            AddressTypeIpv4 => await ReadAddressAsync(stream, 4, cancellationToken).ConfigureAwait(false),
            AddressTypeIpv6 => await ReadAddressAsync(stream, 16, cancellationToken).ConfigureAwait(false),
            AddressTypeDomain => await ReadDomainAsync(stream, cancellationToken).ConfigureAwait(false),
            _ => null
        };
        if (host is null)
        {
            return (null, 0);
        }

        var portBuffer = new byte[2];
        await ReadExactlyAsync(stream, portBuffer, cancellationToken).ConfigureAwait(false);
        var port = (portBuffer[0] << 8) | portBuffer[1];
        return (host, port);
    }

    private static async Task<string> ReadAddressAsync(Stream stream, int length, CancellationToken cancellationToken)
    {
        var buffer = new byte[length];
        await ReadExactlyAsync(stream, buffer, cancellationToken).ConfigureAwait(false);
        return new IPAddress(buffer).ToString();
    }

    private static async Task<string> ReadDomainAsync(Stream stream, CancellationToken cancellationToken)
    {
        var lengthBuffer = new byte[1];
        await ReadExactlyAsync(stream, lengthBuffer, cancellationToken).ConfigureAwait(false);
        var buffer = new byte[lengthBuffer[0]];
        await ReadExactlyAsync(stream, buffer, cancellationToken).ConfigureAwait(false);
        return Encoding.ASCII.GetString(buffer);
    }

    private static byte[] EncodeConnectRequest(string host, int port)
    {
        var address = EncodeTargetAddress(host, port);
        var request = new byte[3 + address.Length];
        request[0] = Socks5Version;
        request[1] = CommandConnect;
        request[2] = 0x00;
        address.CopyTo(request, 3);
        return request;
    }

    private static byte[] EncodeTargetAddress(string host, int port)
    {
        var portBytes = new[] { (byte)(port >> 8), (byte)port };
        if (IPAddress.TryParse(host, out var address))
        {
            var bytes = address.GetAddressBytes();
            var result = new byte[1 + bytes.Length + 2];
            result[0] = address.AddressFamily == AddressFamily.InterNetwork ? AddressTypeIpv4 : AddressTypeIpv6;
            bytes.CopyTo(result, 1);
            portBytes.CopyTo(result, 1 + bytes.Length);
            return result;
        }

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var domain = new byte[1 + 1 + hostBytes.Length + 2];
        domain[0] = AddressTypeDomain;
        domain[1] = (byte)hostBytes.Length;
        hostBytes.CopyTo(domain, 2);
        portBytes.CopyTo(domain, 2 + hostBytes.Length);
        return domain;
    }

    private static async Task WriteSocks5SuccessAsync(Stream stream)
    {
        stream.Write([Socks5Version, 0x00, 0x00, AddressTypeIpv4, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static async Task RelayPlainAsync(Stream clientStream, Stream upstreamStream, CancellationToken cancellationToken)
    {
        var clientToUpstream = PumpAsync(
            clientStream,
            async buffer => await clientStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false),
            async data => await upstreamStream.WriteAsync(data, cancellationToken).ConfigureAwait(false));
        var upstreamToClient = PumpAsync(
            upstreamStream,
            async buffer => await upstreamStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false),
            async data => await clientStream.WriteAsync(data, cancellationToken).ConfigureAwait(false));
        await Task.WhenAny(clientToUpstream, upstreamToClient).ConfigureAwait(false);
    }

    private static async Task RelayShadowsocksAsync(Stream clientStream, ShadowsocksCipher cipher, CancellationToken cancellationToken)
    {
        var clientToCipher = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await clientStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                cipher.Write(buffer.AsMemory(0, read));
            }
        }, cancellationToken);
        var cipherToClient = Task.Run(async () =>
        {
            while (true)
            {
                var data = await cipher.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (data.Length == 0)
                {
                    continue;
                }

                await clientStream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);
        await Task.WhenAny(clientToCipher, cipherToClient).ConfigureAwait(false);
    }

    private static async Task RelayShadowsocks2022Async(Stream clientStream, Shadowsocks2022Cipher cipher, CancellationToken cancellationToken)
    {
        var clientToCipher = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await clientStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                cipher.WritePayload(buffer.AsMemory(0, read));
            }
        }, cancellationToken);
        var cipherToClient = Task.Run(async () =>
        {
            while (true)
            {
                var data = await cipher.ReadPayloadAsync(cancellationToken).ConfigureAwait(false);
                if (data.Length == 0)
                {
                    continue;
                }

                await clientStream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);
        await Task.WhenAny(clientToCipher, cipherToClient).ConfigureAwait(false);
    }

    private static async Task PumpAsync(
        Stream source,
        Func<Memory<byte>, Task<int>> read,
        Func<ReadOnlyMemory<byte>, Task> write)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var readBytes = await read(buffer).ConfigureAwait(false);
            if (readBytes <= 0)
            {
                break;
            }

            await write(buffer.AsMemory(0, readBytes)).ConfigureAwait(false);
        }
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new EndOfStreamException("The SOCKS5 stream ended unexpectedly.");
            }

            offset += read;
        }
    }
}