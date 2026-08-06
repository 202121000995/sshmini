using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace SSHMini.Core.Services;

/// <summary>
/// Implements the Shadowsocks AEAD (SIP004) TCP stream framing used to tunnel a SOCKS5 handshake
/// toward a Shadowsocks server. Supported methods: aes-128-gcm, aes-256-gcm, chacha20-ietf-poly1305.
/// </summary>
public sealed class ShadowsocksCipher : IDisposable
{
    private const int SaltLength = 16;
    private const int ChunkLengthSize = 2;
    private const int TagLength = 16;

    private readonly ShadowsocksAead _encryptor;
    private readonly ShadowsocksAead _decryptor;
    private readonly NetworkStream _stream;
    private bool _disposed;

    private ShadowsocksCipher(NetworkStream stream, byte[] sessionKey, string method)
    {
        _stream = stream;
        _encryptor = new ShadowsocksAead(sessionKey, method);
        _decryptor = new ShadowsocksAead(sessionKey, method);
    }

    public static bool IsSupportedMethod(string method) =>
        method is "aes-128-gcm" or "aes-256-gcm" or "chacha20-ietf-poly1305";

    /// <summary>Creates a cipher that encrypts outbound writes and decrypts inbound reads.</summary>
    public static ShadowsocksCipher Create(NetworkStream stream, string password, string method)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (!IsSupportedMethod(method))
        {
            throw new ArgumentException($"Unsupported Shadowsocks method: {method}.", nameof(method));
        }

        var key = DeriveMasterKey(password, method);
        try
        {
            var salt = RandomNumberGenerator.GetBytes(SaltLength);
            var sessionKey = DeriveSessionKey(key, salt);
            stream.Write(salt, 0, salt.Length);
            stream.Flush();
            return new ShadowsocksCipher(stream, sessionKey, method);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Reads the peer salt and derives the session key for an inbound stream.</summary>
    public static ShadowsocksCipher Open(NetworkStream stream, string password, string method)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (!IsSupportedMethod(method))
        {
            throw new ArgumentException($"Unsupported Shadowsocks method: {method}.", nameof(method));
        }

        var key = DeriveMasterKey(password, method);
        try
        {
            var salt = new byte[SaltLength];
            ReadExactly(stream, salt);
            var sessionKey = DeriveSessionKey(key, salt);
            return new ShadowsocksCipher(stream, sessionKey, method);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public void Write(ReadOnlyMemory<byte> plaintext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var encryptedLength = _encryptor.Seal(plaintext.Length);
        var encryptedPayload = _encryptor.Seal(plaintext.Span);
        _stream.Write(encryptedLength, 0, encryptedLength.Length);
        _stream.Write(encryptedPayload, 0, encryptedPayload.Length);
        _stream.Flush();
    }

    public byte[] Read()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    public async Task<byte[]> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var encryptedLength = new byte[ChunkLengthSize + TagLength];
        await ReadExactlyAsync(_stream, encryptedLength, cancellationToken).ConfigureAwait(false);
        var lengthPlain = _decryptor.Open(encryptedLength);
        var payloadLength = BinaryPrimitives.ReadUInt16BigEndian(lengthPlain);
        CryptographicOperations.ZeroMemory(lengthPlain);

        if (payloadLength == 0)
        {
            return [];
        }

        var encryptedPayload = new byte[payloadLength + TagLength];
        await ReadExactlyAsync(_stream, encryptedPayload, cancellationToken).ConfigureAwait(false);
        return _decryptor.Open(encryptedPayload);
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
    }

    private static byte[] DeriveSessionKey(byte[] key, byte[] salt) =>
        HKDF.DeriveKey(
            HashAlgorithmName.SHA1,
            key,
            outputLength: 32,
            salt: salt,
            info: "ss-subkey"u8.ToArray());

    private static byte[] DeriveMasterKey(string password, string method)
    {
        var keyLength = method == "aes-128-gcm" ? 16 : 32;
        var passwordBytes = System.Text.Encoding.UTF8.GetBytes(password);
        try
        {
            var key = new byte[keyLength];
            var offset = 0;
            byte[]? previous = null;
            using var md5 = MD5.Create();
            while (offset < keyLength)
            {
                var block = new byte[(previous?.Length ?? 0) + passwordBytes.Length];
                previous?.CopyTo(block, 0);
                passwordBytes.CopyTo(block, previous?.Length ?? 0);
                var digest = md5.ComputeHash(block);
                var copy = Math.Min(digest.Length, keyLength - offset);
                Array.Copy(digest, 0, key, offset, copy);
                offset += copy;
                previous = digest;
            }

            return key;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read <= 0)
            {
                throw new EndOfStreamException("The Shadowsocks stream ended unexpectedly.");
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
                throw new EndOfStreamException("The Shadowsocks stream ended unexpectedly.");
            }

            offset += read;
        }
    }

    private sealed class ShadowsocksAead : IDisposable
    {
        private readonly byte[] _key;
        private readonly string _method;
        private ulong _counter;

        public ShadowsocksAead(byte[] sessionKey, string method)
        {
            _key = sessionKey.ToArray();
            _method = method;
        }

        public byte[] Seal(int length)
        {
            var plaintext = new byte[ChunkLengthSize];
            BinaryPrimitives.WriteUInt16BigEndian(plaintext, (ushort)length);
            return Seal(plaintext);
        }

        public byte[] Seal(ReadOnlySpan<byte> plaintext)
        {
            var nonce = NextNonce();
            var tag = new byte[TagLength];
            var ciphertext = new byte[plaintext.Length];
            using var algorithm = CreateAlgorithm();
            algorithm.Encrypt(nonce, plaintext, ciphertext, tag);
            var result = new byte[ciphertext.Length + tag.Length];
            ciphertext.CopyTo(result, 0);
            tag.CopyTo(result, ciphertext.Length);
            return result;
        }

        public byte[] Open(ReadOnlySpan<byte> sealedValue)
        {
            if (sealedValue.Length < TagLength)
            {
                throw new CryptographicException("Shadowsocks ciphertext chunk is too short.");
            }

            var nonce = NextNonce();
            var ciphertext = sealedValue[..^TagLength];
            var tag = sealedValue[^TagLength..];
            var plaintext = new byte[ciphertext.Length];
            using var algorithm = CreateAlgorithm();
            algorithm.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }

        public void Dispose() => CryptographicOperations.ZeroMemory(_key);

        private byte[] NextNonce()
        {
            var nonce = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), _counter++);
            return nonce;
        }

        private IShadowsocksAead CreateAlgorithm() => _method == "chacha20-ietf-poly1305"
            ? new ChaCha20Wrapped(_key)
            : new AesGcmWrapped(_key);
    }

    private interface IShadowsocksAead : IDisposable
    {
        void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag);

        void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext);
    }

    private sealed class AesGcmWrapped(byte[] key) : IShadowsocksAead
    {
        private readonly AesGcm _algorithm = new(key, TagLength);

        public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag) =>
            _algorithm.Encrypt(nonce, plaintext, ciphertext, tag);

        public void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext) =>
            _algorithm.Decrypt(nonce, ciphertext, tag, plaintext);

        public void Dispose() => _algorithm.Dispose();
    }

    private sealed class ChaCha20Wrapped(byte[] key) : IShadowsocksAead
    {
        private readonly ChaCha20Poly1305 _algorithm = new(key);

        public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag) =>
            _algorithm.Encrypt(nonce, plaintext, ciphertext, tag);

        public void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext) =>
            _algorithm.Decrypt(nonce, ciphertext, tag, plaintext);

        public void Dispose() => _algorithm.Dispose();
    }
}