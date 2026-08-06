using SSHMini.Core.Models;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.Core.Services;

/// <summary>Owns one interactive scp process, its terminal screen, and its lifecycle.</summary>
public sealed class ScpTransferTask : IAsyncDisposable
{
    private readonly ScpCommandBuilder _commandBuilder;
    private readonly VtParser _parser;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _stateLock = new();
    private bool _subscribed;
    private bool _disposed;
    private int _cancelRequested;
    private ProxyBridge? _bridge;
    private ScpTransferState _state = ScpTransferState.Waiting;

    public ScpTransferTask(
        ServerProfile profile,
        IPseudoTerminal terminal,
        string scpExecutable,
        ScpCommandBuilder? commandBuilder = null,
        TerminalScreen? screen = null)
    {
        Profile = profile?.Clone() ?? throw new ArgumentNullException(nameof(profile));
        Terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        ScpExecutable = string.IsNullOrWhiteSpace(scpExecutable)
            ? throw new ArgumentException("An scp executable is required.", nameof(scpExecutable))
            : scpExecutable;
        _commandBuilder = commandBuilder ?? new ScpCommandBuilder();
        Screen = screen ?? new TerminalScreen();
        _parser = new VtParser(Screen);
    }

    public ServerProfile Profile { get; }

    public string ScpExecutable { get; }

    public IPseudoTerminal Terminal { get; }

    public TerminalScreen Screen { get; }

    public ScpTransferState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    public event EventHandler<ScpTransferState>? StateChanged;

    public async Task StartAsync(ScpTransferRequest transfer, CancellationToken cancellationToken)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (State != ScpTransferState.Waiting)
            {
                throw new InvalidOperationException("The scp transfer has already been started.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var effectiveTransfer = transfer;
            _bridge = await ProxyBridge.StartIfNeededAsync(transfer.Proxy, cancellationToken).ConfigureAwait(false);
            if (_bridge is not null)
            {
                effectiveTransfer = transfer with { Proxy = _bridge.LocalNetwork };
            }

            var command = _commandBuilder.Build(Profile, ScpExecutable, effectiveTransfer);
            SubscribeTerminal();
            SetState(ScpTransferState.Transferring);

            try
            {
                await Terminal.StartAsync(
                    command.Executable,
                    command.Arguments,
                    new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
                    workingDirectory: null,
                    new TerminalSize(Screen.Columns, Screen.Rows, 0, 0),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref _cancelRequested, 1);
                await StopTerminalAsync().ConfigureAwait(false);
                UnsubscribeTerminal();
                await DisposeBridgeAsync().ConfigureAwait(false);
                SetState(ScpTransferState.Canceled);
                throw;
            }
            catch
            {
                await StopTerminalAsync().ConfigureAwait(false);
                UnsubscribeTerminal();
                await DisposeBridgeAsync().ConfigureAwait(false);
                SetState(ScpTransferState.Failed);
                throw;
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task CancelAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (State is ScpTransferState.Completed or ScpTransferState.Canceled or ScpTransferState.Failed)
            {
                return;
            }

            Interlocked.Exchange(ref _cancelRequested, 1);
            try
            {
                await Terminal.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                UnsubscribeTerminal();
                await DisposeBridgeAsync().ConfigureAwait(false);
                SetState(ScpTransferState.Canceled);
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (State != ScpTransferState.Transferring)
        {
            throw new InvalidOperationException("The scp transfer is not accepting terminal input.");
        }

        return Terminal.WriteAsync(input, cancellationToken);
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
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (State is ScpTransferState.Waiting or ScpTransferState.Transferring)
                {
                    Interlocked.Exchange(ref _cancelRequested, 1);
                    try
                    {
                        await Terminal.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    finally
                    {
                        SetState(ScpTransferState.Canceled);
                    }
                }
                else
                {
                    await Terminal.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                UnsubscribeTerminal();
                await DisposeBridgeAsync().ConfigureAwait(false);
                await Terminal.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StopTerminalAsync()
    {
        try
        {
            await Terminal.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // The original startup exception provides the actionable failure.
        }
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

    private void OnTerminalOutput(object? sender, ReadOnlyMemory<byte> output) => _parser.Process(output.Span);

    private void OnTerminalExited(object? sender, int exitCode)
    {
        SetState(Volatile.Read(ref _cancelRequested) != 0
            ? ScpTransferState.Canceled
            : exitCode == 0 ? ScpTransferState.Completed : ScpTransferState.Failed);
    }

    private void SetState(ScpTransferState state)
    {
        EventHandler<ScpTransferState>? handler;
        lock (_stateLock)
        {
            if (_state == state)
            {
                return;
            }

            _state = state;
            handler = StateChanged;
        }

        handler?.Invoke(this, state);
    }
}
