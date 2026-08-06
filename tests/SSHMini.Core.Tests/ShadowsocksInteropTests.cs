using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ShadowsocksInteropTests
{
    [Theory]
    [InlineData("aes-128-gcm", 16)]
    [InlineData("aes-256-gcm", 32)]
    [InlineData("chacha20-ietf-poly1305", 32)]
    public async Task Sip004_ClientUsesMethodSpecificSaltLength(string method, int saltLength)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var server = await listener.AcceptTcpClientAsync();
            using var cipher = ShadowsocksCipher.Create(client.GetStream(), "secret", method);
            client.Close();

            var salt = await ReadBytesAsync(server.GetStream(), saltLength);
            Assert.Equal(saltLength, salt.Length);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Sip004_ClientUsesAnIndependentResponseSaltAndSubkey()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var server = await listener.AcceptTcpClientAsync();
            var clientStream = client.GetStream();
            var serverStream = server.GetStream();
            using var cipher = ShadowsocksCipher.Create(clientStream, "secret", "aes-128-gcm");

            var requestSalt = new byte[16];
            await ReadExactlyAsync(serverStream, requestSalt);
            var masterKey = MD5.HashData("secret"u8.ToArray());
            var requestKey = DeriveSip004Key(masterKey, requestSalt);
            var requestCounter = 0UL;

            cipher.Write("client payload"u8.ToArray());
            var (firstRequest, nextRequestCounter) = await ReadSip004ChunkAsync(serverStream, requestKey, requestCounter);
            Assert.Equal("client payload", Encoding.UTF8.GetString(firstRequest));

            var responseSalt = Enumerable.Range(0, 16).Select(static value => (byte)(value + 32)).ToArray();
            var responseKey = DeriveSip004Key(masterKey, responseSalt);
            var responseCounter = 0UL;
            await serverStream.WriteAsync(responseSalt);
            responseCounter = await WriteSip004ChunkAsync(serverStream, responseKey, responseCounter, "server payload"u8.ToArray());
            Assert.Equal(2UL, responseCounter);

            var firstResponse = await cipher.ReadAsync(CancellationToken.None);
            Assert.Equal("server payload", Encoding.UTF8.GetString(firstResponse));

            cipher.Write("second client payload"u8.ToArray());
            var (secondRequest, finalRequestCounter) = await ReadSip004ChunkAsync(serverStream, requestKey, nextRequestCounter);
            Assert.Equal("second client payload", Encoding.UTF8.GetString(secondRequest));
            Assert.Equal(4UL, finalRequestCounter);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Sip022_ClientUsesAnIndependentResponseSaltAndSubkey()
    {
        const string method = "2022-blake3-aes-128-gcm";
        var password = "AAAAAAAAAAAAAAAAAAAAAA==";
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var server = await listener.AcceptTcpClientAsync();
            var clientStream = client.GetStream();
            var serverStream = server.GetStream();
            using var cipher = Shadowsocks2022Cipher.Connect(clientStream, password, method);
            cipher.SendRequest("127.0.0.1", 443);

            var psk = Convert.FromBase64String(password);
            var requestSalt = new byte[16];
            await ReadExactlyAsync(serverStream, requestSalt);
            var requestKey = DeriveSip022Key(psk, requestSalt, 16);
            var requestCounter = 0UL;
            var fixedHeader = Open(requestKey, requestCounter++, await ReadBytesAsync(serverStream, 27));
            var variableLength = BinaryPrimitives.ReadUInt16BigEndian(fixedHeader.AsSpan(9));
            _ = Open(requestKey, requestCounter++, await ReadBytesAsync(serverStream, variableLength + 16));

            var responseSalt = Enumerable.Range(0, 16).Select(static value => (byte)(value + 64)).ToArray();
            var responseKey = DeriveSip022Key(psk, responseSalt, 16);
            var responseHeader = new byte[27];
            responseHeader[0] = 1;
            BinaryPrimitives.WriteUInt64BigEndian(responseHeader.AsSpan(1), (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            requestSalt.CopyTo(responseHeader, 9);
            BinaryPrimitives.WriteUInt16BigEndian(responseHeader.AsSpan(25), (ushort)"server payload"u8.Length);
            var responseCounter = 0UL;
            var encryptedHeader = Seal(responseKey, responseCounter++, responseHeader);
            var encryptedPayload = Seal(responseKey, responseCounter++, "server payload"u8);
            await serverStream.WriteAsync(responseSalt);
            await serverStream.WriteAsync(encryptedHeader);
            await serverStream.WriteAsync(encryptedPayload);

            var response = await cipher.ReadPayloadAsync(CancellationToken.None);
            Assert.Equal("server payload", Encoding.UTF8.GetString(response));

            cipher.WritePayload("second client payload"u8.ToArray());
            var encryptedLength = await ReadBytesAsync(serverStream, 18);
            var length = BinaryPrimitives.ReadUInt16BigEndian(Open(requestKey, requestCounter++, encryptedLength));
            var requestPayload = Open(requestKey, requestCounter++, await ReadBytesAsync(serverStream, length + 16));
            Assert.Equal("second client payload", Encoding.UTF8.GetString(requestPayload));
            Assert.Equal(4UL, requestCounter);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static byte[] DeriveSip004Key(byte[] masterKey, byte[] salt) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA1, masterKey, 16, salt, "ss-subkey"u8.ToArray());

    private static byte[] DeriveSip022Key(byte[] psk, byte[] salt, int keyLength)
    {
        var material = new byte[psk.Length + salt.Length];
        psk.CopyTo(material, 0);
        salt.CopyTo(material, psk.Length);
        var hasher = Blake3.Hasher.NewDeriveKey("shadowsocks 2022 session subkey");
        hasher.Update(material);
        return hasher.Finalize().AsSpan()[..keyLength].ToArray();
    }

    private static async Task<(byte[] Payload, ulong NextCounter)> ReadSip004ChunkAsync(Stream stream, byte[] key, ulong counter)
    {
        var encryptedLength = await ReadBytesAsync(stream, 18);
        var length = BinaryPrimitives.ReadUInt16BigEndian(Open(key, counter++, encryptedLength));
        var payload = Open(key, counter++, await ReadBytesAsync(stream, length + 16));
        return (payload, counter);
    }

    private static async Task<ulong> WriteSip004ChunkAsync(Stream stream, byte[] key, ulong counter, byte[] payload)
    {
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)payload.Length);
        await stream.WriteAsync(Seal(key, counter++, length));
        await stream.WriteAsync(Seal(key, counter++, payload));
        return counter;
    }

    private static byte[] Seal(byte[] key, ulong counter, ReadOnlySpan<byte> plaintext)
    {
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(Nonce(counter), plaintext, ciphertext, tag);
        var result = new byte[ciphertext.Length + tag.Length];
        ciphertext.CopyTo(result, 0);
        tag.CopyTo(result, ciphertext.Length);
        return result;
    }

    private static byte[] Open(byte[] key, ulong counter, byte[] sealedValue)
    {
        var plaintext = new byte[sealedValue.Length - 16];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(Nonce(counter), sealedValue[..^16], sealedValue[^16..], plaintext);
        return plaintext;
    }

    private static byte[] Nonce(ulong counter)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce, counter);
        return nonce;
    }

    private static async Task<byte[]> ReadBytesAsync(Stream stream, int length)
    {
        var value = new byte[length];
        await ReadExactlyAsync(stream, value);
        return value;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> value)
    {
        var offset = 0;
        while (offset < value.Length)
        {
            var read = await stream.ReadAsync(value[offset..]);
            if (read <= 0)
            {
                throw new EndOfStreamException("The test stream ended unexpectedly.");
            }

            offset += read;
        }
    }
}
