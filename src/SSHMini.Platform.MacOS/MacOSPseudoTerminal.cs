using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.MacOS;

/// <summary>Runs an interactive process through a macOS pseudo terminal created with <c>forkpty</c>.</summary>
public sealed class MacOSPseudoTerminal : IPseudoTerminal
{
    private const int BufferSize = 16 * 1024;
    private const int SigTerm = 15;
    private const int SigKill = 9;
    private const int Eintr = 4;
    private const int Esrch = 3;
    private static readonly TimeSpan GracefulExitTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TerminationTimeout = TimeSpan.FromSeconds(2);

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private FileStream? _readStream;
    private FileStream? _writeStream;
    private CancellationTokenSource? _readCancellation;
    private Task? _readTask;
    private Task? _exitTask;
    private int? _processId;
    private bool _isRunning;
    private bool _disposed;

    public event EventHandler<ReadOnlyMemory<byte>>? OutputReceived;

    public event EventHandler<int>? ProcessExited;

    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _isRunning;
            }
        }
    }

    public int? ProcessId
    {
        get
        {
            lock (_stateLock)
            {
                return _processId;
            }
        }
    }

    public Task StartAsync(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        string? workingDirectory,
        TerminalSize initialSize,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacOSPseudoTerminal can only run on macOS.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateSize(initialSize);

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning || _processId.HasValue)
            {
                throw new InvalidOperationException("The pseudo terminal has already been started.");
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            throw new DirectoryNotFoundException($"Working directory '{workingDirectory}' does not exist.");
        }

        var effectiveEnvironment = CreateEffectiveEnvironment(environment);
        var resolvedExecutable = ResolveExecutable(executable, effectiveEnvironment);
        using var invocation = new NativeInvocation(resolvedExecutable, arguments, effectiveEnvironment, workingDirectory);

        var processId = NativeMethods.SpawnPty(
            out var masterDescriptor,
            invocation.Executable,
            invocation.Arguments,
            invocation.Environment,
            invocation.WorkingDirectory,
            checked((ushort)initialSize.Rows),
            checked((ushort)initialSize.Columns),
            checked((ushort)initialSize.PixelWidth),
            checked((ushort)initialSize.PixelHeight));

        if (processId < 0)
        {
            throw CreateNativeFailure("spawn PTY");
        }

        InitializeParentStreams(processId, masterDescriptor);
        return Task.CompletedTask;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        if (data.IsEmpty)
        {
            return;
        }

        FileStream stream;
        lock (_stateLock)
        {
            if (_writeStream is null)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                throw new InvalidOperationException("The pseudo terminal is not running.");
            }

            if (!_isRunning)
            {
                throw new InvalidOperationException("The pseudo terminal is not running.");
            }

            stream = _writeStream;
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Resize(TerminalSize size)
    {
        ValidateSize(size);

        FileStream? stream;
        lock (_stateLock)
        {
            stream = _isRunning ? _readStream : null;
        }

        if (stream is null || stream.SafeFileHandle.IsInvalid)
        {
            return;
        }

        var descriptor = checked((int)stream.SafeFileHandle.DangerousGetHandle());
        if (NativeMethods.ResizePty(
                descriptor,
                checked((ushort)size.Rows),
                checked((ushort)size.Columns),
                checked((ushort)size.PixelWidth),
                checked((ushort)size.PixelHeight)) != 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != Esrch)
            {
                Trace.TraceWarning($"PTY resize failed with errno {error}.");
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        int? processId;
        Task? exitTask;
        lock (_stateLock)
        {
            processId = _processId;
            exitTask = _exitTask;
        }

        if (!processId.HasValue || exitTask is null)
        {
            await ReleaseStreamsAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            try
            {
                await WriteAsync("exit\r"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The slave may have closed before the graceful request was sent.
            }
            catch (InvalidOperationException)
            {
                // A natural child exit races with shutdown without requiring escalation.
            }

            if (!await WaitForExitAsync(exitTask, GracefulExitTimeout, cancellationToken).ConfigureAwait(false))
            {
                TerminateProcessGroup(processId.Value, SigTerm);

                if (!await WaitForExitAsync(exitTask, TerminationTimeout, cancellationToken).ConfigureAwait(false))
                {
                    TerminateProcessGroup(processId.Value, SigKill);
                    await exitTask.ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            TerminateProcessGroup(processId.Value, SigKill);
            await exitTask.ConfigureAwait(false);
            throw;
        }
        catch
        {
            TerminateProcessGroup(processId.Value, SigKill);
            await exitTask.ConfigureAwait(false);
            throw;
        }
        finally
        {
            await ReleaseStreamsAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await ReleaseStreamsAsync().ConfigureAwait(false);
            _writeLock.Dispose();
        }
    }

    private void InitializeParentStreams(int processId, int masterDescriptor)
    {
        FileStream? readStream = null;
        FileStream? writeStream = null;

        try
        {
            var duplicateDescriptor = NativeMethods.Duplicate(masterDescriptor);
            if (duplicateDescriptor < 0)
            {
                var error = Marshal.GetLastPInvokeError();
                NativeMethods.Close(masterDescriptor);
                throw CreateNativeFailure("dup", error);
            }

            readStream = CreateAsyncStream(masterDescriptor, FileAccess.Read);
            writeStream = CreateAsyncStream(duplicateDescriptor, FileAccess.Write);
            var readCancellation = new CancellationTokenSource();

            lock (_stateLock)
            {
                _readStream = readStream;
                _writeStream = writeStream;
                _readCancellation = readCancellation;
                _processId = processId;
                _isRunning = true;
                _readTask = ReadOutputAsync(readStream, readCancellation.Token);
                _exitTask = WatchProcessExitAsync(processId);
            }

            readStream = null;
            writeStream = null;
        }
        catch
        {
            readStream?.Dispose();
            writeStream?.Dispose();
            TerminateProcessGroup(processId, SigKill);
            WaitForChildExit(processId);
            throw;
        }
    }

    private async Task ReadOutputAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                int read;
                try
                {
                    read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (IOException exception) when (cancellationToken.IsCancellationRequested || !IsRunning)
                {
                    Trace.TraceInformation($"PTY output closed: {exception.GetType().Name}.");
                    break;
                }

                if (read == 0)
                {
                    break;
                }

                var output = buffer.AsMemory(0, read).ToArray();
                RaiseOutput(output);
            }
        }
        catch (IOException exception)
        {
            // macOS PTY masters report EIO instead of EOF when the slave exits.
            Trace.TraceInformation($"PTY output ended: {exception.Message}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private Task WatchProcessExitAsync(int processId) => Task.Run(() =>
    {
        var exitCode = WaitForChildExit(processId);
        var shouldRaise = false;

        lock (_stateLock)
        {
            if (_processId == processId)
            {
                _isRunning = false;
                _processId = null;
                shouldRaise = true;
            }
        }

        if (shouldRaise)
        {
            try
            {
                ProcessExited?.Invoke(this, exitCode);
            }
            catch (Exception exception)
            {
                Trace.TraceError($"PTY process-exit observer failed: {exception.GetType().Name}.");
            }
        }
    });

    private void RaiseOutput(ReadOnlyMemory<byte> output)
    {
        try
        {
            OutputReceived?.Invoke(this, output);
        }
        catch (Exception exception)
        {
            Trace.TraceError($"PTY output observer failed: {exception.GetType().Name}.");
        }
    }

    private static FileStream CreateAsyncStream(int descriptor, FileAccess access) =>
        new(new SafeFileHandle((IntPtr)descriptor, ownsHandle: true), access, BufferSize, isAsync: false);

    private static Dictionary<string, string> CreateEffectiveEnvironment(IReadOnlyDictionary<string, string?> overrides)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                environment[key] = value;
            }
        }

        foreach (var (key, value) in overrides)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            if (value is null)
            {
                environment.Remove(key);
            }
            else
            {
                environment[key] = value;
            }
        }

        environment.TryAdd("TERM", "xterm-256color");
        return environment;
    }

    private static string ResolveExecutable(string executable, IReadOnlyDictionary<string, string> environment)
    {
        if (Path.IsPathFullyQualified(executable))
        {
            return executable;
        }

        if (environment.TryGetValue("PATH", out var path))
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(directory, executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException($"Executable '{executable}' could not be resolved from PATH.", executable);
    }

    private static async Task<bool> WaitForExitAsync(Task exitTask, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var timeoutTask = Task.Delay(timeout, cancellationToken);
        var completed = await Task.WhenAny(exitTask, timeoutTask).ConfigureAwait(false);
        if (completed == exitTask)
        {
            await exitTask.ConfigureAwait(false);
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return false;
    }

    private static void TerminateProcessGroup(int processId, int signal)
    {
        if (NativeMethods.Kill(-processId, signal) == 0)
        {
            return;
        }

        var error = Marshal.GetLastPInvokeError();
        if (error != Esrch)
        {
            NativeMethods.Kill(processId, signal);
        }
    }

    private static int WaitForChildExit(int processId)
    {
        int waitResult;
        int status;
        do
        {
            waitResult = NativeMethods.WaitPid(processId, out status, 0);
        }
        while (waitResult < 0 && Marshal.GetLastPInvokeError() == Eintr);

        if (waitResult < 0)
        {
            Trace.TraceError($"waitpid failed with errno {Marshal.GetLastPInvokeError()}.");
            return -1;
        }

        if ((status & 0x7f) == 0)
        {
            return (status >> 8) & 0xff;
        }

        return 128 + (status & 0x7f);
    }

    private static void ValidateSize(TerminalSize size)
    {
        if (size.Columns <= 0
            || size.Rows <= 0
            || size.Columns > ushort.MaxValue
            || size.Rows > ushort.MaxValue
            || size.PixelWidth is < 0 or > ushort.MaxValue
            || size.PixelHeight is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Terminal dimensions must fit within an unsigned 16-bit value.");
        }
    }

    private static IOException CreateNativeFailure(string operation, int? error = null)
    {
        var errorCode = error ?? Marshal.GetLastPInvokeError();
        return new IOException($"{operation} failed with errno {errorCode}: {new Win32Exception(errorCode).Message}");
    }

    private async Task ReleaseStreamsAsync()
    {
        FileStream? readStream;
        FileStream? writeStream;
        CancellationTokenSource? cancellation;
        Task? readTask;

        lock (_stateLock)
        {
            readStream = _readStream;
            writeStream = _writeStream;
            cancellation = _readCancellation;
            readTask = _readTask;
            _readStream = null;
            _writeStream = null;
            _readCancellation = null;
            _readTask = null;
        }

        cancellation?.Cancel();
        writeStream?.Dispose();
        readStream?.Dispose();

        if (readTask is not null)
        {
            try
            {
                await readTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The read loop is cancelled as part of normal PTY teardown.
            }
        }

        cancellation?.Dispose();
    }

    private sealed class NativeInvocation : IDisposable
    {
        private readonly List<IntPtr> _strings = [];
        private bool _disposed;

        public NativeInvocation(
            string executable,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string> environment,
            string? workingDirectory)
        {
            Executable = AllocateString(executable);
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? IntPtr.Zero : AllocateString(workingDirectory);
            Arguments = AllocateArray([executable, .. arguments]);
            Environment = AllocateArray(environment.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => $"{pair.Key}={pair.Value}"));
        }

        public IntPtr Executable { get; }

        public IntPtr Arguments { get; }

        public IntPtr Environment { get; }

        public IntPtr WorkingDirectory { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var pointer in _strings)
            {
                Marshal.FreeCoTaskMem(pointer);
            }

            if (Arguments != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(Arguments);
            }

            if (Environment != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(Environment);
            }
        }

        private IntPtr AllocateArray(IEnumerable<string> values)
        {
            var pointers = values.Select(AllocateString).ToList();
            var array = Marshal.AllocHGlobal(checked((pointers.Count + 1) * IntPtr.Size));
            for (var index = 0; index < pointers.Count; index++)
            {
                Marshal.WriteIntPtr(array, index * IntPtr.Size, pointers[index]);
            }

            Marshal.WriteIntPtr(array, pointers.Count * IntPtr.Size, IntPtr.Zero);
            return array;
        }

        private IntPtr AllocateString(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var pointer = Marshal.StringToCoTaskMemUTF8(value);
            _strings.Add(pointer);
            return pointer;
        }
    }

    private static class NativeMethods
    {
        [DllImport("libsshmini_pty.dylib", EntryPoint = "sshmini_spawnpty", SetLastError = true)]
        internal static extern int SpawnPty(
            out int master,
            IntPtr executable,
            IntPtr arguments,
            IntPtr environment,
            IntPtr workingDirectory,
            ushort rows,
            ushort columns,
            ushort pixelWidth,
            ushort pixelHeight);

        [DllImport("libsshmini_pty.dylib", EntryPoint = "sshmini_resizepty", SetLastError = true)]
        internal static extern int ResizePty(
            int descriptor,
            ushort rows,
            ushort columns,
            ushort pixelWidth,
            ushort pixelHeight);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "waitpid", SetLastError = true)]
        internal static extern int WaitPid(int processId, out int status, int options);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "kill", SetLastError = true)]
        internal static extern int Kill(int processId, int signal);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dup", SetLastError = true)]
        internal static extern int Duplicate(int descriptor);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "close", SetLastError = true)]
        internal static extern int Close(int descriptor);

    }
}
