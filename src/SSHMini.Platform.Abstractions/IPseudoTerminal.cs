namespace SSHMini.Platform.Abstractions;

/// <summary>
/// The character-cell dimensions supplied to a pseudo terminal.
/// </summary>
public readonly record struct TerminalSize(int Columns, int Rows, int PixelWidth, int PixelHeight);

/// <summary>
/// Represents a platform pseudo terminal. Concrete implementations are introduced in phase two.
/// </summary>
public interface IPseudoTerminal : IAsyncDisposable
{
    event EventHandler<ReadOnlyMemory<byte>>? OutputReceived;

    event EventHandler<int>? ProcessExited;

    bool IsRunning { get; }

    int? ProcessId { get; }

    Task StartAsync(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        string? workingDirectory,
        TerminalSize initialSize,
        CancellationToken cancellationToken);

    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    void Resize(TerminalSize size);

    Task StopAsync(CancellationToken cancellationToken);
}
