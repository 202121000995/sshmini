using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SSHMini.Core.Services;

/// <summary>Stores text-imported private keys as owner-restricted local files.</summary>
public sealed class PrivateKeyMaterialStore
{
    private static readonly byte[] OpenSshPrivateKeyHeader = "-----BEGIN OPENSSH PRIVATE KEY-----"u8.ToArray();
    private static readonly byte[] OpenSshPrivateKeyFooter = "-----END OPENSSH PRIVATE KEY-----"u8.ToArray();
    private readonly string _directory;

    public PrivateKeyMaterialStore(string configurationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationDirectory);
        _directory = Path.Combine(configurationDirectory, "keys");
    }

    public async Task<string> SaveTextAsync(string identityId, string keyText, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyText);
        return await SaveBytesAsync(identityId, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(keyText), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<string> SaveBytesAsync(string identityId, byte[] keyContent, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityId);
        ArgumentNullException.ThrowIfNull(keyContent);
        if (keyContent.Length == 0)
        {
            throw new ArgumentException("Private-key content cannot be empty.", nameof(keyContent));
        }

        if (!string.Equals(Path.GetFileName(identityId), identityId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid private-key identity.", nameof(identityId));
        }

        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, $"{identityId}.key");
        await WriteManagedFileAsync(path, keyContent, cancellationToken).ConfigureAwait(false);
        return path;
    }

    public async Task<bool> RepairOpenSshPrivateKeyLineEndingAsync(string path, CancellationToken cancellationToken)
    {
        if (!IsManagedPath(path) || !File.Exists(path))
        {
            return false;
        }

        var keyContent = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsOpenSshPrivateKeyMissingLineEnding(keyContent))
            {
                return false;
            }

            Array.Resize(ref keyContent, keyContent.Length + 1);
            keyContent[^1] = (byte)'\n';
            await WriteManagedFileAsync(path, keyContent, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            Array.Clear(keyContent);
        }
    }

    public void RepairManagedFilePermissions(string path)
    {
        if (IsManagedPath(path) && File.Exists(path))
        {
            SetOwnerOnlyPermissions(path);
        }
    }

    private async Task WriteManagedFileAsync(string path, byte[] keyContent, CancellationToken cancellationToken)
    {
        var temporaryPath = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, keyContent, cancellationToken).ConfigureAwait(false);
            SetOwnerOnlyPermissions(temporaryPath);
            File.Move(temporaryPath, path, overwrite: true);
            SetOwnerOnlyPermissions(path);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static bool IsOpenSshPrivateKeyMissingLineEnding(ReadOnlySpan<byte> keyContent) =>
        keyContent.Length > OpenSshPrivateKeyHeader.Length + OpenSshPrivateKeyFooter.Length
        && keyContent[^1] is not (byte)'\n' and not (byte)'\r'
        && keyContent.StartsWith(OpenSshPrivateKeyHeader)
        && keyContent.EndsWith(OpenSshPrivateKeyFooter);

    public async Task<string?> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]?> ReadBytesAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public void DeleteManagedFile(string path)
    {
        if (IsManagedPath(path) && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private bool IsManagedPath(string path)
    {
        var directory = Path.GetFullPath(_directory) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(directory, StringComparison.Ordinal);
    }

    private static void SetOwnerOnlyPermissions(string path)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            var currentUser = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("The current Windows user SID is unavailable.");
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                currentUser,
                FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Synchronize,
                AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
    }
}
