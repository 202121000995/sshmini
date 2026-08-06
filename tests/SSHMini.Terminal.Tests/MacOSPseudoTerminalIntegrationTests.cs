using System.Text;
using SSHMini.Platform.Abstractions;
using SSHMini.Platform.MacOS;
using Xunit;

namespace SSHMini.Terminal.Tests;

public sealed class MacOSPseudoTerminalIntegrationTests
{
    [Fact]
    public async Task StartAsync_WritesReadsResizesAndReapsChildProcess()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        await using var terminal = new MacOSPseudoTerminal();
        var output = new StringBuilder();
        var outputLock = new object();
        var initialSizeSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commandResultSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.OutputReceived += (_, bytes) =>
        {
            lock (outputLock)
            {
                output.Append(Encoding.UTF8.GetString(bytes.Span));
                if (output.ToString().Contains("42 101", StringComparison.Ordinal))
                {
                    initialSizeSeen.TrySetResult();
                }

                if (output.ToString().Contains("received:initial:hello from pty", StringComparison.Ordinal))
                {
                    commandResultSeen.TrySetResult();
                }
            }
        };
        terminal.ProcessExited += (_, exitCode) => exited.TrySetResult(exitCode);

        await terminal.StartAsync(
            "/bin/sh",
            ["-c", "IFS= read -r first; stty size; IFS= read -r second; stty size; printf 'received:%s:%s\\n' \"$first\" \"$second\""],
            new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
            null,
            new TerminalSize(101, 42, 808, 756),
            CancellationToken.None);

        await terminal.WriteAsync("initial\r"u8.ToArray(), CancellationToken.None);
        await AssertCompletesAsync(initialSizeSeen.Task);
        terminal.Resize(new TerminalSize(90, 30, 720, 540));
        await terminal.WriteAsync("hello from pty\r"u8.ToArray(), CancellationToken.None);

        await AssertCompletesAsync(exited.Task);
        Assert.Equal(0, await exited.Task);
        await AssertCompletesAsync(commandResultSeen.Task);

        string text;
        lock (outputLock)
        {
            text = output.ToString();
        }

        Assert.Contains("42 101", text, StringComparison.Ordinal);
        Assert.Contains("30 90", text, StringComparison.Ordinal);
        Assert.Contains("received:initial:hello from pty", text, StringComparison.Ordinal);
        Assert.False(terminal.IsRunning);
        Assert.Null(terminal.ProcessId);
    }

    private static async Task AssertCompletesAsync(Task task)
    {
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(task, completed);
        await task;
    }

    [Fact]
    public async Task StopAsync_TerminatesAnActiveProcessGroup()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        await using var terminal = new MacOSPseudoTerminal();
        var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.ProcessExited += (_, exitCode) => exited.TrySetResult(exitCode);

        await terminal.StartAsync(
            "/bin/sh",
            ["-c", "sleep 30"],
            new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
            null,
            new TerminalSize(80, 24, 640, 432),
            CancellationToken.None);

        await terminal.StopAsync(CancellationToken.None);
        await AssertCompletesAsync(exited.Task);

        Assert.NotEqual(0, await exited.Task);
        Assert.False(terminal.IsRunning);
        Assert.Null(terminal.ProcessId);
    }
}
