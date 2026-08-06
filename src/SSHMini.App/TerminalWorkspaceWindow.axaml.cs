using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using SSHMini.App.Controls;
using SSHMini.App.ViewModels;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.App;

public partial class TerminalWorkspaceWindow : Window
{
    private readonly TerminalWindowViewModel _viewModel;
    private bool _disposed;

    public TerminalWorkspaceWindow(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands)
    {
        _viewModel = new TerminalWindowViewModel(session, settings, commands);
        InitializeComponent();
        DataContext = _viewModel;
        Closed += OnClosed;
    }

    public event Action<string>? SessionClosed;

    public string ServerId => _viewModel.ServerId;

    public bool IsConnected => _viewModel.IsConnected;

    public Task ConnectAsync(CancellationToken cancellationToken) =>
        _viewModel.ConnectSessionAsync(ServerId, cancellationToken);

    public void AddSession(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands) => _viewModel.AddSession(session, settings, commands);

    public bool SelectServer(string serverId) => _viewModel.SelectServer(serverId);

    public bool HasServer(string serverId) => _viewModel.HasServer(serverId);

    public Task ConnectSessionAsync(string serverId, CancellationToken cancellationToken) =>
        _viewModel.ConnectSessionAsync(serverId, cancellationToken);

    public async Task<bool> CloseSessionAsync(string serverId)
    {
        var workspace = _viewModel.Workspaces.FirstOrDefault(candidate =>
            string.Equals(candidate.Session.ServerId, serverId, StringComparison.Ordinal));
        if (workspace is null || _disposed)
        {
            return false;
        }

        if (!await _viewModel.CloseSessionAsync(workspace))
        {
            return false;
        }

        RaiseSessionClosed(serverId);
        if (_viewModel.Workspaces.Count == 0)
        {
            Close();
        }

        return true;
    }

    public void UpdateQuickCommands(IEnumerable<QuickCommand> commands) => _viewModel.UpdateQuickCommands(commands);

    public void ApplySettings(AppSettings settings) => _viewModel.ApplySettings(settings);

    public void ActivateWorkspace()
    {
        Show();
        Activate();
    }

    public async Task ExecuteQuickCommandAsync(QuickCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var workspace = _viewModel.SelectedWorkspace;
        if (workspace?.Session.State != SessionState.Connected)
        {
            throw new InvalidOperationException("SSH 会话尚未连接。");
        }

        await ExecuteQuickCommandAsync(workspace, command, cancellationToken);
    }

    private async void OnRunSelectedQuickCommandClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        var command = workspace?.SelectedQuickCommand;
        if (workspace is null || command is null || workspace.Session.State != SessionState.Connected)
        {
            return;
        }

        if (QuickCommandSafety.RequiresExecutionConfirmation(command.Command))
        {
            var confirmed = await ConfirmationDialog.ShowConfirmationAsync(
                this,
                "确认执行快捷命令",
                "该命令包含高风险关键字，立即执行前需要确认。",
                "立即执行");
            if (confirmed != true)
            {
                return;
            }
        }

        try
        {
            await ExecuteQuickCommandAsync(workspace, command, CancellationToken.None);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Quick command execution failed: {exception.GetType().Name}.");
        }
    }

    private async void OnCopySelectedQuickCommandClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var command = GetWorkspace(sender)?.SelectedQuickCommand;
        if (command is null)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(command.Command);
        }
    }

    private async void OnTerminalInput(object? sender, ReadOnlyMemory<byte> input)
    {
        try
        {
            var workspace = GetWorkspace(sender);
            if (workspace is null)
            {
                return;
            }

            await workspace.Session.WriteAsync(input, CancellationToken.None);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal input failed: {exception.GetType().Name}.");
        }
    }

    private void OnTerminalSizeChanged(object? sender, TerminalSize size) =>
        GetWorkspace(sender)?.Session.Resize(size);

    private async void OnTerminalPasteRequested(object? sender, TerminalPasteEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace is null)
        {
            return;
        }

        if (eventArgs.LineCount > 1 && workspace.ConfirmMultilinePaste)
        {
            var confirmed = await ConfirmationDialog.ShowConfirmationAsync(
                this,
                "粘贴多行文本",
                $"要粘贴 {eventArgs.LineCount} 行到终端吗？",
                "粘贴");
            if (confirmed != true)
            {
                return;
            }
        }

        bool bracketedPaste;
        lock (workspace.Session.Screen.SynchronizationRoot)
        {
            bracketedPaste = workspace.Session.Screen.BracketedPaste;
        }

        try
        {
            await workspace.Session.WriteAsync(
                TerminalInputEncoder.EncodeText(eventArgs.Text, bracketedPaste),
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal paste failed: {exception.GetType().Name}.");
        }
    }

    private async void OnCloseSessionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace is null || _disposed)
        {
            return;
        }

        try
        {
            if (!await CloseSessionAsync(workspace.Session.ServerId))
            {
                return;
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal session disposal failed: {exception.GetType().Name}.");
        }

    }

    private async void OnToggleSftpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace is null || !workspace.Sftp.IsAvailable)
        {
            return;
        }

        try
        {
            if (workspace.Sftp.IsOpen)
            {
                await workspace.Sftp.CloseAsync(CancellationToken.None);
            }
            else
            {
                await workspace.Sftp.OpenAsync(CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnRefreshSftpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace?.Sftp.IsOpen != true)
        {
            return;
        }

        try
        {
            await workspace.Sftp.RefreshAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnUploadSftpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace?.Sftp.IsOpen != true)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要上传的文件",
            AllowMultiple = true
        });
        var paths = files
            .Select(static file => file.TryGetLocalPath())
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Cast<string>()
            .ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        try
        {
            await workspace.Sftp.UploadAsync(paths, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnSftpTreeSelectionChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is not TreeView { DataContext: TerminalWorkspaceViewModel workspace, SelectedItem: SftpDirectoryNodeViewModel node }
            || !workspace.Sftp.IsOpen
            || string.Equals(workspace.Sftp.CurrentDirectory, node.Path, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await workspace.Sftp.NavigateAsync(node, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnSftpEntryDoubleTapped(object? sender, TappedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: SftpFileEntryViewModel entry } || !entry.IsDirectory)
        {
            return;
        }

        var workspace = FindWorkspace(entry);
        if (workspace is null)
        {
            return;
        }

        try
        {
            await workspace.Sftp.OpenEntryAsync(entry, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnDownloadSftpEntryClick(object? sender, Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        if (sender is not MenuItem { DataContext: SftpFileEntryViewModel entry } || entry.IsDirectory)
        {
            return;
        }

        var workspace = FindWorkspace(entry);
        if (workspace is null)
        {
            return;
        }

        var destination = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存下载文件",
            SuggestedFileName = entry.Name,
            ShowOverwritePrompt = true
        });
        var localPath = destination?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            await workspace.Sftp.DownloadAsync(entry, localPath, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private void OnSftpDragOver(object? sender, DragEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        var files = eventArgs.DataTransfer.TryGetFiles();
        eventArgs.DragEffects = workspace?.Sftp.IsOpen == true && files?.Any(static file => file is IStorageFile) == true
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        eventArgs.Handled = true;
    }

    private async void OnSftpDrop(object? sender, DragEventArgs eventArgs)
    {
        var workspace = GetWorkspace(sender);
        if (workspace?.Sftp.IsOpen != true)
        {
            return;
        }

        var paths = eventArgs.DataTransfer.TryGetFiles()?
            .OfType<IStorageFile>()
            .Select(static file => file.TryGetLocalPath())
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Cast<string>()
            .ToArray() ?? [];
        if (paths.Length == 0)
        {
            return;
        }

        try
        {
            await workspace.Sftp.UploadAsync(paths, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSftpFailureAsync(exception);
        }
    }

    private async void OnClosed(object? sender, EventArgs eventArgs)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Closed -= OnClosed;
        var serverIds = _viewModel.Workspaces.Select(workspace => workspace.Session.ServerId).ToArray();
        try
        {
            await _viewModel.DisposeAsync();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal session disposal failed: {exception.GetType().Name}.");
        }

        foreach (var serverId in serverIds)
        {
            RaiseSessionClosed(serverId);
        }
    }

    private static TerminalWorkspaceViewModel? GetWorkspace(object? sender) =>
        (sender as StyledElement)?.DataContext as TerminalWorkspaceViewModel;

    private TerminalWorkspaceViewModel? FindWorkspace(SftpFileEntryViewModel entry) => _viewModel.Workspaces
        .FirstOrDefault(workspace => workspace.Sftp.Entries.Contains(entry));

    private Task ShowSftpFailureAsync(Exception exception)
    {
        System.Diagnostics.Trace.TraceError($"SFTP operation failed: {exception.GetType().Name}.");
        return ConfirmationDialog.ShowInformationAsync(this, "SFTP 操作失败", "无法完成文件操作。请检查认证、SFTP 服务、远程路径和权限。");
    }

    private static async Task ExecuteQuickCommandAsync(
        TerminalWorkspaceViewModel workspace,
        QuickCommand command,
        CancellationToken cancellationToken)
    {
        await workspace.Session.WriteAsync(Encoding.UTF8.GetBytes(command.Command), cancellationToken);
        await workspace.Session.WriteAsync("\r"u8.ToArray(), cancellationToken);
    }

    private void RaiseSessionClosed(string serverId)
    {
        try
        {
            SessionClosed?.Invoke(serverId);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal session closed handler failed: {exception.GetType().Name}.");
        }
    }
}
