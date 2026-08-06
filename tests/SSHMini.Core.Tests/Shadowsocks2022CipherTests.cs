using System.Net;
using System.Net.Sockets;
using System.Text;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class Shadowsocks2022CipherTests
{
    [Theory]
    [InlineData("2022-blake3-aes-128-gcm", "AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("2022-blake3-aes-256-gcm", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("2022-blake3-chacha20-poly1305", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public async Task RoundTripsRequestAndResponse(string method, string password)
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

            using var clientCipher = Shadowsocks2022Cipher.Connect(clientStream, password, method);
            clientCipher.SendRequest("127.0.0.1", 443);
            using var serverCipher = Shadowsocks2022Cipher.Open(serverStream, password, method);

            var (host, targetPort) = await serverCipher.ReadRequestAsync(CancellationToken.None);
            Assert.Equal("127.0.0.1", host);
            Assert.Equal(443, targetPort);

            serverCipher.WritePayload("hello from server"u8.ToArray());
            var serverToClient = await clientCipher.ReadPayloadAsync(CancellationToken.None);
            Assert.Equal("hello from server", Encoding.UTF8.GetString(serverToClient));

            clientCipher.WritePayload("reply from client"u8.ToArray());
            var clientToServer = await serverCipher.ReadPayloadAsync(CancellationToken.None);
            Assert.Equal("reply from client", Encoding.UTF8.GetString(clientToServer));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void DecodePsk_RejectsWrongKeyLength()
    {
        Assert.Throws<ArgumentException>(() =>
            Shadowsocks2022Cipher.DecodePsk("AAAA", "2022-blake3-aes-256-gcm"));
    }
}