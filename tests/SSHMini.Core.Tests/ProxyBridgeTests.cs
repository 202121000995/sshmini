using System.Net;
using System.Net.Sockets;
using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ProxyBridgeTests
{
    [Fact]
    public async Task ForwardsThroughAuthenticatedSocks5Upstream()
    {
        using var echo = await StartEchoServerAsync();
        using var upstream = await StartSocks5ServerAsync(echo.Port, "user", "pass");
        var upstreamProxy = new ResolvedProxy.Network(ProxyType.Socks5, "127.0.0.1", upstream.Port, "user", "pass");
        await using var bridge = await ProxyBridge.StartAsync(upstreamProxy, CancellationToken.None);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, bridge.LocalNetwork.Port);
        await Socks5ConnectAsync(client.GetStream(), "127.0.0.1", echo.Port);
        var stream = client.GetStream();
        await stream.WriteAsync("ping"u8.ToArray());
        var buffer = new byte[4];
        var read = await stream.ReadAsync(buffer);
        Assert.Equal("ping", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public async Task ForwardsThroughShadowsocksUpstream()
    {
        using var echo = await StartEchoServerAsync();
        using var upstream = await StartShadowsocksServerAsync(echo.Port, "secret", "chacha20-ietf-poly1305");
        var upstreamProxy = new ResolvedProxy.Network(ProxyType.Shadowsocks, "127.0.0.1", upstream.Port, Method: "chacha20-ietf-poly1305", Password: "secret");
        await using var bridge = await ProxyBridge.StartAsync(upstreamProxy, CancellationToken.None);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, bridge.LocalNetwork.Port);
        await Socks5ConnectAsync(client.GetStream(), "127.0.0.1", echo.Port);
        var stream = client.GetStream();
        await stream.WriteAsync("pong"u8.ToArray());
        var buffer = new byte[4];
        var read = await stream.ReadAsync(buffer);
        Assert.Equal("pong", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public async Task ForwardsThroughShadowsocksUpstream2022()
    {
        using var echo = await StartEchoServerAsync();
        using var upstream = await StartShadowsocks2022ServerAsync(echo.Port, "AAAAAAAAAAAAAAAAAAAAAA==", "2022-blake3-aes-128-gcm");
        var upstreamProxy = new ResolvedProxy.Network(
            ProxyType.Shadowsocks,
            "127.0.0.1",
            upstream.Port,
            Method: "2022-blake3-aes-128-gcm",
            Password: "AAAAAAAAAAAAAAAAAAAAAA==");
        await using var bridge = await ProxyBridge.StartAsync(upstreamProxy, CancellationToken.None);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, bridge.LocalNetwork.Port);
        await Socks5ConnectAsync(client.GetStream(), "127.0.0.1", echo.Port);
        var stream = client.GetStream();
        await stream.WriteAsync("pong22"u8.ToArray());
        var buffer = new byte[6];
        var read = await stream.ReadAsync(buffer);
        Assert.Equal("pong22", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public void RequiresBridgeOnlyForAuthOrShadowsocks()
    {
        Assert.True(ProxyBridge.RequiresBridge(new ResolvedProxy.Network(ProxyType.Socks5, "h", 1, "u", "p")));
        Assert.True(ProxyBridge.RequiresBridge(new ResolvedProxy.Network(ProxyType.Shadowsocks, "h", 1, Password: "p", Method: "aes-128-gcm")));
        Assert.False(ProxyBridge.RequiresBridge(new ResolvedProxy.Network(ProxyType.Socks5, "h", 1)));
        Assert.False(ProxyBridge.RequiresBridge(new ResolvedProxy.Network(ProxyType.Http, "h", 1)));
    }

    private static async Task<Socks5TestServer> StartShadowsocks2022ServerAsync(int targetPort, string password, string method)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(() => ServeShadowsocks2022Async(listener, targetPort, password, method));
        return new Socks5TestServer(listener, port);
    }

    private static async Task ServeShadowsocks2022Async(TcpListener listener, int targetPort, string password, string method)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        using var cipher = Shadowsocks2022Cipher.Open(stream, password, method);
                        var (host, port) = await cipher.ReadRequestAsync(CancellationToken.None);
                        _ = host;
                        using var upstream = new TcpClient();
                        await upstream.ConnectAsync(IPAddress.Loopback, (ushort)(port == 0 ? targetPort : port));
                        var upstreamStream = upstream.GetStream();
                        await Relay2022Async(stream, upstreamStream, cipher);
                    }
                    catch (Exception)
                    {
                        // Test server tolerates client disconnects.
                    }
                }
            });
        }
    }

    private static async Task Relay2022Async(Stream clientStream, Stream upstreamStream, Shadowsocks2022Cipher cipher)
    {
        var echoToCipher = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await upstreamStream.ReadAsync(buffer);
                if (read <= 0)
                {
                    return;
                }

                cipher.WritePayload(buffer.AsMemory(0, read));
            }
        });
        var cipherToEcho = Task.Run(async () =>
        {
            while (true)
            {
                var data = await cipher.ReadPayloadAsync(CancellationToken.None);
                if (data.Length == 0)
                {
                    continue;
                }

                await upstreamStream.WriteAsync(data);
            }
        });
        await Task.WhenAny(echoToCipher, cipherToEcho);
    }

    private static async Task<Socks5TestServer> StartEchoServerAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(() => ServeEchoAsync(listener));
        return new Socks5TestServer(listener, ((IPEndPoint)listener.LocalEndpoint).Port);
    }

    private static async Task ServeEchoAsync(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[16 * 1024];
                    while (true)
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read <= 0)
                        {
                            return;
                        }

                        await stream.WriteAsync(buffer.AsMemory(0, read));
                    }
                }
            });
        }
    }

    private static async Task<Socks5TestServer> StartSocks5ServerAsync(int targetPort, string username, string password)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(() => ServeSocks5Async(listener, targetPort, username, password));
        return new Socks5TestServer(listener, port);
    }

    private static async Task ServeSocks5Async(TcpListener listener, int targetPort, string username, string password)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        var greeting = new byte[2];
                        await ReadExactlyAsync(stream, greeting);
                        var methods = new byte[greeting[1]];
                        await ReadExactlyAsync(stream, methods);
                        await stream.WriteAsync(new byte[] { 0x05, 0x02 });
                        await stream.FlushAsync();
                        var auth = new byte[2];
                        await ReadExactlyAsync(stream, auth);
                        var usernameLength = auth[1];
                        var authBody = new byte[1 + usernameLength + 1 + 255];
                        await ReadExactlyAsync(stream, authBody.AsMemory(0, usernameLength + 1));
                        var passwordLength = authBody[usernameLength];
                        await ReadExactlyAsync(stream, authBody.AsMemory(1 + usernameLength, passwordLength));
                        var suppliedUsername = Encoding.UTF8.GetString(authBody, 0, usernameLength);
                        var suppliedPassword = Encoding.UTF8.GetString(authBody, 1 + usernameLength, passwordLength);
                        if (suppliedUsername != username || suppliedPassword != password)
                        {
                            await stream.WriteAsync(new byte[] { 0x01, 0x01 });
                            return;
                        }

                        await stream.WriteAsync(new byte[] { 0x01, 0x00 });
                        var connectHeader = new byte[4];
                        await ReadExactlyAsync(stream, connectHeader);
                        var addressLength = connectHeader[3] switch
                        {
                            0x01 => 4,
                            0x04 => 16,
                            0x03 => (await ReadExactlyByteAsync(stream)) + 1,
                            _ => 0
                        };
                        var addressAndPort = new byte[addressLength + 2];
                        await ReadExactlyAsync(stream, addressAndPort);

                        using var upstream = new TcpClient();
                        await upstream.ConnectAsync(IPAddress.Loopback, targetPort);
                        await stream.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 });
                        var upstreamStream = upstream.GetStream();
                        await RelayAsync(stream, upstreamStream);
                    }
                    catch (Exception)
                    {
                        // Test server tolerates client disconnects.
                    }
                }
            });
        }
    }

    private static async Task<Socks5TestServer> StartShadowsocksServerAsync(int targetPort, string password, string method)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(() => ServeShadowsocksAsync(listener, targetPort, password, method));
        return new Socks5TestServer(listener, port);
    }

    private static async Task ServeShadowsocksAsync(TcpListener listener, int targetPort, string password, string method)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (SocketException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        using var cipher = ShadowsocksCipher.Open(stream, password, method);
                        var targetBytes = cipher.Read();
                        var port = (targetBytes[^2] << 8) | targetBytes[^1];
                        _ = targetPort;
                        using var upstream = new TcpClient();
                        await upstream.ConnectAsync(IPAddress.Loopback, (ushort)port);
                        var upstreamStream = upstream.GetStream();
                        await RelayAsync(stream, upstreamStream, cipher);
                    }
                    catch (Exception)
                    {
                        // Test server tolerates client disconnects.
                    }
                }
            });
        }
    }

    private static async Task RelayAsync(Stream left, Stream right)
    {
        var a = PumpAsync(left, right);
        var b = PumpAsync(right, left);
        await Task.WhenAny(a, b);
    }

    private static async Task PumpAsync(Stream source, Stream destination)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer);
            if (read <= 0)
            {
                return;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read));
        }
    }

    private static async Task RelayAsync(Stream left, Stream right, ShadowsocksCipher cipher)
    {
        var echoToCipher = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var read = await right.ReadAsync(buffer);
                if (read <= 0)
                {
                    return;
                }

                cipher.Write(buffer.AsMemory(0, read));
            }
        });
        var cipherToEcho = Task.Run(async () =>
        {
            while (true)
            {
                var data = cipher.Read();
                if (data.Length == 0)
                {
                    continue;
                }

                await right.WriteAsync(data);
            }
        });
        await Task.WhenAny(echoToCipher, cipherToEcho);
    }

    private static async Task Socks5ConnectAsync(Stream stream, string host, int port)
    {
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 });
        var methodReply = new byte[2];
        await ReadExactlyAsync(stream, methodReply);
        Assert.Equal(0x00, methodReply[1]);

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var connect = new byte[7 + hostBytes.Length];
        connect[0] = 0x05;
        connect[1] = 0x01;
        connect[2] = 0x00;
        connect[3] = 0x03;
        connect[4] = (byte)hostBytes.Length;
        hostBytes.CopyTo(connect, 5);
        connect[^2] = (byte)(port >> 8);
        connect[^1] = (byte)port;
        await stream.WriteAsync(connect);
        var reply = new byte[10];
        await ReadExactlyAsync(stream, reply);
        Assert.Equal(0x00, reply[1]);
    }

    private static async Task<int> ReadExactlyByteAsync(Stream stream)
    {
        var buffer = new byte[1];
        await ReadExactlyAsync(stream, buffer);
        return buffer[0];
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..]);
            if (read <= 0)
            {
                throw new EndOfStreamException("Test SOCKS5 stream ended unexpectedly.");
            }

            offset += read;
        }
    }

    private sealed class Socks5TestServer(TcpListener listener, int port) : IDisposable
    {
        public int Port { get; } = port;

        public void Dispose() => listener.Stop();
    }
}