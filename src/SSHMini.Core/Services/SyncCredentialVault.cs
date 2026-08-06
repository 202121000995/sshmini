using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Persists sync credentials in a locally encrypted vault without retaining a master password in memory.</summary>
public sealed class SyncCredentialVault
{
    private static readonly byte[] Magic = "SSHMICRD"u8.ToArray();
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string FileName = "sync-credentials.vault";
    private const byte CurrentVersion = 2;
    private const byte LegacyVersion = 1;
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;
    private const int KeyDerivationIterations = 600_000;
    private const int HeaderPrefixLength = 8 + 1 + SaltLength + NonceLength;
    private const int HeaderLength = HeaderPrefixLength + TagLength;
    private const int MaximumVaultBytes = 4 * 1024 * 1024;
    private const int MaximumCredentialCount = 1_000;
    private readonly string _vaultPath;

    public SyncCredentialVault(string configurationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationDirectory);
        _vaultPath = Path.Combine(Path.GetFullPath(configurationDirectory), FileName);
    }

    public bool Exists => File.Exists(_vaultPath);

    /// <summary>Loads cloned credential values, or reports a new empty vault when no vault file exists.</summary>
    public async Task<SyncCredentialVaultLoadResult> LoadAsync(string masterPassword, CancellationToken cancellationToken)
    {
        ValidateMasterPassword(masterPassword);

        if (!File.Exists(_vaultPath))
        {
            return new SyncCredentialVaultLoadResult(
                isNew: true,
                new Dictionary<string, SyncRemoteCredentials>(StringComparer.Ordinal),
                new Dictionary<string, ProxyCredentials>(StringComparer.Ordinal));
        }

        var encryptedPayload = await ReadVaultFileAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plaintext = Decrypt(encryptedPayload, masterPassword);
            try
            {
                VaultPayload payload;
                try
                {
                    payload = JsonSerializer.Deserialize<VaultPayload>(plaintext, SerializerOptions)
                        ?? throw new JsonException();
                }
                catch (JsonException)
                {
                    throw new SyncCredentialVaultException("The sync credential vault contents are invalid.");
                }

                ValidatePayload(payload);
                return new SyncCredentialVaultLoadResult(
                    isNew: false,
                    payload.Credentials.ToDictionary(
                        static pair => pair.Key,
                        static pair => pair.Value.ToPublicCredentials(),
                        StringComparer.Ordinal),
                    payload.Proxies?.ToDictionary(
                        static pair => pair.Key,
                        static pair => pair.Value.ToPublicCredentials(),
                        StringComparer.Ordinal) ?? new Dictionary<string, ProxyCredentials>(StringComparer.Ordinal));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encryptedPayload);
        }
    }

    /// <summary>Gets cloned credentials for one remote after authenticating the vault.</summary>
    public async Task<SyncRemoteCredentials?> GetAsync(
        string remoteId,
        string masterPassword,
        CancellationToken cancellationToken)
    {
        ValidateRemoteId(remoteId);
        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        return vault.CredentialsByRemoteId.TryGetValue(remoteId, out var credentials)
            ? credentials.Clone()
            : null;
    }

    /// <summary>Stores cloned credentials for one managed proxy.</summary>
    public async Task UpsertProxyAsync(
        string proxyId,
        ProxyCredentials credentials,
        string masterPassword,
        CancellationToken cancellationToken)
    {
        ValidateRemoteId(proxyId);
        ArgumentNullException.ThrowIfNull(credentials);
        ValidateMasterPassword(masterPassword);

        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        var proxies = CloneProxies(vault.ProxiesByProxyId);
        proxies[proxyId] = credentials.Clone();
        await SaveAsync(vault.CredentialsByRemoteId, proxies, masterPassword, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets cloned credentials for one managed proxy, or <see langword="null"/> when none are stored.</summary>
    public async Task<ProxyCredentials?> GetProxyAsync(
        string proxyId,
        string masterPassword,
        CancellationToken cancellationToken)
    {
        ValidateRemoteId(proxyId);
        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        return vault.ProxiesByProxyId.TryGetValue(proxyId, out var credentials)
            ? credentials.Clone()
            : null;
    }

    /// <summary>Removes one proxy's stored credentials.</summary>
    public async Task RemoveProxyAsync(string proxyId, string masterPassword, CancellationToken cancellationToken)
    {
        ValidateRemoteId(proxyId);
        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        if (!vault.ProxiesByProxyId.ContainsKey(proxyId))
        {
            return;
        }

        var proxies = CloneProxies(vault.ProxiesByProxyId);
        proxies.Remove(proxyId);
        await SaveAsync(vault.CredentialsByRemoteId, proxies, masterPassword, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates the vault when necessary and stores cloned credentials for one remote.</summary>
    public async Task UpsertAsync(
        string remoteId,
        SyncRemoteCredentials credentials,
        string masterPassword,
        CancellationToken cancellationToken)
    {
        ValidateRemoteId(remoteId);
        ArgumentNullException.ThrowIfNull(credentials);
        ValidateMasterPassword(masterPassword);

        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        var credentialsByRemoteId = CloneCredentials(vault.CredentialsByRemoteId);
        credentialsByRemoteId[remoteId] = credentials.Clone();
        await SaveAsync(credentialsByRemoteId, vault.ProxiesByProxyId, masterPassword, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes one remote's credentials and returns whether that remote was present.</summary>
    public async Task<bool> RemoveAsync(string remoteId, string masterPassword, CancellationToken cancellationToken)
    {
        ValidateRemoteId(remoteId);
        var vault = await LoadAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        if (!vault.CredentialsByRemoteId.ContainsKey(remoteId))
        {
            return false;
        }

        var credentialsByRemoteId = CloneCredentials(vault.CredentialsByRemoteId);
        credentialsByRemoteId.Remove(remoteId);
        await SaveAsync(credentialsByRemoteId, vault.ProxiesByProxyId, masterPassword, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task SaveAsync(
        IReadOnlyDictionary<string, SyncRemoteCredentials> credentialsByRemoteId,
        IReadOnlyDictionary<string, ProxyCredentials> proxiesByProxyId,
        string masterPassword,
        CancellationToken cancellationToken)
    {
        var payload = new VaultPayload
        {
            Version = CurrentVersion,
            Credentials = credentialsByRemoteId.ToDictionary(
                static pair => pair.Key,
                static pair => VaultCredentials.FromPublicCredentials(pair.Value),
                StringComparer.Ordinal),
            Proxies = proxiesByProxyId.ToDictionary(
                static pair => pair.Key,
                static pair => VaultProxyCredentials.FromPublicCredentials(pair.Value),
                StringComparer.Ordinal)
        };
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(payload, SerializerOptions);
        byte[]? encryptedPayload = null;
        try
        {
            encryptedPayload = Encrypt(plaintext, masterPassword);
            await WriteVaultFileAsync(encryptedPayload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (encryptedPayload is not null)
            {
                CryptographicOperations.ZeroMemory(encryptedPayload);
            }
        }
    }

    private async Task<byte[]> ReadVaultFileAsync(CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(_vaultPath);
        if (fileInfo.Length > MaximumVaultBytes)
        {
            throw new SyncCredentialVaultException("The sync credential vault is too large.");
        }

        return await File.ReadAllBytesAsync(_vaultPath, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteVaultFileAsync(byte[] encryptedPayload, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_vaultPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = _vaultPath + ".tmp";

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16 * 1024,
                FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await stream.WriteAsync(encryptedPayload, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _vaultPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static byte[] Encrypt(byte[] plaintext, string masterPassword)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var key = Rfc2898DeriveBytes.Pbkdf2(masterPassword, salt, KeyDerivationIterations, HashAlgorithmName.SHA256, KeyLength);
        try
        {
            var encryptedPayload = new byte[HeaderLength + plaintext.Length];
            Magic.CopyTo(encryptedPayload, 0);
            encryptedPayload[Magic.Length] = CurrentVersion;
            salt.CopyTo(encryptedPayload, Magic.Length + 1);
            nonce.CopyTo(encryptedPayload, Magic.Length + 1 + SaltLength);

            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(
                nonce,
                plaintext,
                encryptedPayload.AsSpan(HeaderLength),
                encryptedPayload.AsSpan(HeaderPrefixLength, TagLength),
                encryptedPayload.AsSpan(0, HeaderPrefixLength));
            return encryptedPayload;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
        }
    }

    private static byte[] Decrypt(byte[] encryptedPayload, string masterPassword)
    {
        ValidateHeader(encryptedPayload);

        var salt = encryptedPayload.AsSpan(Magic.Length + 1, SaltLength);
        var nonce = encryptedPayload.AsSpan(Magic.Length + 1 + SaltLength, NonceLength);
        var authenticationTag = encryptedPayload.AsSpan(HeaderPrefixLength, TagLength);
        var ciphertext = encryptedPayload.AsSpan(HeaderLength);
        var plaintext = new byte[ciphertext.Length];
        var key = Rfc2898DeriveBytes.Pbkdf2(masterPassword, salt, KeyDerivationIterations, HashAlgorithmName.SHA256, KeyLength);
        try
        {
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Decrypt(nonce, ciphertext, authenticationTag, plaintext, encryptedPayload.AsSpan(0, HeaderPrefixLength));
            }
            catch (CryptographicException)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                throw new SyncCredentialVaultException("The sync credential vault could not be authenticated.");
            }

            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void ValidateHeader(byte[] encryptedPayload)
    {
        if (encryptedPayload.Length <= HeaderLength
            || !encryptedPayload.AsSpan(0, Magic.Length).SequenceEqual(Magic)
            || encryptedPayload[Magic.Length] is not (CurrentVersion or LegacyVersion))
        {
            throw new SyncCredentialVaultException("The sync credential vault format is invalid.");
        }
    }

    private static void ValidatePayload(VaultPayload payload)
    {
        if (payload.Version is not (CurrentVersion or LegacyVersion)
            || payload.Credentials is null
            || payload.Credentials.Count > MaximumCredentialCount
            || payload.Credentials.Any(static pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
            || (payload.Proxies is not null && payload.Proxies.Any(static pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)))
        {
            throw new SyncCredentialVaultException("The sync credential vault contents are invalid.");
        }
    }

    private static Dictionary<string, SyncRemoteCredentials> CloneCredentials(
        IReadOnlyDictionary<string, SyncRemoteCredentials> credentialsByRemoteId) =>
        credentialsByRemoteId.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value.Clone(),
            StringComparer.Ordinal);

    private static Dictionary<string, ProxyCredentials> CloneProxies(
        IReadOnlyDictionary<string, ProxyCredentials> proxiesByProxyId) =>
        proxiesByProxyId.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value.Clone(),
            StringComparer.Ordinal);

    private static void ValidateMasterPassword(string masterPassword)
    {
        if (string.IsNullOrWhiteSpace(masterPassword))
        {
            throw new ArgumentException("A vault master password is required.", nameof(masterPassword));
        }
    }

    private static void ValidateRemoteId(string remoteId)
    {
        if (string.IsNullOrWhiteSpace(remoteId))
        {
            throw new ArgumentException("A sync remote ID is required.", nameof(remoteId));
        }
    }

    private sealed class VaultPayload
    {
        [JsonRequired]
        public int Version { get; set; }

        [JsonRequired]
        public Dictionary<string, VaultCredentials> Credentials { get; set; } = new(StringComparer.Ordinal);

        public Dictionary<string, VaultProxyCredentials>? Proxies { get; set; }
    }

    private sealed class VaultCredentials
    {
        public string? WebDavUsername { get; set; }

        public string? WebDavPassword { get; set; }

        public string? S3AccessKeyId { get; set; }

        public string? S3SecretAccessKey { get; set; }

        public string? S3SessionToken { get; set; }

        public string? ArchivePassword { get; set; }

        public static VaultCredentials FromPublicCredentials(SyncRemoteCredentials credentials) => new()
        {
            WebDavUsername = credentials.WebDavUsername,
            WebDavPassword = credentials.WebDavPassword,
            S3AccessKeyId = credentials.S3AccessKeyId,
            S3SecretAccessKey = credentials.S3SecretAccessKey,
            S3SessionToken = credentials.S3SessionToken,
            ArchivePassword = credentials.ArchivePassword
        };

        public SyncRemoteCredentials ToPublicCredentials() => new()
        {
            WebDavUsername = WebDavUsername,
            WebDavPassword = WebDavPassword,
            S3AccessKeyId = S3AccessKeyId,
            S3SecretAccessKey = S3SecretAccessKey,
            S3SessionToken = S3SessionToken,
            ArchivePassword = ArchivePassword
        };
    }

    private sealed class VaultProxyCredentials
    {
        public string? Username { get; set; }

        public string? Password { get; set; }

        public string? Method { get; set; }

        public static VaultProxyCredentials FromPublicCredentials(ProxyCredentials credentials) => new()
        {
            Username = credentials.Username,
            Password = credentials.Password,
            Method = credentials.Method
        };

        public ProxyCredentials ToPublicCredentials() => new()
        {
            Username = Username,
            Password = Password,
            Method = Method
        };
    }
}

/// <summary>Credential values obtained from a successful vault load.</summary>
public sealed class SyncCredentialVaultLoadResult
{
    internal SyncCredentialVaultLoadResult(
        bool isNew,
        IReadOnlyDictionary<string, SyncRemoteCredentials> credentialsByRemoteId,
        IReadOnlyDictionary<string, ProxyCredentials> proxiesByProxyId)
    {
        IsNew = isNew;
        CredentialsByRemoteId = new ReadOnlyDictionary<string, SyncRemoteCredentials>(
            credentialsByRemoteId.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.Clone(),
                StringComparer.Ordinal));
        ProxiesByProxyId = new ReadOnlyDictionary<string, ProxyCredentials>(
            proxiesByProxyId.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.Clone(),
                StringComparer.Ordinal));
    }

    /// <summary>True when no vault file exists yet.</summary>
    public bool IsNew { get; }

    /// <summary>Cloned credential values keyed by <see cref="SyncRemoteConnection.Id"/>.</summary>
    public IReadOnlyDictionary<string, SyncRemoteCredentials> CredentialsByRemoteId { get; }

    /// <summary>Cloned proxy credential values keyed by <see cref="ProxyDefinition.Id"/>.</summary>
    public IReadOnlyDictionary<string, ProxyCredentials> ProxiesByProxyId { get; }
}
