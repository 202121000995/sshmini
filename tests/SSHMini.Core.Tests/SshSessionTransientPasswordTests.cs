using System.Globalization;
using System.Net;
using System.Net.Sockets;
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

    [Fact]
    public async Task DisposeAsync_ReleasesProxyBridgeAfterNaturalExit()
    {
        var terminal = new FakePseudoTerminal();
        var session = new SshSession(
            new ServerProfile
            {
                Name = "Test",
                Host = "ssh.example.test",
                Username = "deploy",
                AuthType = AuthType.SshAgent
            },
            terminal,
            "/usr/bin/ssh",
            connectionOptions: new SshConnectionOptions(
                Proxy: new ResolvedProxy.Network(ProxyType.Socks5, "127.0.0.1", 1080, "user", "password")));

        await session.ConnectAsync(CancellationToken.None);
        var port = GetBridgePort(terminal.Arguments);
        terminal.EmitExit(0);
        await WaitForBridgeToCloseAsync(port);
        await session.DisposeAsync();
    }

    private static int GetBridgePort(IReadOnlyList<string> arguments)
    {
        var proxyCommand = arguments.Single(argument => argument.StartsWith("ProxyCommand=nc ", StringComparison.Ordinal));
        var endpoint = proxyCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries)[4];
        return int.Parse(endpoint[(endpoint.LastIndexOf(':') + 1)..], CultureInfo.InvariantCulture);
    }

    private static async Task WaitForBridgeToCloseAsync(int port)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
            }
            catch (SocketException)
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("The proxy bridge listener remained open after the terminal exited.");
    }

    private sealed class FakePseudoTerminal : IPseudoTerminal
    {
        public event EventHandler<ReadOnlyMemory<byte>>? OutputReceived;

        public event EventHandler<int>? ProcessExited;

        public List<byte[]> Writes { get; } = [];

        public IReadOnlyList<string> Arguments { get; private set; } = [];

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
            Arguments = arguments.ToArray();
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
            EmitExit(0);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void EmitOutput(string value) => OutputReceived?.Invoke(this, Encoding.UTF8.GetBytes(value));

        public void EmitExit(int exitCode)
        {
            IsRunning = false;
            ProcessExited?.Invoke(this, exitCode);
        }
    }
}
