using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class PrivateKeyMaterialStoreTests
{
    [Fact]
    public async Task SaveTextAsync_WritesAndReadsOwnerRestrictedManagedKeyFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new PrivateKeyMaterialStore(directory);
            var path = await store.SaveTextAsync("identity-1", "test-private-key", CancellationToken.None);

            Assert.True(File.Exists(path));
            Assert.Equal("test-private-key", await store.ReadTextAsync(path, CancellationToken.None));
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
            else if (OperatingSystem.IsWindows())
            {
                var access = new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
                Assert.Single(access.Cast<System.Security.AccessControl.FileSystemAccessRule>());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RepairOpenSshPrivateKeyLineEndingAsync_RestoresMissingTerminalNewline()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            const string keyWithoutTrailingNewline = "-----BEGIN OPENSSH PRIVATE KEY-----\nkey-material\n-----END OPENSSH PRIVATE KEY-----";
            var store = new PrivateKeyMaterialStore(directory);
            var path = await store.SaveTextAsync("identity-1", keyWithoutTrailingNewline, CancellationToken.None);

            Assert.True(await store.RepairOpenSshPrivateKeyLineEndingAsync(path, CancellationToken.None));
            Assert.Equal(keyWithoutTrailingNewline + "\n", await store.ReadTextAsync(path, CancellationToken.None));
            Assert.False(await store.RepairOpenSshPrivateKeyLineEndingAsync(path, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DeleteManagedFile_DoesNotDeleteExternalFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new PrivateKeyMaterialStore(directory);
            var managedPath = await store.SaveTextAsync("identity-1", "test-private-key", CancellationToken.None);
            var externalPath = Path.Combine(directory, "external.key");
            await File.WriteAllTextAsync(externalPath, "external-key", CancellationToken.None);

            store.DeleteManagedFile(managedPath);
            store.DeleteManagedFile(externalPath);

            Assert.False(File.Exists(managedPath));
            Assert.True(File.Exists(externalPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
