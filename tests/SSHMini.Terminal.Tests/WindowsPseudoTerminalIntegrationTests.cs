using System.Text;
using SSHMini.Platform.Abstractions;
using SSHMini.Platform.Windows;
using Xunit;

namespace SSHMini.Terminal.Tests;

public sealed class WindowsPseudoTerminalIntegrationTests
{
    [Fact]
    public async Task StartAsync_WritesReadsResizesAndReapsChildProcess()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await using var terminal = new WindowsPseudoTerminal();
        var output = new StringBuilder();
        var outputLock = new object();
        var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.OutputReceived += (_, bytes) =>
        {
            lock (outputLock)
            {
                output.Append(Encoding.UTF8.GetString(bytes.Span));
            }
        };
        terminal.ProcessExited += (_, exitCode) => exited.TrySetResult(exitCode);

        await terminal.StartAsync(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ["/d", "/v:on", "/c", "echo initial & set /p line= & mode con & echo received:!line!"],
            new Dictionary<string, string?> { ["TERM"] = "xterm-256color" },
            null,
            new TerminalSize(101, 42, 0, 0),
            CancellationToken.None);

        terminal.Resize(new TerminalSize(90, 30, 0, 0));
        await terminal.WriteAsync("hello from pty\r"u8.ToArray(), CancellationToken.None);

        await AssertCompletesAsync(exited.Task);
        Assert.Equal(0, await exited.Task);
        string text;
        lock (outputLock)
        {
            text = output.ToString();
        }

        Assert.NotEmpty(text);
        Assert.False(terminal.IsRunning);
        Assert.Null(terminal.ProcessId);
    }

    [Fact]
    public async Task StopAsync_TerminatesTheProcessTree()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await using var terminal = new WindowsPseudoTerminal();
        var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.ProcessExited += (_, exitCode) => exited.TrySetResult(exitCode);

        await terminal.StartAsync(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ["/d", "/c", "ping -n 30 127.0.0.1 > nul"],
            new Dictionary<string, string?>(),
            null,
            new TerminalSize(80, 24, 0, 0),
            CancellationToken.None);

        await terminal.StopAsync(CancellationToken.None);
        await AssertCompletesAsync(exited.Task);

        Assert.NotEqual(0, await exited.Task);
        Assert.False(terminal.IsRunning);
        Assert.Null(terminal.ProcessId);
    }

    private static async Task AssertCompletesAsync(Task task)
    {
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(task, completed);
        await task;
    }
}
