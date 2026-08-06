using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;

namespace SSHMini.Core.Tests;

public sealed class SftpFileManagerTests
{
    [Theory]
    [InlineData("/tmp/file\n! touch injected")]
    [InlineData("/tmp/file\r! touch injected")]
    public async Task TransferAsync_RejectsLocalPathsContainingLineBreaks(string localPath)
    {
        await using var manager = new SftpFileManager(
            new ServerProfile { Host = "ssh.example.test", Username = "deploy" },
            new UnusedPseudoTerminalFactory(),
            "/usr/bin/sftp");

        await Assert.ThrowsAsync<ArgumentException>(() => manager.UploadAsync(localPath, "/remote", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => manager.DownloadAsync("/remote/file", localPath, CancellationToken.None));
    }

    private sealed class UnusedPseudoTerminalFactory : IPseudoTerminalFactory
    {
        public IPseudoTerminal Create() => throw new InvalidOperationException("The terminal must not be created for invalid paths.");
    }
}
