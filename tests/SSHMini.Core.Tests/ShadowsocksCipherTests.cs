using System.Net;
using System.Net.Sockets;
using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ShadowsocksCipherTests
{
    [Theory]
    [InlineData("aes-128-gcm")]
    [InlineData("aes-256-gcm")]
    [InlineData("chacha20-ietf-poly1305")]
    public async Task RoundTripsBidirectionalData(string method)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            using var server = await listener.AcceptTcpClientAsync();
            var clientStream = client.GetStream();
            var serverStream = server.GetStream();

            using var serverCipher = ShadowsocksCipher.Create(serverStream, "secret", method);
            using var clientCipher = ShadowsocksCipher.Open(clientStream, "secret", method);

            serverCipher.Write("hello from server"u8.ToArray());
            var serverToClient = clientCipher.Read();
            Assert.Equal("hello from server", Encoding.UTF8.GetString(serverToClient));

            clientCipher.Write("reply from client"u8.ToArray());
            var clientToServer = serverCipher.Read();
            Assert.Equal("reply from client", Encoding.UTF8.GetString(clientToServer));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void RejectsUnsupportedMethod()
    {
        Assert.False(ShadowsocksCipher.IsSupportedMethod("rc4-md5"));
        Assert.Throws<ArgumentException>(() =>
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var server = listener.AcceptTcpClient();
            ShadowsocksCipher.Create(server.GetStream(), "secret", "rc4-md5");
        });
    }
}