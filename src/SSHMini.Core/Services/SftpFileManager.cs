using System.Text;
using SSHMini.Core.Models;
using SSHMini.Platform.Abstractions;

namespace SSHMini.Core.Services;

/// <summary>Owns one on-demand interactive system-sftp connection for a terminal workspace.</summary>
public sealed class SftpFileManager : IAsyncDisposable
{
    private const string Prompt = "sftp> ";
    private readonly IPseudoTerminalFactory _terminalFactory;
    private readonly SftpCommandBuilder _commandBuilder;
    private readonly SftpListingParser _listingParser;
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly object _outputLock = new();
    private readonly StringBuilder _promptTail = new();
    private readonly StringBuilder _commandOutput = new();
    private readonly ServerProfile _profile;
    private readonly string _sftpExecutable;
    private readonly ResolvedProxy? _proxy;
    private IPseudoTerminal? _terminal;
    private ProxyBridge? _bridge;
    private TaskCompletionSource<bool>? _connectionCompletion;
    private TaskCompletionSource<string>? _commandCompletion;
    private readonly string? _password;
    private bool _passwordAttempted;
    private bool _connected;
    private bool _disposed;

    public SftpFileManager(
        ServerProfile profile,
        IPseudoTerminalFactory terminalFactory,
        string sftpExecutable,
        ResolvedProxy? proxy = null,
        string? transientPassword = null,
        SftpCommandBuilder? commandBuilder = null,
        SftpListingParser? listingParser = null)
    {
        _profile = profile?.Clone() ?? throw new ArgumentNullException(nameof(profile));
        _terminalFactory = terminalFactory ?? throw new ArgumentNullException(nameof(terminalFactory));
        _sftpExecutable = string.IsNullOrWhiteSpace(sftpExecutable)
            ? throw new ArgumentException("An sftp executable is required.", nameof(sftpExecutable))
            : sftpExecutable;
        _proxy = proxy;
        _password = string.IsNullOrWhiteSpace(transientPassword) ? _profile.Password : transientPassword;
        _commandBuilder = commandBuilder ?? new SftpCommandBuilder();
        _listingParser = listingParser ?? new SftpListingParser();
    }

    public bool IsConnected => _connected;

    public async Task<IReadOnlyList<SftpDirectoryEntry>> ListDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        ValidateRemotePath(path);
        var output = await ExecuteCommandAsync($"ls -la {Quote(path)}", cancellationToken).ConfigureAwait(false);
        ThrowIfSftpFailed(output);
        return _listingParser.Parse(output);
    }

    public async Task UploadAsync(string localPath, string remoteDirectory, CancellationToken cancellationToken)
    {
        ValidateLocalPath(localPath);
        ValidateRemotePath(remoteDirectory);
        if (!File.Exists(localPath))
        {
            throw new FileNotFoundException("The local file does not exist.", localPath);
        }

        var output = await ExecuteCommandAsync($"put -p {Quote(localPath)} {Quote(remoteDirectory)}", cancellationToken).ConfigureAwait(false);
        ThrowIfSftpFailed(output);
    }

    public async Task DownloadAsync(string remotePath, string localPath, CancellationToken cancellationToken)
    {
        ValidateRemotePath(remotePath);
        ValidateLocalPath(localPath);
        var output = await ExecuteCommandAsync($"get -p {Quote(remotePath)} {Quote(localPath)}", cancellationToken).ConfigureAwait(false);
        ThrowIfSftpFailed(output);
    }

    public async Task DeleteFileAsync(string remotePath, CancellationToken cancellationToken)
    {
        ValidateRemotePath(remotePath);
        var output = await ExecuteCommandAsync($"rm {Quote(remotePath)}", cancellationToken).ConfigureAwait(false);
        ThrowIfSftpFailed(output);
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CloseCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _operationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _operationLock.Release();
            _operationLock.Dispose();
        }
    }

    private async Task<string> ExecuteCommandAsync(string command, CancellationToken cancellationToken)
    {
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_terminal is null || !_connected)
            {
                throw new InvalidOperationException("The SFTP connection is unavailable.");
            }

            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_outputLock)
            {
                _commandOutput.Clear();
                _commandCompletion = completion;
            }

            try
            {
                await _terminal.WriteAsync(Encoding.UTF8.GetBytes(command), cancellationToken).ConfigureAwait(false);
                await _terminal.WriteAsync("\r"u8.ToArray(), cancellationToken).ConfigureAwait(false);
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (_outputLock)
                {
                    if (ReferenceEquals(_commandCompletion, completion))
                    {
                        _commandCompletion = null;
                    }
                }
            }
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connected)
        {
            return;
        }

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connected)
            {
                return;
            }

            if (_terminal is not null)
            {
                await CloseCoreAsync().ConfigureAwait(false);
            }

            var terminal = _terminalFactory.Create();
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _passwordAttempted = false;
            _terminal = terminal;
            _connectionCompletion = completion;
            terminal.OutputReceived += OnTerminalOutput;
            terminal.ProcessExited += OnTerminalExited;
            try
            {
                var effectiveProxy = _proxy;
                _bridge = await ProxyBridge.StartIfNeededAsync(effectiveProxy, cancellationToken).ConfigureAwait(false);
                if (_bridge is not null)
                {
                    effectiveProxy = _bridge.LocalNetwork;
                }

                var command = _commandBuilder.Build(_profile, _sftpExecutable, effectiveProxy);
                await terminal.StartAsync(
                    command.Executable,
                    command.Arguments,
                    new Dictionary<string, string?> { ["TERM"] = "dumb" },
                    workingDirectory: null,
                    new TerminalSize(120, 40, 0, 0),
                    cancellationToken).ConfigureAwait(false);
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await CloseCoreAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                _connectionCompletion = null;
            }
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task CloseCoreAsync()
    {
        var terminal = _terminal;
        _terminal = null;
        _connected = false;
        lock (_outputLock)
        {
            _connectionCompletion?.TrySetException(new InvalidOperationException("The SFTP connection was closed."));
            _commandCompletion?.TrySetException(new InvalidOperationException("The SFTP connection was closed."));
            _connectionCompletion = null;
            _commandCompletion = null;
            _commandOutput.Clear();
            _promptTail.Clear();
        }

        try
        {
            if (terminal is not null)
            {
                terminal.OutputReceived -= OnTerminalOutput;
                terminal.ProcessExited -= OnTerminalExited;
                try
                {
                    await terminal.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    await terminal.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            var bridge = _bridge;
            _bridge = null;
            if (bridge is not null)
            {
                await bridge.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private void OnTerminalOutput(object? sender, ReadOnlyMemory<byte> output)
    {
        var text = Encoding.UTF8.GetString(output.Span);
        Task? passwordTask = null;
        lock (_outputLock)
        {
            _promptTail.Append(text);
            if (_promptTail.Length > 512)
            {
                _promptTail.Remove(0, _promptTail.Length - 512);
            }

            if (_password is not null
                && !_passwordAttempted
                && _promptTail.ToString().Contains("password:", StringComparison.OrdinalIgnoreCase))
            {
                _passwordAttempted = true;
                passwordTask = SendTransientPasswordAsync();
            }

            if (_commandCompletion is { } commandCompletion)
            {
                _commandOutput.Append(text);
                if (_commandOutput.ToString().Contains(Prompt, StringComparison.Ordinal))
                {
                    _commandCompletion = null;
                    commandCompletion.TrySetResult(_commandOutput.ToString());
                }
            }
            else if (!_connected && _promptTail.ToString().Contains(Prompt, StringComparison.Ordinal))
            {
                _connected = true;
                _connectionCompletion?.TrySetResult(true);
            }
        }

        _ = passwordTask;
    }

    private void OnTerminalExited(object? sender, int exitCode)
    {
        lock (_outputLock)
        {
            _connected = false;
            var exception = new InvalidOperationException($"The SFTP process exited with code {exitCode}.");
            _connectionCompletion?.TrySetException(exception);
            _commandCompletion?.TrySetException(exception);
            _connectionCompletion = null;
            _commandCompletion = null;
        }

        _ = CloseAfterExitAsync(sender as IPseudoTerminal);
    }

    private async Task CloseAfterExitAsync(IPseudoTerminal? exitedTerminal)
    {
        try
        {
            await _operationLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (exitedTerminal is not null && ReferenceEquals(_terminal, exitedTerminal))
                {
                    await CloseCoreAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                _operationLock.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Disposal won the race with the process-exit callback.
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"SFTP process-exit cleanup failed: {exception.GetType().Name}.");
        }
    }

    private async Task SendTransientPasswordAsync()
    {
        var password = _password;
        if (password is null || _terminal is null)
        {
            return;
        }

        try
        {
            await _terminal.WriteAsync(Encoding.UTF8.GetBytes(password), CancellationToken.None).ConfigureAwait(false);
            await _terminal.WriteAsync("\r"u8.ToArray(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Transient SFTP password could not be written: {exception.GetType().Name}.");
        }
    }

    private static string Quote(string value) => $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static void ValidateLocalPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.IndexOf('\0') >= 0 || path.Contains('\n') || path.Contains('\r'))
        {
            throw new ArgumentException("Local paths cannot contain control characters.", nameof(path));
        }
    }

    private static void ValidateRemotePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.IndexOf('\0') >= 0 || path.Contains('\n') || path.Contains('\r'))
        {
            throw new ArgumentException("Remote paths cannot contain control characters.", nameof(path));
        }
    }

    private static void ThrowIfSftpFailed(string output)
    {
        if (output.Contains("Couldn't", StringComparison.OrdinalIgnoreCase)
            || output.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
            || output.Contains("No such file", StringComparison.OrdinalIgnoreCase)
            || output.Contains("Failure", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("SFTP 操作失败。请检查远程路径、权限和连接状态。");
        }
    }
}
