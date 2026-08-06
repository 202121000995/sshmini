using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class EncryptedSyncArchiveServiceTests
{
    [Fact]
    public void CreateAndReadArchive_RoundTripsConfigurationAndSeparatePrivateKeyBytes()
    {
        var service = new EncryptedSyncArchiveService();
        var snapshot = CreateSnapshot();
        var password = "archive password that must remain secret";

        var archive = service.CreateArchive(snapshot, password);
        var restored = service.ReadArchive(archive, password);

        var server = Assert.Single(restored.Servers);
        Assert.Equal("production", server.Id);
        Assert.Equal("deploy-password", server.Password);
        Assert.Equal("Operations", Assert.Single(restored.Groups).Name);
        Assert.Equal("uptime", Assert.Single(restored.GlobalQuickCommands).Command);
        var identity = Assert.Single(restored.PrivateKeyIdentities);
        Assert.Equal("production-key", identity.Id);
        Assert.Equal("key-file-production", identity.KeyFileId);
        Assert.Equal(snapshot.KeyFiles[identity.KeyFileId], restored.KeyFiles[identity.KeyFileId]);
        Assert.Equal(-1, archive.AsSpan().IndexOf(Encoding.UTF8.GetBytes(password)));
        Assert.Equal(-1, archive.AsSpan().IndexOf(snapshot.KeyFiles[identity.KeyFileId]));
    }

    [Fact]
    public void ReadArchive_WithWrongPassword_RejectsArchive()
    {
        var service = new EncryptedSyncArchiveService();
        var archive = service.CreateArchive(CreateSnapshot(), "correct password");

        Assert.Throws<SyncArchiveException>(() => service.ReadArchive(archive, "incorrect password"));
    }

    [Fact]
    public void ReadArchive_WhenPayloadIsTampered_RejectsArchive()
    {
        var service = new EncryptedSyncArchiveService();
        var archive = service.CreateArchive(CreateSnapshot(), "correct password");
        archive[^1] ^= 0x01;

        Assert.Throws<SyncArchiveException>(() => service.ReadArchive(archive, "correct password"));
    }

    [Fact]
    public void ReadArchive_WithMalformedHeader_RejectsArchive()
    {
        var service = new EncryptedSyncArchiveService();

        Assert.Throws<SyncArchiveException>(() => service.ReadArchive([0x00, 0x01, 0x02], "correct password"));
    }

    private static SyncArchiveSnapshot CreateSnapshot() => new()
    {
        Servers =
        [
            new ServerProfile
            {
                Id = "production",
                Name = "Production",
                Host = "ssh.example.test",
                Username = "deploy",
                AuthType = AuthType.PrivateKey,
                Password = "deploy-password"
            }
        ],
        Groups = [new ServerGroup { Id = "operations", Name = "Operations", SortOrder = 0 }],
        GlobalQuickCommands = [new QuickCommand { Id = "uptime", Name = "Uptime", Command = "uptime", SortOrder = 0 }],
        PrivateKeyIdentities =
        [
            new SyncPrivateKeyIdentity
            {
                Id = "production-key",
                Name = "Production ED25519",
                SourceType = PrivateKeySourceType.Text,
                CreatedAt = DateTimeOffset.Parse("2026-08-06T12:00:00Z"),
                KeyFileId = "key-file-production"
            }
        ],
        KeyFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["key-file-production"] = Encoding.UTF8.GetBytes("-----BEGIN OPENSSH PRIVATE KEY-----\nprivate-key-material\n-----END OPENSSH PRIVATE KEY-----\n")
        }
    };
}
