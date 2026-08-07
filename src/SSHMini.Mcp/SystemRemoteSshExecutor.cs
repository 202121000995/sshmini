using System.Diagnostics;
using System.Text;
using SSHMini.Core.Services;

namespace SSHMini.Mcp;

/// <summary>Runs a system SSH command without allowing it to consume MCP standard input.</summary>
public sealed class SystemRemoteSshExecutor : IRemoteSshExecutor
{
    public const int DefaultMaximumOutputCharacters = 100_000;

    private readonly int _maximumOutputCharacters;

    public SystemRemoteSshExecutor(int maximumOutputCharacters = DefaultMaximumOutputCharacters)
    {
        if (maximumOutputCharacters < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumOutputCharacters));
        }

        _maximumOutputCharacters = maximumOutputCharacters;
    }

    public async Task<RemoteSshExecutionResult> ExecuteAsync(
        SshLaunchCommand command,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        var startInfo = new ProcessStartInfo(command.Executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("System SSH process could not be started.");
        }

        process.StandardInput.Close();
        var standardOutputTask = ReadBoundedAsync(process.StandardOutput);
        var standardErrorTask = ReadBoundedAsync(process.StandardError);
        var timedOut = false;
        using var timeoutCancellation = new CancellationTokenSource(timeout);
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCancellation.Token);
        try
        {
            await process.WaitForExitAsync(waitCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            KillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            KillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        var standardOutput = await standardOutputTask.ConfigureAwait(false);
        var standardError = await standardErrorTask.ConfigureAwait(false);
        return new RemoteSshExecutionResult(
            process.ExitCode,
            timedOut,
            standardOutput.Content,
            standardError.Content,
            standardOutput.Truncated,
            standardError.Truncated);
    }

    private async Task<BoundedOutput> ReadBoundedAsync(StreamReader reader)
    {
        var buffer = new char[4096];
        var output = new StringBuilder(Math.Min(_maximumOutputCharacters, buffer.Length));
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
            if (read == 0)
            {
                return new BoundedOutput(output.ToString(), truncated);
            }

            var writable = Math.Min(_maximumOutputCharacters - output.Length, read);
            if (writable > 0)
            {
                output.Append(buffer, 0, writable);
            }

            truncated |= writable != read;
        }
    }

    private static void KillProcessTree(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    private sealed record BoundedOutput(string Content, bool Truncated);
}
