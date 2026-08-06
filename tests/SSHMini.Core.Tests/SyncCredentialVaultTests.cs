using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class SyncCredentialVaultTests
{
    [Fact]
    public async Task LoadUpsertGetAndRemoveAsync_NewVaultRoundTripsClonedCredentials()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var vault = new SyncCredentialVault(directory);
            var credentials = CreateCredentials();

            var emptyVault = await vault.LoadAsync("correct master password", CancellationToken.None);
            Assert.True(emptyVault.IsNew);
            Assert.Empty(emptyVault.CredentialsByRemoteId);

            await vault.UpsertAsync("remote-1", credentials, "correct master password", CancellationToken.None);
            credentials.WebDavPassword = "changed-after-save";

            var loadedVault = await vault.LoadAsync("correct master password", CancellationToken.None);
            var restored = await vault.GetAsync("remote-1", "correct master password", CancellationToken.None);

            Assert.False(loadedVault.IsNew);
            Assert.Equal("webdav-user", restored!.WebDavUsername);
            Assert.Equal("webdav-password", restored.WebDavPassword);
            Assert.Equal("s3-access-key", restored.S3AccessKeyId);
            Assert.Equal("s3-secret-access-key", restored.S3SecretAccessKey);
            Assert.Equal("s3-session-token", restored.S3SessionToken);
            Assert.Equal("archive-password", restored.ArchivePassword);

            restored.WebDavPassword = "changed-after-get";
            var reloaded = await vault.GetAsync("remote-1", "correct master password", CancellationToken.None);
            Assert.Equal("webdav-password", reloaded!.WebDavPassword);

            Assert.True(await vault.RemoveAsync("remote-1", "correct master password", CancellationToken.None));
            Assert.Null(await vault.GetAsync("remote-1", "correct master password", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_WithWrongMasterPassword_RejectsVault()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var vault = new SyncCredentialVault(directory);
            await vault.UpsertAsync("remote-1", CreateCredentials(), "correct master password", CancellationToken.None);

            await Assert.ThrowsAsync<SyncCredentialVaultException>(() =>
                vault.LoadAsync("incorrect master password", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_WhenVaultIsTampered_RejectsVault()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var vault = new SyncCredentialVault(directory);
            await vault.UpsertAsync("remote-1", CreateCredentials(), "correct master password", CancellationToken.None);
            var vaultPath = Path.Combine(directory, "sync-credentials.vault");
            var bytes = await File.ReadAllBytesAsync(vaultPath);
            bytes[^1] ^= 0x01;
            await File.WriteAllBytesAsync(vaultPath, bytes);

            await Assert.ThrowsAsync<SyncCredentialVaultException>(() =>
                vault.LoadAsync("correct master password", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task UpsertAsync_StoredVaultDoesNotContainPlaintextSecrets()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var vault = new SyncCredentialVault(directory);
            var credentials = CreateCredentials();
            await vault.UpsertAsync("remote-1", credentials, "correct master password", CancellationToken.None);

            var storedBytes = await File.ReadAllBytesAsync(Path.Combine(directory, "sync-credentials.vault"));

            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.WebDavUsername!)));
            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.WebDavPassword!)));
            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.S3AccessKeyId!)));
            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.S3SecretAccessKey!)));
            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.S3SessionToken!)));
            Assert.Equal(-1, storedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(credentials.ArchivePassword!)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ProxyCredentials_RoundTripAndRemoval()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var vault = new SyncCredentialVault(directory);
            var proxy = new ProxyCredentials { Username = "proxy-user", Password = "proxy-pass", Method = "aes-128-gcm" };

            await vault.UpsertProxyAsync("proxy-1", proxy, "correct master password", CancellationToken.None);
            proxy.Password = "changed-after-save";

            var restored = await vault.GetProxyAsync("proxy-1", "correct master password", CancellationToken.None);
            Assert.Equal("proxy-user", restored!.Username);
            Assert.Equal("proxy-pass", restored.Password);
            Assert.Equal("aes-128-gcm", restored.Method);

            restored.Password = "changed-after-get";
            var reloaded = await vault.GetProxyAsync("proxy-1", "correct master password", CancellationToken.None);
            Assert.Equal("proxy-pass", reloaded!.Password);

            await vault.RemoveProxyAsync("proxy-1", "correct master password", CancellationToken.None);
            Assert.Null(await vault.GetProxyAsync("proxy-1", "correct master password", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static SyncRemoteCredentials CreateCredentials() => new()
    {
        WebDavUsername = "webdav-user",
        WebDavPassword = "webdav-password",
        S3AccessKeyId = "s3-access-key",
        S3SecretAccessKey = "s3-secret-access-key",
        S3SessionToken = "s3-session-token",
        ArchivePassword = "archive-password"
    };

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
