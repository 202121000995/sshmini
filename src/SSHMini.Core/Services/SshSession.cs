using SSHMini.Core.Models;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;
using System.Text;

namespace SSHMini.Core.Services;

/// <summary>Owns one system-SSH process, its terminal screen, and its lifecycle.</summary>
public sealed class SshSession : IAsyncDisposable
{
    private readonly SshCommandBuilder _commandBuilder;
    private readonly SshConnectionOptions _connectionOptions;
    private readonly VtParser _parser;
    private readonly object _promptLock = new();
    private string? _transientPassword;
    private string _promptTail = string.Empty;
    private int _passwordAttempted;
    private bool _subscribed;
    private bool _disposed;
    private ProxyBridge? _bridge;
    private SessionState _state;

    public SshSession(
        ServerProfile profile,
        IPseudoTerminal terminal,
        string sshExecutable,
        SshCommandBuilder? commandBuilder = null,
        SshConnectionOptions? connectionOptions = null,
        TerminalScreen? screen = null,
        string? transientPassword = null)
    {
        Profile = profile?.Clone() ?? throw new ArgumentNullException(nameof(profile));
        Terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        SshExecutable = string.IsNullOrWhiteSpace(sshExecutable)
            ? throw new ArgumentException("An SSH executable is required.", nameof(sshExecutable))
            : sshExecutable;
        _commandBuilder = commandBuilder ?? new SshCommandBuilder();
        _connectionOptions = connectionOptions ?? new SshConnectionOptions();
        _transientPassword = string.IsNullOrWhiteSpace(transientPassword) ? null : transientPassword;
        Screen = screen ?? new TerminalScreen();
        _parser = new VtParser(Screen);
        SessionId = Guid.NewGuid().ToString("N");
        _state = SessionState.Created;
    }

    public string SessionId { get; }

    public ServerProfile Profile { get; }

    public string SshExecutable { get; }

    public SessionState State => _state;

    public IPseudoTerminal Terminal { get; }

    public TerminalScreen Screen { get; }

    public event EventHandler<SessionState>? StateChanged;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_state is not SessionState.Created and not SessionState.Disconnected and not SessionState.Failed)
        {
            throw new InvalidOperationException("The SSH session is already active.");
        }

        SetState(SessionState.Connecting);
        SubscribeTerminal();

        try
        {
            var connectOptions = _connectionOptions;
            _bridge = await ProxyBridge.StartIfNeededAsync(connectOptions.Proxy, cancellationToken).ConfigureAwait(false);
            if (_bridge is not null)
            {
                connectOptions = connectOptions with { Proxy = _bridge.LocalNetwork };
            }

            var command = _commandBuilder.Build(Profile, SshExecutable, connectOptions);
            await Terminal.StartAsync(
                command.Executable,
                command.Arguments,
                new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
                workingDirectory: null,
                new TerminalSize(Screen.Columns, Screen.Rows, 0, 0),
                cancellationToken).ConfigureAwait(false);
            SetState(SessionState.Connected);
        }
        catch
        {
            UnsubscribeTerminal();
            await DisposeBridgeAsync().ConfigureAwait(false);
            SetState(SessionState.Failed);
            throw;
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (_state is SessionState.Disconnected or SessionState.Created)
        {
            await DisposeBridgeAsync().ConfigureAwait(false);
            return;
        }

        SetState(SessionState.Disconnecting);
        try
        {
            await Terminal.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            UnsubscribeTerminal();
            await DisposeBridgeAsync().ConfigureAwait(false);
            SetState(SessionState.Disconnected);
        }
    }

    public void Resize(TerminalSize size)
    {
        lock (Screen.SynchronizationRoot)
        {
            Screen.Resize(size.Columns, size.Rows);
        }

        Terminal.Resize(size);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            UnsubscribeTerminal();
            await Terminal.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SubscribeTerminal()
    {
        if (_subscribed)
        {
            return;
        }

        Terminal.OutputReceived += OnTerminalOutput;
        Terminal.ProcessExited += OnTerminalExited;
        _subscribed = true;
    }

    private void UnsubscribeTerminal()
    {
        if (!_subscribed)
        {
            return;
        }

        Terminal.OutputReceived -= OnTerminalOutput;
        Terminal.ProcessExited -= OnTerminalExited;
        _subscribed = false;
    }

    private async Task DisposeBridgeAsync()
    {
        var bridge = _bridge;
        _bridge = null;
        if (bridge is not null)
        {
            await bridge.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void OnTerminalOutput(object? sender, ReadOnlyMemory<byte> output)
    {
        _parser.Process(output.Span);
        if (_transientPassword is not null
            && Interlocked.CompareExchange(ref _passwordAttempted, 0, 0) == 0
            && ContainsPasswordPrompt(output.Span))
        {
            _ = SendTransientPasswordAsync();
        }
    }

    private void OnTerminalExited(object? sender, int exitCode)
    {
        if (_state == SessionState.Disconnecting)
        {
            SetState(SessionState.Disconnected);
            return;
        }

        SetState(exitCode == 0 ? SessionState.Disconnected : SessionState.Failed);
        _ = DisposeBridgeAfterExitAsync();
    }

    private async Task DisposeBridgeAfterExitAsync()
    {
        try
        {
            await DisposeBridgeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"SSH proxy bridge cleanup failed: {exception.GetType().Name}.");
        }
    }

    private void SetState(SessionState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        StateChanged?.Invoke(this, state);
    }

    private bool ContainsPasswordPrompt(ReadOnlySpan<byte> output)
    {
        var text = Encoding.UTF8.GetString(output);
        lock (_promptLock)
        {
            _promptTail += text;
            if (_promptTail.Length > 256)
            {
                _promptTail = _promptTail[^256..];
            }

            return _promptTail.Contains("password:", StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task SendTransientPasswordAsync()
    {
        if (Interlocked.Exchange(ref _passwordAttempted, 1) != 0)
        {
            return;
        }

        var password = Interlocked.Exchange(ref _transientPassword, null);
        if (password is null)
        {
            return;
        }

        try
        {
            await Terminal.WriteAsync(Encoding.UTF8.GetBytes(password), CancellationToken.None).ConfigureAwait(false);
            await Terminal.WriteAsync("\r"u8.ToArray(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Transient SSH password could not be written: {exception.GetType().Name}.");
        }
    }

}
