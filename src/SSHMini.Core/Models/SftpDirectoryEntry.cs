namespace SSHMini.Core.Models;

public sealed record SftpDirectoryEntry(
    string Name,
    SftpEntryKind Kind,
    long? Size,
    string ModifiedText)
{
    public bool IsDirectory => Kind == SftpEntryKind.Directory;
}
