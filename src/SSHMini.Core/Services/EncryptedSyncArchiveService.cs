using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Creates and opens versioned ZIP archives protected with PBKDF2-derived AES-256-GCM keys.</summary>
public sealed class EncryptedSyncArchiveService
{
    private static readonly byte[] Magic = "SSHMISYN"u8.ToArray();
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private const byte CurrentVersion = 1;
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;
    private const int KeyDerivationIterations = 600_000;
    private const int HeaderPrefixLength = 8 + 1 + SaltLength + NonceLength;
    private const int HeaderLength = HeaderPrefixLength + TagLength;
    private const int MaximumManifestBytes = 1 * 1024 * 1024;
    private const int MaximumKeyFileBytes = 10 * 1024 * 1024;
    private const int MaximumKeyFileCount = 1_000;

    /// <summary>Creates one encrypted payload. The password is never recorded in the result.</summary>
    public byte[] CreateArchive(SyncArchiveSnapshot snapshot, string password)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidatePassword(password);
        ValidateSnapshot(snapshot);

        var zipPayload = CreateZipPayload(snapshot);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, KeyDerivationIterations, HashAlgorithmName.SHA256, KeyLength);
        try
        {
            var encryptedPayload = new byte[HeaderLength + zipPayload.Length];
            Magic.CopyTo(encryptedPayload, 0);
            encryptedPayload[Magic.Length] = CurrentVersion;
            salt.CopyTo(encryptedPayload, Magic.Length + 1);
            nonce.CopyTo(encryptedPayload, Magic.Length + 1 + SaltLength);

            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(
                nonce,
                zipPayload,
                encryptedPayload.AsSpan(HeaderLength),
                encryptedPayload.AsSpan(HeaderPrefixLength, TagLength),
                encryptedPayload.AsSpan(0, HeaderPrefixLength));
            return encryptedPayload;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(zipPayload);
        }
    }

    /// <summary>Authenticates and opens one encrypted archive. No snapshot is returned until all content validates.</summary>
    public SyncArchiveSnapshot ReadArchive(byte[] encryptedPayload, string password)
    {
        ArgumentNullException.ThrowIfNull(encryptedPayload);
        ValidatePassword(password);
        ValidateHeader(encryptedPayload);

        var salt = encryptedPayload.AsSpan(Magic.Length + 1, SaltLength);
        var nonce = encryptedPayload.AsSpan(Magic.Length + 1 + SaltLength, NonceLength);
        var authenticationTag = encryptedPayload.AsSpan(HeaderPrefixLength, TagLength);
        var ciphertext = encryptedPayload.AsSpan(HeaderLength);
        var zipPayload = new byte[ciphertext.Length];
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, KeyDerivationIterations, HashAlgorithmName.SHA256, KeyLength);
        try
        {
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Decrypt(nonce, ciphertext, authenticationTag, zipPayload, encryptedPayload.AsSpan(0, HeaderPrefixLength));
            }
            catch (CryptographicException)
            {
                throw new SyncArchiveException("The sync archive could not be authenticated.");
            }

            return ReadZipPayload(zipPayload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(zipPayload);
        }
    }

    private static byte[] CreateZipPayload(SyncArchiveSnapshot snapshot)
    {
        var keyEntries = snapshot.KeyFiles.Keys
            .OrderBy(static keyFileId => keyFileId, StringComparer.Ordinal)
            .Select(static (keyFileId, index) => new KeyEntry(keyFileId, $"keys/{index:D4}.key"))
            .ToList();
        var manifest = new ArchiveManifest
        {
            Servers = snapshot.Servers,
            Groups = snapshot.Groups,
            GlobalQuickCommands = snapshot.GlobalQuickCommands,
            Proxies = snapshot.Proxies,
            PrivateKeyIdentities = snapshot.PrivateKeyIdentities,
            KeyEntries = keyEntries.ToDictionary(static entry => entry.KeyFileId, static entry => entry.EntryName, StringComparer.Ordinal)
        };

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, SerializerOptions));
            foreach (var keyEntry in keyEntries)
            {
                WriteEntry(archive, keyEntry.EntryName, snapshot.KeyFiles[keyEntry.KeyFileId]);
            }
        }

        return output.ToArray();
    }

    private static SyncArchiveSnapshot ReadZipPayload(byte[] zipPayload)
    {
        try
        {
            using var input = new MemoryStream(zipPayload, writable: false);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: false);
            var manifestEntries = archive.Entries.Where(static entry => entry.FullName == "manifest.json").ToList();
            if (manifestEntries.Count != 1)
            {
                throw new SyncArchiveException("The decrypted sync archive is invalid.");
            }

            var manifestBytes = ReadEntry(manifestEntries[0], MaximumManifestBytes, requireContent: true);
            ArchiveManifest manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ArchiveManifest>(manifestBytes, SerializerOptions)
                    ?? throw new JsonException();
            }
            catch (JsonException)
            {
                throw new SyncArchiveException("The decrypted sync archive is invalid.");
            }

            ValidateManifest(manifest);
            var expectedEntryNames = manifest.KeyEntries.Values.Append("manifest.json").ToHashSet(StringComparer.Ordinal);
            if (archive.Entries.Count != expectedEntryNames.Count
                || archive.Entries.Any(entry => !expectedEntryNames.Contains(entry.FullName)))
            {
                throw new SyncArchiveException("The decrypted sync archive is invalid.");
            }

            var keyFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var pair in manifest.KeyEntries)
            {
                var keyEntry = archive.GetEntry(pair.Value);
                if (keyEntry is null)
                {
                    throw new SyncArchiveException("The decrypted sync archive is invalid.");
                }

                keyFiles.Add(pair.Key, ReadEntry(keyEntry, MaximumKeyFileBytes, requireContent: true));
            }

            var snapshot = new SyncArchiveSnapshot
            {
                Servers = manifest.Servers,
                Groups = manifest.Groups,
                GlobalQuickCommands = manifest.GlobalQuickCommands,
                Proxies = manifest.Proxies,
                PrivateKeyIdentities = manifest.PrivateKeyIdentities,
                KeyFiles = keyFiles
            };
            ValidateSnapshot(snapshot);
            return snapshot;
        }
        catch (SyncArchiveException)
        {
            throw;
        }
        catch (InvalidDataException)
        {
            throw new SyncArchiveException("The decrypted sync archive is invalid.");
        }
    }

    private static void WriteEntry(ZipArchive archive, string entryName, byte[] content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximumBytes, bool requireContent)
    {
        if (entry.Length > maximumBytes || (requireContent && entry.Length == 0))
        {
            throw new SyncArchiveException("The decrypted sync archive is invalid.");
        }

        var bytes = new byte[entry.Length];
        using var stream = entry.Open();
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read == 0)
            {
                throw new SyncArchiveException("The decrypted sync archive is invalid.");
            }

            offset += read;
        }

        if (stream.ReadByte() != -1)
        {
            throw new SyncArchiveException("The decrypted sync archive is invalid.");
        }

        return bytes;
    }

    private static void ValidateHeader(byte[] encryptedPayload)
    {
        if (encryptedPayload.Length <= HeaderLength
            || !encryptedPayload.AsSpan(0, Magic.Length).SequenceEqual(Magic)
            || encryptedPayload[Magic.Length] != CurrentVersion)
        {
            throw new SyncArchiveException("The sync archive format is invalid.");
        }
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("A sync archive password is required.", nameof(password));
        }
    }

    private static void ValidateManifest(ArchiveManifest manifest)
    {
        if (!string.Equals(manifest.Format, ArchiveManifest.FormatName, StringComparison.Ordinal)
            || manifest.Version != ArchiveManifest.CurrentVersion
            || manifest.Servers is null
            || manifest.Groups is null
            || manifest.GlobalQuickCommands is null
            || manifest.Proxies is null
            || manifest.PrivateKeyIdentities is null
            || manifest.KeyEntries is null
            || manifest.KeyEntries.Count > MaximumKeyFileCount
            || manifest.KeyEntries.Values.Any(static entryName => string.IsNullOrWhiteSpace(entryName))
            || manifest.KeyEntries.Values.Distinct(StringComparer.Ordinal).Count() != manifest.KeyEntries.Count)
        {
            throw new SyncArchiveException("The decrypted sync archive is invalid.");
        }
    }

    private static void ValidateSnapshot(SyncArchiveSnapshot snapshot)
    {
        if (snapshot.Servers is null
            || snapshot.Groups is null
            || snapshot.GlobalQuickCommands is null
            || snapshot.Proxies is null
            || snapshot.PrivateKeyIdentities is null
            || snapshot.KeyFiles is null
            || snapshot.KeyFiles.Count > MaximumKeyFileCount
            || snapshot.Servers.Any(static server => server is null)
            || snapshot.Groups.Any(static group => group is null)
            || snapshot.GlobalQuickCommands.Any(static command => command is null)
            || snapshot.Proxies.Any(static proxy => proxy is null)
            || snapshot.PrivateKeyIdentities.Any(static identity => identity is null))
        {
            throw new SyncArchiveException("The sync archive snapshot is invalid.");
        }

        var identities = snapshot.PrivateKeyIdentities;
        if (identities.Any(static identity => string.IsNullOrWhiteSpace(identity.Id)
                                             || string.IsNullOrWhiteSpace(identity.Name)
                                             || string.IsNullOrWhiteSpace(identity.KeyFileId)
                                             || identity.CreatedAt == default
                                             || !Enum.IsDefined(identity.SourceType))
            || identities.Select(static identity => identity.Id).Distinct(StringComparer.Ordinal).Count() != identities.Count
            || snapshot.KeyFiles.Any(static pair => string.IsNullOrWhiteSpace(pair.Key)
                                                    || pair.Value is null
                                                    || pair.Value.Length == 0
                                                    || pair.Value.Length > MaximumKeyFileBytes))
        {
            throw new SyncArchiveException("The sync archive snapshot is invalid.");
        }

        var associatedKeyFileIds = identities.Select(static identity => identity.KeyFileId).ToHashSet(StringComparer.Ordinal);
        if (!associatedKeyFileIds.SetEquals(snapshot.KeyFiles.Keys))
        {
            throw new SyncArchiveException("The sync archive snapshot is invalid.");
        }
    }

    private sealed class ArchiveManifest
    {
        public const string FormatName = "SSHMiniSyncArchive";
        public const int CurrentVersion = 1;

        [JsonRequired]
        public string Format { get; set; } = FormatName;

        [JsonRequired]
        public int Version { get; set; } = CurrentVersion;

        [JsonRequired]
        public List<ServerProfile> Servers { get; set; } = [];

        [JsonRequired]
        public List<ServerGroup> Groups { get; set; } = [];

        [JsonRequired]
        public List<QuickCommand> GlobalQuickCommands { get; set; } = [];

        [JsonRequired]
        public List<ProxyDefinition> Proxies { get; set; } = [];

        [JsonRequired]
        public List<SyncPrivateKeyIdentity> PrivateKeyIdentities { get; set; } = [];

        [JsonRequired]
        public Dictionary<string, string> KeyEntries { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record KeyEntry(string KeyFileId, string EntryName);
}
