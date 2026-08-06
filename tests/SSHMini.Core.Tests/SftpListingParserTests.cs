using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class SftpListingParserTests
{
    private readonly SftpListingParser _parser = new();

    [Fact]
    public void Parse_OrdersDirectoriesAndPreservesNamesWithSpaces()
    {
        var entries = _parser.Parse("""
            sftp> ls -la "."
            drwxr-xr-x  2 root  wheel  64 Aug  6 12:30 .
            drwxr-xr-x  3 root  wheel  96 Aug  5 12:00 ..
            -rw-r--r--  1 root  wheel  128 Aug  6 12:31 deployment notes.txt
            drwxr-xr-x  5 root  wheel  160 Aug  6 12:32 releases
            lrwxr-xr-x  1 root  wheel  12 Aug  6 12:33 current -> releases
            sftp>
            """);

        Assert.Collection(
            entries,
            entry =>
            {
                Assert.Equal("releases", entry.Name);
                Assert.Equal(SftpEntryKind.Directory, entry.Kind);
            },
            entry =>
            {
                Assert.Equal("current", entry.Name);
                Assert.Equal(SftpEntryKind.Link, entry.Kind);
            },
            entry =>
            {
                Assert.Equal("deployment notes.txt", entry.Name);
                Assert.Equal(SftpEntryKind.File, entry.Kind);
                Assert.Equal(128, entry.Size);
            });
    }

    [Fact]
    public void Parse_IgnoresPromptsAndNonListingOutput()
    {
        var entries = _parser.Parse("Connected to host.\r\nsftp> ls -la \".\"\r\nPermission denied\r\nsftp> ");

        Assert.Empty(entries);
    }

    [Fact]
    public void Parse_AcceptsUnknownLinkCountsAndAbsoluteNamesFromOpenSshSftp()
    {
        var entries = _parser.Parse("""
            sftp> ls -la /
            drwxr-xr-x    ? root root 4096 Aug  2 15:31 /etc
            lrwxrwxrwx    ? root root    7 Jul  7 2023 /bin
            sftp>
            """);

        Assert.Collection(
            entries,
            entry =>
            {
                Assert.Equal("etc", entry.Name);
                Assert.Equal(SftpEntryKind.Directory, entry.Kind);
            },
            entry =>
            {
                Assert.Equal("bin", entry.Name);
                Assert.Equal(SftpEntryKind.Link, entry.Kind);
            });
    }
}
