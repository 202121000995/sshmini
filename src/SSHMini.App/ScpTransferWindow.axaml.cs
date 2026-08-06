using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SSHMini.App.Controls;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.App;

public partial class ScpTransferWindow : Window
{
    private readonly ScpTransferDirection _direction;
    private readonly ScpTransferTask _transfer;
    private readonly ResolvedProxy? _proxy;
    private bool _allowClose;
    private bool _disposed;

    public ScpTransferWindow(
        ServerProfile profile,
        ScpTransferDirection direction,
        IPseudoTerminalFactory pseudoTerminalFactory,
        string scpExecutable,
        ResolvedProxy? proxy = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(pseudoTerminalFactory);
        _direction = direction;
        _proxy = proxy;
        _transfer = new ScpTransferTask(profile, pseudoTerminalFactory.Create(), scpExecutable);
        _transfer.StateChanged += OnTransferStateChanged;

        InitializeComponent();
        Title = direction == ScpTransferDirection.Upload ? "上传文件" : "下载文件";
        ServerTextBlock.Text = $"{(direction == ScpTransferDirection.Upload ? "上传到" : "从")} {profile.Name}";
        LocalLabel.Text = "本地路径";
        RemoteLabel.Text = "远程路径";
        LocalPathTextBox.Watermark = direction == ScpTransferDirection.Upload ? "选择本地文件" : "选择保存位置";
        RemotePathTextBox.Watermark = direction == ScpTransferDirection.Upload ? "/remote/directory" : "/remote/file";
        ChooseLocalButton.Content = direction == ScpTransferDirection.Upload ? "选择文件" : "选择位置";
        StartButton.Content = direction == ScpTransferDirection.Upload ? "开始上传" : "开始下载";
        TransferStatusTextBlock.Text = "等待开始";
        TransferTerminal.Screen = _transfer.Screen;
    }

    private async void OnChooseLocalClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (_transfer.State != ScpTransferState.Waiting)
        {
            return;
        }

        if (_direction == ScpTransferDirection.Upload)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择要上传的文件",
                AllowMultiple = false
            });
            if (files.Count == 1)
            {
                LocalPathTextBox.Text = files[0].TryGetLocalPath();
            }

            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "选择下载保存位置",
            SuggestedFileName = GetSuggestedFileName(RemotePathTextBox.Text),
            ShowOverwritePrompt = true
        });
        if (file is not null)
        {
            LocalPathTextBox.Text = file.TryGetLocalPath();
        }
    }

    private async void OnStartClick(object? sender, RoutedEventArgs eventArgs)
    {
        var localPath = LocalPathTextBox.Text?.Trim() ?? string.Empty;
        var remotePath = RemotePathTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(localPath) || string.IsNullOrWhiteSpace(remotePath))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法开始传输", "请选择本地路径并填写远程路径。");
            return;
        }

        if (_direction == ScpTransferDirection.Upload && !File.Exists(localPath))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法上传", "选择的本地文件不存在或不可访问。");
            return;
        }

        try
        {
            await _transfer.StartAsync(new ScpTransferRequest(_direction, localPath, remotePath, _proxy), CancellationToken.None);
        }
        catch (Exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法开始传输", "无法启动 scp 进程。请检查系统 SSH 安装、服务器信息和路径。");
        }
    }

    private async void OnCancelClick(object? sender, RoutedEventArgs eventArgs)
    {
        try
        {
            await _transfer.CancelAsync();
        }
        catch (Exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "取消失败", "无法确认 scp 进程已停止。请关闭窗口以完成清理。");
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs eventArgs) => Close();

    private async void OnTerminalInput(object? sender, ReadOnlyMemory<byte> input)
    {
        try
        {
            await _transfer.WriteAsync(input, CancellationToken.None);
        }
        catch (Exception)
        {
            // The transfer has already reached a terminal state.
        }
    }

    private void OnTerminalSizeChanged(object? sender, TerminalSize size) => _transfer.Resize(size);

    private async void OnTerminalPasteRequested(object? sender, TerminalPasteEventArgs eventArgs)
    {
        try
        {
            await _transfer.WriteAsync(TerminalInputEncoder.EncodeText(eventArgs.Text, bracketedPaste: false), CancellationToken.None);
        }
        catch (Exception)
        {
            // The transfer has already reached a terminal state.
        }
    }

    private void OnTransferStateChanged(object? sender, ScpTransferState state) =>
        Dispatcher.UIThread.Post(() => ApplyTransferState(state));

    private void ApplyTransferState(ScpTransferState state)
    {
        var active = state == ScpTransferState.Transferring;
        TransferProgressBar.IsVisible = active;
        StartButton.IsEnabled = state == ScpTransferState.Waiting;
        CancelButton.IsEnabled = active;
        LocalPathTextBox.IsEnabled = state == ScpTransferState.Waiting;
        RemotePathTextBox.IsEnabled = state == ScpTransferState.Waiting;
        ChooseLocalButton.IsEnabled = state == ScpTransferState.Waiting;
        TransferStatusTextBlock.Text = state switch
        {
            ScpTransferState.Waiting => "等待开始",
            ScpTransferState.Transferring => "正在传输",
            ScpTransferState.Completed => "传输完成",
            ScpTransferState.Canceled => "已取消",
            _ => "传输失败"
        };
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (_allowClose)
        {
            return;
        }

        eventArgs.Cancel = true;
        try
        {
            await DisposeTransferAsync();
        }
        finally
        {
            _allowClose = true;
            Close();
        }
    }

    private async Task DisposeTransferAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transfer.StateChanged -= OnTransferStateChanged;
        await _transfer.DisposeAsync();
    }

    private static string GetSuggestedFileName(string? remotePath)
    {
        var name = Path.GetFileName(remotePath?.Trim());
        return string.IsNullOrWhiteSpace(name) ? "download" : name;
    }
}
