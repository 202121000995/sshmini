using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.Windows;

/// <summary>Runs an interactive process through a Windows ConPTY pseudo console.</summary>
public sealed class WindowsPseudoTerminal : IPseudoTerminal
{
    private const int BufferSize = 16 * 1024;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint HandleFlagInherit = 0x00000001;
    private const int Infinite = -1;
    private const IntPtr ProcThreadAttributePseudoConsole = (IntPtr)0x00020016;
    private static readonly TimeSpan GracefulExitTimeout = TimeSpan.FromSeconds(2);

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private FileStream? _inputStream;
    private FileStream? _outputStream;
    private CancellationTokenSource? _readCancellation;
    private Task? _readTask;
    private Task? _exitTask;
    private SafeWin32Handle? _process;
    private SafeWin32Handle? _job;
    private IntPtr _pseudoConsole;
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
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WindowsPseudoTerminal can only run on Windows.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateSize(initialSize);

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning || _process is not null)
            {
                throw new InvalidOperationException("The pseudo terminal has already been started.");
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            throw new DirectoryNotFoundException($"Working directory '{workingDirectory}' does not exist.");
        }

        StartProcess(executable, arguments, environment, workingDirectory, initialSize);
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
            if (_inputStream is null)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                throw new InvalidOperationException("The pseudo terminal is not running.");
            }

            if (!_isRunning)
            {
                throw new InvalidOperationException("The pseudo terminal is not running.");
            }

            stream = _inputStream;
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

        IntPtr pseudoConsole;
        lock (_stateLock)
        {
            pseudoConsole = _isRunning ? _pseudoConsole : IntPtr.Zero;
        }

        if (pseudoConsole == IntPtr.Zero)
        {
            return;
        }

        var result = NativeMethods.ResizePseudoConsole(pseudoConsole, new Coord((short)size.Columns, (short)size.Rows));
        if (result != 0)
        {
            Trace.TraceWarning($"ConPTY resize failed with HRESULT 0x{result:X8}.");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        SafeWin32Handle? process;
        SafeWin32Handle? job;
        Task? exitTask;
        lock (_stateLock)
        {
            process = _process;
            job = _job;
            exitTask = _exitTask;
        }

        if (process is null || exitTask is null)
        {
            await ReleaseResourcesAsync().ConfigureAwait(false);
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
                // The ConPTY input pipe can close before shutdown starts.
            }
            catch (InvalidOperationException)
            {
                // A natural exit races with shutdown without requiring escalation.
            }

            if (!await WaitForExitAsync(exitTask, GracefulExitTimeout, cancellationToken).ConfigureAwait(false))
            {
                TerminateJob(job);
                await exitTask.ConfigureAwait(false);
            }
        }
        catch
        {
            TerminateJob(job);
            await exitTask.ConfigureAwait(false);
            throw;
        }
        finally
        {
            await ReleaseResourcesAsync().ConfigureAwait(false);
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
            await ReleaseResourcesAsync().ConfigureAwait(false);
            _writeLock.Dispose();
        }
    }

    private void StartProcess(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        string? workingDirectory,
        TerminalSize initialSize)
    {
        SafeFileHandle? childInput = null;
        SafeFileHandle? parentInput = null;
        SafeFileHandle? parentOutput = null;
        SafeFileHandle? childOutput = null;
        SafeWin32Handle? process = null;
        SafeWin32Handle? job = null;
        FileStream? inputStream = null;
        FileStream? outputStream = null;
        IntPtr pseudoConsole = IntPtr.Zero;

        try
        {
            CreatePipePair(out childInput, out parentInput);
            CreatePipePair(out parentOutput, out childOutput);
            ClearInheritance(parentInput);
            ClearInheritance(parentOutput);

            ThrowIfFailed(NativeMethods.CreatePseudoConsole(
                new Coord((short)initialSize.Columns, (short)initialSize.Rows),
                childInput.DangerousGetHandle(),
                childOutput.DangerousGetHandle(),
                0,
                out pseudoConsole), "CreatePseudoConsole");

            // ConPTY owns the child ends once it has been created.
            childInput.Dispose();
            childInput = null;
            childOutput.Dispose();
            childOutput = null;

            using var attributes = new ProcThreadAttributeList(pseudoConsole);
            using var nativeEnvironment = new NativeEnvironment(CreateEffectiveEnvironment(environment));
            var startupInfo = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    cb = Marshal.SizeOf<StartupInfoEx>()
                },
                lpAttributeList = attributes.Pointer
            };
            var commandLine = new System.Text.StringBuilder(BuildCommandLine(executable, arguments));
            if (!NativeMethods.CreateProcess(
                    null,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateNewProcessGroup,
                    nativeEnvironment.Pointer,
                    workingDirectory,
                    ref startupInfo,
                    out var processInformation))
            {
                throw CreateNativeFailure("CreateProcess");
            }

            process = new SafeWin32Handle(processInformation.hProcess, ownsHandle: true);
            NativeMethods.CloseHandle(processInformation.hThread);
            job = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            if (job.IsInvalid)
            {
                job.Dispose();
                throw CreateNativeFailure("CreateJobObject");
            }

            if (!NativeMethods.AssignProcessToJobObject(job, process))
            {
                throw CreateNativeFailure("AssignProcessToJobObject");
            }

            inputStream = new FileStream(parentInput, FileAccess.Write, BufferSize, isAsync: false);
            parentInput = null;
            outputStream = new FileStream(parentOutput, FileAccess.Read, BufferSize, isAsync: false);
            parentOutput = null;
            var readCancellation = new CancellationTokenSource();
            var processId = unchecked((int)processInformation.dwProcessId);
            var processToWatch = process;

            lock (_stateLock)
            {
                _inputStream = inputStream;
                _outputStream = outputStream;
                _readCancellation = readCancellation;
                _process = process;
                _job = job;
                _pseudoConsole = pseudoConsole;
                _processId = processId;
                _isRunning = true;
                _readTask = ReadOutputAsync(outputStream, readCancellation.Token);
                _exitTask = Task.Run(() => WatchProcessExitAsync(processToWatch, processId));
            }

            inputStream = null;
            outputStream = null;
            process = null;
            job = null;
            pseudoConsole = IntPtr.Zero;
        }
        catch
        {
            inputStream?.Dispose();
            outputStream?.Dispose();
            if (job is not null && !job.IsInvalid)
            {
                TerminateJob(job);
            }
            else if (process is not null && !process.IsInvalid)
            {
                NativeMethods.TerminateProcess(process, 1);
            }

            process?.Dispose();
            job?.Dispose();
            if (pseudoConsole != IntPtr.Zero)
            {
                NativeMethods.ClosePseudoConsole(pseudoConsole);
            }

            throw;
        }
        finally
        {
            childInput?.Dispose();
            parentInput?.Dispose();
            parentOutput?.Dispose();
            childOutput?.Dispose();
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
                    Trace.TraceInformation($"ConPTY output closed: {exception.GetType().Name}.");
                    break;
                }

                if (read == 0)
                {
                    break;
                }

                RaiseOutput(buffer.AsMemory(0, read).ToArray());
            }
        }
        catch (IOException exception)
        {
            Trace.TraceInformation($"ConPTY output ended: {exception.Message}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task WatchProcessExitAsync(SafeWin32Handle process, int processId)
    {
        var waitResult = NativeMethods.WaitForSingleObject(process, Infinite);
        var exitCode = -1;
        if (waitResult == 0 && NativeMethods.GetExitCodeProcess(process, out var nativeExitCode))
        {
            exitCode = unchecked((int)nativeExitCode);
        }
        else if (waitResult != 0)
        {
            Trace.TraceError($"Waiting for ConPTY child process failed with result {waitResult}.");
        }

        IntPtr pseudoConsole = IntPtr.Zero;
        Task? readTask = null;
        lock (_stateLock)
        {
            if (_processId == processId)
            {
                _isRunning = false;
                _processId = null;
                readTask = _readTask;
                pseudoConsole = _pseudoConsole;
                _pseudoConsole = IntPtr.Zero;
            }
        }

        if (pseudoConsole != IntPtr.Zero)
        {
            NativeMethods.ClosePseudoConsole(pseudoConsole);
        }

        if (readTask is not null)
        {
            try
            {
                await readTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Terminal shutdown can race with natural process exit.
            }
        }

        await ReleaseResourcesAsync().ConfigureAwait(false);
        try
        {
            ProcessExited?.Invoke(this, exitCode);
        }
        catch (Exception exception)
        {
            Trace.TraceError($"ConPTY process-exit observer failed: {exception.GetType().Name}.");
        }
    }

    private void RaiseOutput(ReadOnlyMemory<byte> output)
    {
        try
        {
            OutputReceived?.Invoke(this, output);
        }
        catch (Exception exception)
        {
            Trace.TraceError($"ConPTY output observer failed: {exception.GetType().Name}.");
        }
    }

    private async Task ReleaseResourcesAsync()
    {
        FileStream? inputStream;
        FileStream? outputStream;
        CancellationTokenSource? cancellation;
        Task? readTask;
        SafeWin32Handle? process;
        SafeWin32Handle? job;
        IntPtr pseudoConsole;

        lock (_stateLock)
        {
            inputStream = _inputStream;
            outputStream = _outputStream;
            cancellation = _readCancellation;
            readTask = _readTask;
            process = _process;
            job = _job;
            pseudoConsole = _pseudoConsole;
            _inputStream = null;
            _outputStream = null;
            _readCancellation = null;
            _readTask = null;
            _process = null;
            _job = null;
            _pseudoConsole = IntPtr.Zero;
        }

        cancellation?.Cancel();
        inputStream?.Dispose();
        outputStream?.Dispose();
        if (pseudoConsole != IntPtr.Zero)
        {
            NativeMethods.ClosePseudoConsole(pseudoConsole);
        }

        if (readTask is not null)
        {
            try
            {
                await readTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The read loop is cancelled as part of normal teardown.
            }
        }

        cancellation?.Dispose();
        process?.Dispose();
        job?.Dispose();
    }

    private static Dictionary<string, string> CreateEffectiveEnvironment(IReadOnlyDictionary<string, string?> overrides)
    {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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
            if (key.Contains('=') || key.Contains('\0'))
            {
                throw new ArgumentException("Environment variable names cannot contain '=' or NUL characters.", nameof(overrides));
            }

            if (value is null)
            {
                environment.Remove(key);
            }
            else
            {
                if (value.Contains('\0'))
                {
                    throw new ArgumentException("Environment variable values cannot contain NUL characters.", nameof(overrides));
                }

                environment[key] = value;
            }
        }

        environment.TryAdd("TERM", "xterm-256color");
        return environment;
    }

    private static string BuildCommandLine(string executable, IReadOnlyList<string> arguments) =>
        string.Join(' ', new[] { QuoteCommandLineArgument(executable) }.Concat(arguments.Select(QuoteCommandLineArgument)));

    private static string QuoteCommandLineArgument(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return argument;
        }

        var builder = new System.Text.StringBuilder("\"");
        var slashCount = 0;
        foreach (var character in argument)
        {
            if (character == '\\')
            {
                slashCount++;
                continue;
            }

            if (character == '"')
            {
                builder.Append('\\', (slashCount * 2) + 1);
            }
            else
            {
                builder.Append('\\', slashCount);
            }

            builder.Append(character);
            slashCount = 0;
        }

        builder.Append('\\', slashCount * 2);
        builder.Append('"');
        return builder.ToString();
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

    private static void CreatePipePair(out SafeFileHandle childHandle, out SafeFileHandle parentHandle)
    {
        var attributes = new SecurityAttributes { nLength = Marshal.SizeOf<SecurityAttributes>(), bInheritHandle = true };
        if (!NativeMethods.CreatePipe(out childHandle, out parentHandle, ref attributes, 0))
        {
            throw CreateNativeFailure("CreatePipe");
        }
    }

    private static void ClearInheritance(SafeFileHandle handle)
    {
        if (!NativeMethods.SetHandleInformation(handle, HandleFlagInherit, 0))
        {
            throw CreateNativeFailure("SetHandleInformation");
        }
    }

    private static void TerminateJob(SafeWin32Handle? job)
    {
        if (job is not null && !job.IsInvalid && !NativeMethods.TerminateJobObject(job, 1))
        {
            Trace.TraceWarning($"TerminateJobObject failed with error {Marshal.GetLastPInvokeError()}.");
        }
    }

    private static void ThrowIfFailed(int hresult, string operation)
    {
        if (hresult < 0)
        {
            throw new IOException($"{operation} failed with HRESULT 0x{hresult:X8}.");
        }
    }

    private static void ValidateSize(TerminalSize size)
    {
        if (size.Columns is <= 0 or > short.MaxValue
            || size.Rows is <= 0 or > short.MaxValue
            || size.PixelWidth < 0
            || size.PixelHeight < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Terminal dimensions must fit within ConPTY limits.");
        }
    }

    private static IOException CreateNativeFailure(string operation)
    {
        var errorCode = Marshal.GetLastPInvokeError();
        return new IOException($"{operation} failed with Win32 error {errorCode}: {new Win32Exception(errorCode).Message}");
    }

    private sealed class NativeEnvironment : IDisposable
    {
        public NativeEnvironment(IReadOnlyDictionary<string, string> environment)
        {
            var block = string.Concat(environment
                .OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(static pair => $"{pair.Key}={pair.Value}\0")) + "\0";
            Pointer = Marshal.StringToHGlobalUni(block);
        }

        public IntPtr Pointer { get; }

        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }

    private sealed class ProcThreadAttributeList : IDisposable
    {
        public ProcThreadAttributeList(IntPtr pseudoConsole)
        {
            NativeMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref _size);
            Pointer = Marshal.AllocHGlobal(_size);
            if (!NativeMethods.InitializeProcThreadAttributeList(Pointer, 1, 0, ref _size))
            {
                Marshal.FreeHGlobal(Pointer);
                Pointer = IntPtr.Zero;
                throw CreateNativeFailure("InitializeProcThreadAttributeList");
            }

            if (!NativeMethods.UpdateProcThreadAttribute(
                    Pointer,
                    0,
                    ProcThreadAttributePseudoConsole,
                    pseudoConsole,
                    (IntPtr)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                NativeMethods.DeleteProcThreadAttributeList(Pointer);
                Marshal.FreeHGlobal(Pointer);
                Pointer = IntPtr.Zero;
                throw CreateNativeFailure("UpdateProcThreadAttribute");
            }
        }

        public IntPtr Pointer { get; private set; }

        private IntPtr _size;

        public void Dispose()
        {
            if (Pointer != IntPtr.Zero)
            {
                NativeMethods.DeleteProcThreadAttributeList(Pointer);
                Marshal.FreeHGlobal(Pointer);
                Pointer = IntPtr.Zero;
            }
        }
    }

    private sealed class SafeWin32Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeWin32Handle() : base(ownsHandle: true) { }

        public SafeWin32Handle(IntPtr handle, bool ownsHandle) : base(ownsHandle) => SetHandle(handle);

        protected override bool ReleaseHandle() => NativeMethods.CloseHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        public Coord(short x, short y)
        {
            X = x;
            Y = y;
        }

        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreatePipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, ref SecurityAttributes attributes, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern int CreatePseudoConsole(Coord size, IntPtr input, IntPtr output, uint flags, out IntPtr pseudoConsole);

        [DllImport("kernel32.dll")]
        internal static extern void ClosePseudoConsole(IntPtr pseudoConsole);

        [DllImport("kernel32.dll")]
        internal static extern int ResizePseudoConsole(IntPtr pseudoConsole, Coord size);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreateProcess(
            string? applicationName,
            [In] System.Text.StringBuilder commandLine,
            IntPtr processAttributes,
            IntPtr threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags,
            IntPtr environment,
            string? currentDirectory,
            ref StartupInfoEx startupInfo,
            out ProcessInformation processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern SafeWin32Handle CreateJobObject(IntPtr jobAttributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AssignProcessToJobObject(SafeWin32Handle job, SafeWin32Handle process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateJobObject(SafeWin32Handle job, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(SafeWin32Handle process, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern uint WaitForSingleObject(SafeWin32Handle handle, int milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetExitCodeProcess(SafeWin32Handle process, out uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool InitializeProcThreadAttributeList(IntPtr attributeList, int attributeCount, int flags, ref IntPtr size);

        [DllImport("kernel32.dll")]
        internal static extern void DeleteProcThreadAttributeList(IntPtr attributeList);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UpdateProcThreadAttribute(
            IntPtr attributeList,
            uint flags,
            IntPtr attribute,
            IntPtr value,
            IntPtr size,
            IntPtr previousValue,
            IntPtr returnSize);
    }
}
