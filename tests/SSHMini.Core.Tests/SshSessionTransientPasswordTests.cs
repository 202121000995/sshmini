using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;

namespace SSHMini.Core.Tests;

public sealed class SshSessionTransientPasswordTests
{
    [Fact]
    public async Task ConnectAsync_WritesTransientPasswordOnlyAfterPasswordPrompt()
    {
        var terminal = new FakePseudoTerminal();
        await using var session = new SshSession(
            new ServerProfile
            {
                Name = "Test",
                Host = "ssh.example.test",
                Username = "deploy",
                AuthType = AuthType.Password
            },
            terminal,
            "/usr/bin/ssh",
            transientPassword: "one-time-password");

        await session.ConnectAsync(CancellationToken.None);
        Assert.Empty(terminal.Writes);

        terminal.EmitOutput("deploy@ssh.example.test's password:");
        await terminal.PasswordWritten.Task.WaitAsync(TimeSpan.FromSeconds(2));
        terminal.EmitOutput("password:");

        Assert.Equal(["one-time-password", "\r"], terminal.Writes.Select(Encoding.UTF8.GetString));
    }

    private sealed class FakePseudoTerminal : IPseudoTerminal
    {
        public event EventHandler<ReadOnlyMemory<byte>>? OutputReceived;

        public event EventHandler<int>? ProcessExited;

        public List<byte[]> Writes { get; } = [];

        public TaskCompletionSource PasswordWritten { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsRunning { get; private set; }

        public int? ProcessId => 1;

        public Task StartAsync(
            string executable,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string?> environment,
            string? workingDirectory,
            TerminalSize initialSize,
            CancellationToken cancellationToken)
        {
            IsRunning = true;
            return Task.CompletedTask;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            Writes.Add(data.ToArray());
            if (Writes.Count == 2)
            {
                PasswordWritten.TrySetResult();
            }

            return ValueTask.CompletedTask;
        }

        public void Resize(TerminalSize size)
        {
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsRunning = false;
            ProcessExited?.Invoke(this, 0);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void EmitOutput(string value) => OutputReceived?.Invoke(this, Encoding.UTF8.GetBytes(value));
    }
}
