using SSHMini.Core.Services;

namespace SSHMini.Mcp;

public interface IRemoteSshExecutor
{
    Task<RemoteSshExecutionResult> ExecuteAsync(
        SshLaunchCommand command,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed record RemoteSshExecutionResult(
    int ExitCode,
    bool TimedOut,
    string StandardOutput,
    string StandardError,
    bool StandardOutputTruncated,
    bool StandardErrorTruncated);
