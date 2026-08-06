using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class SftpFileEntryViewModel(SftpDirectoryEntry entry) : ViewModelBase
{
    public SftpDirectoryEntry Entry { get; } = entry;

    public string Name => Entry.Name;

    public bool IsDirectory => Entry.IsDirectory;

    public string KindText => Entry.Kind switch
    {
        SftpEntryKind.Directory => "目录",
        SftpEntryKind.Link => "链接",
        SftpEntryKind.File => "文件",
        _ => "其他"
    };

    public string SizeText => Entry.IsDirectory || Entry.Size is null ? "-" : FormatSize(Entry.Size.Value);

    public string ModifiedText => Entry.ModifiedText;

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        < 1024 * 1024 * 1024 => $"{bytes / 1024d / 1024d:0.#} MB",
        _ => $"{bytes / 1024d / 1024d / 1024d:0.#} GB"
    };
}
