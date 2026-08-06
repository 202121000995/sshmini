using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SSHMini.Core.Services;

/// <summary>
/// Implements the Shadowsocks 2022 (SIP022) AEAD TCP framing. Supports the blake3 AES-GCM and
/// ChaCha20-Poly1305 methods. The PSK from an ss:// link is the base64-decoded key.
/// </summary>
public sealed class Shadowsocks2022Cipher : IDisposable
{
    private const byte HeaderTypeClientStream = 0;
    private const byte HeaderTypeServerStream = 1;
    private const int MaxPayloadLength = 0xFFFF;

    private readonly NetworkStream _stream;
    private readonly byte[] _sessionKey;
    private readonly string _method;
    private readonly bool _isClient;
    private readonly byte[] _salt;
    private readonly ulong _timestamp;
    private readonly IShadowsocksAead _encryptor;
    private readonly IShadowsocksAead _decryptor;
    private ulong _writeCounter;
    private ulong _readCounter;
    private bool _requestSent;
    private bool _responseStarted;
    private bool _responseHandshakeWritten;
    private bool _disposed;

    private Shadowsocks2022Cipher(
        NetworkStream stream,
        byte[] psk,
        byte[] salt,
        string method,
        bool isClient,
        ulong timestamp)
    {
        _stream = stream;
        _salt = salt;
        _method = method;
        _isClient = isClient;
        _timestamp = timestamp;
        _sessionKey = DeriveSessionKey(psk, salt);
        _encryptor = CreateAead(_sessionKey, method);
        _decryptor = CreateAead(_sessionKey, method);
    }

    public static bool IsSupportedMethod(string method) =>
        method is "2022-blake3-aes-128-gcm" or "2022-blake3-aes-256-gcm" or "2022-blake3-chacha20-poly1305";

    public static int GetSaltLength(string method) => method == "2022-blake3-aes-128-gcm" ? 16 : 32;

    public static byte[] DecodePsk(string password, string method)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (!IsSupportedMethod(method))
        {
            throw new ArgumentException($"Unsupported Shadowsocks 2022 method: {method}.", nameof(method));
        }

        byte[] psk;
        try
        {
            psk = Convert.FromBase64String(password.Replace('-', '+').Replace('_', '/'));
        }
        catch (FormatException)
        {
            throw new ArgumentException("The Shadowsocks 2022 password must be a base64-encoded key.", nameof(password));
        }

        var expected = GetSaltLength(method);
        if (psk.Length != expected)
        {
            throw new ArgumentException($"The {method} key must be {expected} bytes after base64 decoding.", nameof(password));
        }

        return psk;
    }

    /// <summary>Used by the client to establish a tunnel toward a target address.</summary>
    public static Shadowsocks2022Cipher Connect(NetworkStream stream, string password, string method)
    {
        var psk = DecodePsk(password, method);
        var salt = RandomNumberGenerator.GetBytes(GetSaltLength(method));
        var cipher = new Shadowsocks2022Cipher(stream, psk, salt, method, isClient: true, (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        CryptographicOperations.ZeroMemory(psk);
        return cipher;
    }

    /// <summary>Used by the server to accept a tunnel.</summary>
    public static Shadowsocks2022Cipher Open(NetworkStream stream, string password, string method)
    {
        var psk = DecodePsk(password, method);
        var salt = new byte[GetSaltLength(method)];
        ReadExactly(stream, salt);
        var cipher = new Shadowsocks2022Cipher(stream, psk, salt, method, isClient: false, (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        CryptographicOperations.ZeroMemory(psk);
        return cipher;
    }

    /// <summary>Sends the request handshake (salt + fixed header + variable header) in one write.</summary>
    public void SendRequest(string host, int port)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isClient || _requestSent)
        {
            throw new InvalidOperationException("The request handshake can only be sent once by the client.");
        }

        var variableHeader = BuildVariableHeader(host, port);
        var fixedHeader = new byte[1 + 8 + 2];
        fixedHeader[0] = HeaderTypeClientStream;
        BinaryPrimitives.WriteUInt64BigEndian(fixedHeader.AsSpan(1), _timestamp);
        BinaryPrimitives.WriteUInt16BigEndian(fixedHeader.AsSpan(9), (ushort)variableHeader.Length);

        var encryptedFixed = _encryptor.Seal(Nonce(_writeCounter++), fixedHeader);
        var encryptedVariable = _encryptor.Seal(Nonce(_writeCounter++), variableHeader);

        var frame = new byte[_salt.Length + encryptedFixed.Length + encryptedVariable.Length];
        _salt.CopyTo(frame, 0);
        encryptedFixed.CopyTo(frame, _salt.Length);
        encryptedVariable.CopyTo(frame, _salt.Length + encryptedFixed.Length);
        _stream.Write(frame, 0, frame.Length);
        _stream.Flush();
        _requestSent = true;
    }

    /// <summary>Accepts a request on the server side and returns the target address.</summary>
    public async Task<(string Host, int Port)> ReadRequestAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isClient || _responseStarted)
        {
            throw new InvalidOperationException("The request can only be accepted once by the server.");
        }

        var fixedCiphertext = new byte[11 + 16];
        await ReadExactlyAsync(_stream, fixedCiphertext, cancellationToken).ConfigureAwait(false);
        var fixedHeader = _decryptor.Open(Nonce(_readCounter++), fixedCiphertext);
        if (fixedHeader.Length < 11
            || fixedHeader[0] != HeaderTypeClientStream
            || BinaryPrimitives.ReadUInt64BigEndian(fixedHeader.AsSpan(1)) > (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 30)
        {
            throw new CryptographicException("Invalid Shadowsocks 2022 request header.");
        }

        var variableLength = BinaryPrimitives.ReadUInt16BigEndian(fixedHeader.AsSpan(9));
        var variableCiphertext = new byte[variableLength + 16];
        await ReadExactlyAsync(_stream, variableCiphertext, cancellationToken).ConfigureAwait(false);
        var variableHeader = _decryptor.Open(Nonce(_readCounter++), variableCiphertext);
        var (host, port) = ParseTarget(variableHeader);
        _responseStarted = true;
        return (host, port);
    }

    /// <summary>Reads one payload chunk from the peer stream.</summary>
    public async Task<byte[]> ReadPayloadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isClient && !_requestSent)
        {
            throw new InvalidOperationException("The request handshake must be sent first.");
        }

        if (_isClient && !_responseStarted)
        {
            // Response stream: salt || fixed header (acts as first length chunk) || payload...
            var responseSalt = new byte[GetSaltLength(_method)];
            await ReadExactlyAsync(_stream, responseSalt, cancellationToken).ConfigureAwait(false);
            var fixedCiphertext = new byte[1 + 8 + GetSaltLength(_method) + 2 + 16];
            await ReadExactlyAsync(_stream, fixedCiphertext, cancellationToken).ConfigureAwait(false);
            var fixedHeader = _decryptor.Open(Nonce(_readCounter++), fixedCiphertext);
            if (fixedHeader.Length < 11
                || fixedHeader[0] != HeaderTypeServerStream
                || !fixedHeader.AsSpan(9, GetSaltLength(_method)).SequenceEqual(_salt))
            {
                throw new CryptographicException("Invalid Shadowsocks 2022 response header.");
            }

            var payloadLength = BinaryPrimitives.ReadUInt16BigEndian(fixedHeader.AsSpan(9 + GetSaltLength(_method)));
            _responseStarted = true;
            return await ReadPayloadChunkAsync(payloadLength, cancellationToken).ConfigureAwait(false);
        }

        var lengthCiphertext = new byte[2 + 16];
        await ReadExactlyAsync(_stream, lengthCiphertext, cancellationToken).ConfigureAwait(false);
        var lengthPlain = _decryptor.Open(Nonce(_readCounter++), lengthCiphertext);
        var length = BinaryPrimitives.ReadUInt16BigEndian(lengthPlain);
        return await ReadPayloadChunkAsync(length, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes one payload chunk to the peer stream.</summary>
    public void WritePayload(ReadOnlyMemory<byte> payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (payload.Length > MaxPayloadLength)
        {
            throw new ArgumentException("A Shadowsocks 2022 payload chunk cannot exceed 65535 bytes.", nameof(payload));
        }

        if (_isClient && !_requestSent)
        {
            throw new InvalidOperationException("The request handshake must be sent first.");
        }

        if (!_isClient && !_responseHandshakeWritten)
        {
            // Response stream: salt || fixed header (with length) || first payload in one write.
            var fixedHeader = new byte[1 + 8 + GetSaltLength(_method) + 2];
            fixedHeader[0] = HeaderTypeServerStream;
            BinaryPrimitives.WriteUInt64BigEndian(fixedHeader.AsSpan(1), _timestamp);
            _salt.CopyTo(fixedHeader, 9);
            BinaryPrimitives.WriteUInt16BigEndian(fixedHeader.AsSpan(9 + GetSaltLength(_method)), (ushort)payload.Length);
            var encryptedFixed = _encryptor.Seal(Nonce(_writeCounter++), fixedHeader);
            var encryptedPayload = _encryptor.Seal(Nonce(_writeCounter++), payload.Span);
            var frame = new byte[_salt.Length + encryptedFixed.Length + encryptedPayload.Length];
            _salt.CopyTo(frame, 0);
            encryptedFixed.CopyTo(frame, _salt.Length);
            encryptedPayload.CopyTo(frame, _salt.Length + encryptedFixed.Length);
            _stream.Write(frame, 0, frame.Length);
            _stream.Flush();
            _responseHandshakeWritten = true;
            return;
        }

        var lengthPlain = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(lengthPlain, (ushort)payload.Length);
        var encryptedLength = _encryptor.Seal(Nonce(_writeCounter++), lengthPlain);
        var encryptedPayloadChunk = _encryptor.Seal(Nonce(_writeCounter++), payload.Span);
        _stream.Write(encryptedLength, 0, encryptedLength.Length);
        _stream.Write(encryptedPayloadChunk, 0, encryptedPayloadChunk.Length);
        _stream.Flush();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _encryptor.Dispose();
        _decryptor.Dispose();
        CryptographicOperations.ZeroMemory(_sessionKey);
    }

    private async Task<byte[]> ReadPayloadChunkAsync(int payloadLength, CancellationToken cancellationToken)
    {
        if (payloadLength == 0)
        {
            return [];
        }

        var ciphertext = new byte[payloadLength + 16];
        await ReadExactlyAsync(_stream, ciphertext, cancellationToken).ConfigureAwait(false);
        return _decryptor.Open(Nonce(_readCounter++), ciphertext);
    }

    private static byte[] BuildVariableHeader(string host, int port)
    {
        var address = EncodeAddress(host);
        var padding = RandomNumberGenerator.GetBytes(16);
        var header = new byte[address.Length + 2 + 2 + padding.Length];
        address.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(address.Length), (ushort)port);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(address.Length + 2), (ushort)padding.Length);
        padding.CopyTo(header, address.Length + 4);
        return header;
    }

    private static byte[] EncodeAddress(string host)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            var bytes = address.GetAddressBytes();
            var result = new byte[1 + bytes.Length];
            result[0] = address.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4;
            bytes.CopyTo(result, 1);
            return result;
        }

        var hostBytes = Encoding.ASCII.GetBytes(host);
        var domain = new byte[1 + 1 + hostBytes.Length];
        domain[0] = 3;
        domain[1] = (byte)hostBytes.Length;
        hostBytes.CopyTo(domain, 2);
        return domain;
    }

    private static (string Host, int Port) ParseTarget(byte[] header)
    {
        if (header.Length < 4)
        {
            throw new CryptographicException("Invalid Shadowsocks 2022 target header.");
        }

        var offset = 0;
        var atyp = header[offset++];
        string host;
        switch (atyp)
        {
            case 1:
                host = new IPAddress(header.AsSpan(offset, 4)).ToString();
                offset += 4;
                break;
            case 4:
                host = new IPAddress(header.AsSpan(offset, 16)).ToString();
                offset += 16;
                break;
            case 3:
                var length = header[offset++];
                if (offset + length > header.Length)
                {
                    throw new CryptographicException("Invalid Shadowsocks 2022 domain header.");
                }

                host = Encoding.ASCII.GetString(header, offset, length);
                offset += length;
                break;
            default:
                throw new CryptographicException("Invalid Shadowsocks 2022 address type.");
        }

        if (offset + 2 > header.Length)
        {
            throw new CryptographicException("Invalid Shadowsocks 2022 port header.");
        }

        var port = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(offset));
        return (host, port);
    }

    private static byte[] DeriveSessionKey(byte[] psk, byte[] salt)
    {
        var material = new byte[psk.Length + salt.Length];
        psk.CopyTo(material, 0);
        salt.CopyTo(material, psk.Length);
        var hasher = Blake3.Hasher.NewDeriveKey("shadowsocks 2022 session subkey");
        hasher.Update(material);
        return hasher.Finalize().AsSpan().ToArray();
    }

    private static IShadowsocksAead CreateAead(byte[] sessionKey, string method) => method switch
    {
        "2022-blake3-aes-128-gcm" or "2022-blake3-aes-256-gcm" => new ShadowsocksAeadAesGcm(sessionKey),
        "2022-blake3-chacha20-poly1305" => new ShadowsocksAeadChaCha(sessionKey),
        _ => throw new ArgumentException($"Unsupported Shadowsocks 2022 method: {method}.", nameof(method))
    };

    private static byte[] Nonce(ulong counter)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce, counter);
        return nonce;
    }

    private interface IShadowsocksAead : IDisposable
    {
        byte[] Seal(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext);

        byte[] Open(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> sealedValue);
    }

    private sealed class ShadowsocksAeadAesGcm(byte[] key) : IShadowsocksAead
    {
        private readonly AesGcm _algorithm = new(key, 16);

        public byte[] Seal(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext)
        {
            var tag = new byte[16];
            var ciphertext = new byte[plaintext.Length];
            _algorithm.Encrypt(nonce, plaintext, ciphertext, tag);
            return Concat(ciphertext, tag);
        }

        public byte[] Open(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> sealedValue)
        {
            var ciphertext = sealedValue[..^16];
            var tag = sealedValue[^16..];
            var plaintext = new byte[ciphertext.Length];
            _algorithm.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }

        public void Dispose() => _algorithm.Dispose();
    }

    private sealed class ShadowsocksAeadChaCha(byte[] key) : IShadowsocksAead
    {
        private readonly ChaCha20Poly1305 _algorithm = new(key);

        public byte[] Seal(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext)
        {
            var tag = new byte[16];
            var ciphertext = new byte[plaintext.Length];
            _algorithm.Encrypt(nonce, plaintext, ciphertext, tag);
            return Concat(ciphertext, tag);
        }

        public byte[] Open(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> sealedValue)
        {
            var ciphertext = sealedValue[..^16];
            var tag = sealedValue[^16..];
            var plaintext = new byte[ciphertext.Length];
            _algorithm.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }

        public void Dispose() => _algorithm.Dispose();
    }

    private static byte[] Concat(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        var result = new byte[first.Length + second.Length];
        first.CopyTo(result);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read <= 0)
            {
                throw new EndOfStreamException("The Shadowsocks 2022 stream ended unexpectedly.");
            }

            offset += read;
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
                throw new EndOfStreamException("The Shadowsocks 2022 stream ended unexpectedly.");
            }

            offset += read;
        }
    }
}