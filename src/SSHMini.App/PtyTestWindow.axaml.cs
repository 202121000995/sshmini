using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SSHMini.App.Controls;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.App;

/// <summary>Provides a debug-only local zsh harness for validating the macOS PTY and terminal layers.</summary>
public partial class PtyTestWindow : Window
{
    private readonly IPseudoTerminalFactory _terminalFactory;
    private readonly TerminalScreen _screen = new();
    private readonly VtParser _parser;
    private IPseudoTerminal? _terminal;
    private bool _closing;

    public PtyTestWindow(IPseudoTerminalFactory terminalFactory)
    {
        _terminalFactory = terminalFactory ?? throw new ArgumentNullException(nameof(terminalFactory));
        _parser = new VtParser(_screen);
        InitializeComponent();
        TerminalView.Screen = _screen;
        TerminalView.InputEncoded += OnTerminalInput;
        TerminalView.TerminalSizeChanged += OnTerminalSizeChanged;
        TerminalView.PasteRequested += OnPasteRequested;
        Closed += OnClosed;
    }

    private async void OnStartClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (_terminal is not null)
        {
            return;
        }

        var terminal = _terminalFactory.Create();
        terminal.OutputReceived += OnOutputReceived;
        terminal.ProcessExited += OnProcessExited;
        _terminal = terminal;
        _parser.Reset();
        StatusText.Text = "正在启动 zsh";

        try
        {
            await terminal.StartAsync(
                "/bin/zsh",
                ["-i"],
                new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                TerminalView.GetTerminalSize(),
                CancellationToken.None);
            StatusText.Text = $"运行中（进程 {terminal.ProcessId}）";
            TerminalView.Focus();
        }
        catch (Exception exception)
        {
            StatusText.Text = "无法启动 zsh";
            await DisposeTerminalAsync();
            System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private async void OnStopClick(object? sender, RoutedEventArgs eventArgs)
    {
        StatusText.Text = "正在停止";
        await DisposeTerminalAsync();
        if (!_closing)
        {
            StatusText.Text = "已停止";
        }
    }

    private void OnOutputReceived(object? sender, ReadOnlyMemory<byte> output) => _parser.Process(output.Span);

    private void OnProcessExited(object? sender, int exitCode) => Dispatcher.UIThread.Post(() =>
    {
        if (!_closing)
        {
            StatusText.Text = $"已退出（{exitCode}）";
        }
    });

    private void OnTerminalInput(object? sender, ReadOnlyMemory<byte> input) => _ = WriteInputAsync(input.ToArray());

    private void OnTerminalSizeChanged(object? sender, TerminalSize size) => _terminal?.Resize(size);

    private async void OnPasteRequested(object? sender, TerminalPasteEventArgs eventArgs)
    {
        if (eventArgs.LineCount > 1)
        {
            var approved = await ConfirmationDialog.ShowConfirmationAsync(
                this,
                "粘贴多行文本",
                $"要粘贴 {eventArgs.LineCount} 行到终端吗？",
                "粘贴");
            if (approved != true)
            {
                return;
            }
        }

        bool bracketedPaste;
        lock (_screen.SynchronizationRoot)
        {
            bracketedPaste = _screen.BracketedPaste;
        }

        await WriteInputAsync(TerminalInputEncoder.EncodeText(eventArgs.Text, bracketedPaste));
    }

    private async void OnClosed(object? sender, EventArgs eventArgs)
    {
        _closing = true;
        Closed -= OnClosed;
        TerminalView.InputEncoded -= OnTerminalInput;
        TerminalView.TerminalSizeChanged -= OnTerminalSizeChanged;
        TerminalView.PasteRequested -= OnPasteRequested;
        await DisposeTerminalAsync();
    }

    private async Task WriteInputAsync(ReadOnlyMemory<byte> input)
    {
        var terminal = _terminal;
        if (terminal is null)
        {
            return;
        }

        try
        {
            await terminal.WriteAsync(input, CancellationToken.None);
        }
        catch (Exception exception)
        {
            Dispatcher.UIThread.Post(() => StatusText.Text = "输入失败");
            System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private async Task DisposeTerminalAsync()
    {
        var terminal = _terminal;
        if (terminal is null)
        {
            return;
        }

        _terminal = null;
        terminal.OutputReceived -= OnOutputReceived;
        terminal.ProcessExited -= OnProcessExited;
        await terminal.DisposeAsync();
    }
}
