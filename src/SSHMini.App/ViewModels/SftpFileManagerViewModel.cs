using System.Collections.ObjectModel;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.App.ViewModels;

public sealed class SftpFileManagerViewModel : ViewModelBase
{
    private const double ExpandedPanelHeight = 210;
    private readonly SftpFileManager? _manager;
    private bool _isOpen;
    private bool _isBusy;
    private double _panelHeight;
    private string _status = "未连接";
    private string _currentDirectory = ".";

    public SftpFileManagerViewModel(SftpFileManager? manager)
    {
        _manager = manager;
        if (manager is null)
        {
            _status = "未找到系统 sftp";
        }
    }

    public bool IsAvailable => _manager is not null;

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public double PanelHeight
    {
        get => _panelHeight;
        private set => SetProperty(ref _panelHeight, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string CurrentDirectory
    {
        get => _currentDirectory;
        private set => SetProperty(ref _currentDirectory, value);
    }

    public ObservableCollection<SftpDirectoryNodeViewModel> RootNodes { get; } = [];

    public ObservableCollection<SftpFileEntryViewModel> Entries { get; } = [];

    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        EnsureAvailable();
        if (IsOpen)
        {
            return;
        }

        IsOpen = true;
        PanelHeight = ExpandedPanelHeight;
        CurrentDirectory = ".";
        RootNodes.Clear();
        Entries.Clear();
        var root = new SftpDirectoryNodeViewModel("主目录", ".");
        RootNodes.Add(root);
        try
        {
            await LoadDirectoryAsync(root, cancellationToken);
        }
        catch
        {
            IsOpen = false;
            PanelHeight = 0;
            RootNodes.Clear();
            Entries.Clear();
            throw;
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (!IsOpen)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (_manager is not null)
            {
                await _manager.CloseAsync(cancellationToken);
            }
        }
        finally
        {
            IsBusy = false;
            IsOpen = false;
            PanelHeight = 0;
            Status = "未连接";
            Entries.Clear();
            RootNodes.Clear();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        EnsureOpen();
        var node = FindNode(CurrentDirectory) ?? RootNodes.First();
        await LoadDirectoryAsync(node, cancellationToken);
    }

    public async Task NavigateAsync(SftpDirectoryNodeViewModel node, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        EnsureOpen();
        await LoadDirectoryAsync(node, cancellationToken);
    }

    public async Task OpenEntryAsync(SftpFileEntryViewModel entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!entry.IsDirectory)
        {
            return;
        }

        var path = CombineRemotePath(CurrentDirectory, entry.Name);
        var node = FindNode(path) ?? new SftpDirectoryNodeViewModel(entry.Name, path);
        var parent = FindNode(CurrentDirectory);
        if (parent is not null && !parent.Children.Contains(node))
        {
            parent.Children.Add(node);
        }

        await LoadDirectoryAsync(node, cancellationToken);
    }

    public async Task UploadAsync(IEnumerable<string> localPaths, CancellationToken cancellationToken)
    {
        EnsureOpen();
        var paths = localPaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        IsBusy = true;
        try
        {
            for (var index = 0; index < paths.Length; index++)
            {
                Status = $"正在上传 {index + 1}/{paths.Length}";
                await _manager!.UploadAsync(paths[index], CurrentDirectory, cancellationToken);
            }

            await RefreshCurrentDirectoryAsync(cancellationToken);
            Status = "上传完成";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task DownloadAsync(SftpFileEntryViewModel entry, string localPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        EnsureOpen();
        if (entry.IsDirectory)
        {
            throw new InvalidOperationException("暂不支持目录下载，请选择文件。");
        }

        IsBusy = true;
        try
        {
            Status = $"正在下载 {entry.Name}";
            await _manager!.DownloadAsync(CombineRemotePath(CurrentDirectory, entry.Name), localPath, cancellationToken);
            Status = "下载完成";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDirectoryAsync(SftpDirectoryNodeViewModel node, CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            Status = "正在连接文件服务";
            var entries = await _manager!.ListDirectoryAsync(node.Path, cancellationToken);
            CurrentDirectory = node.Path;
            Entries.Clear();
            foreach (var entry in entries)
            {
                Entries.Add(new SftpFileEntryViewModel(entry));
            }

            node.Children.Clear();
            foreach (var entry in entries.Where(static entry => entry.IsDirectory))
            {
                node.Children.Add(new SftpDirectoryNodeViewModel(entry.Name, CombineRemotePath(node.Path, entry.Name)));
            }

            node.IsLoaded = true;
            Status = _manager.IsConnected ? "已连接" : "目录已刷新";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshCurrentDirectoryAsync(CancellationToken cancellationToken)
    {
        var node = FindNode(CurrentDirectory) ?? RootNodes.First();
        await LoadDirectoryAsync(node, cancellationToken);
    }

    private SftpDirectoryNodeViewModel? FindNode(string path)
    {
        foreach (var root in RootNodes)
        {
            var result = FindNode(root, path);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private static SftpDirectoryNodeViewModel? FindNode(SftpDirectoryNodeViewModel node, string path)
    {
        if (string.Equals(node.Path, path, StringComparison.Ordinal))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var result = FindNode(child, path);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private static string CombineRemotePath(string directory, string name)
    {
        if (directory == ".")
        {
            return name;
        }

        return directory == "/" ? $"/{name}" : $"{directory.TrimEnd('/')}/{name}";
    }

    private void EnsureAvailable()
    {
        if (_manager is null)
        {
            throw new InvalidOperationException("未找到系统 sftp 客户端。");
        }
    }

    private void EnsureOpen()
    {
        EnsureAvailable();
        if (!IsOpen)
        {
            throw new InvalidOperationException("文件管理未连接。");
        }
    }
}
