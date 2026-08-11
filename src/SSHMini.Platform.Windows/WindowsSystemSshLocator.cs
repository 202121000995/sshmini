using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.Windows;

/// <summary>Locates the OpenSSH tools installed with Windows before considering PATH.</summary>
public sealed class WindowsSystemSshLocator : ISystemSshLocator
{
    public Task<string?> FindExecutableAsync(string executableName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        cancellationToken.ThrowIfCancellationRequested();

        var name = Path.HasExtension(executableName) ? executableName : $"{executableName}.exe";
        var systemTool = Path.Combine(Environment.SystemDirectory, "OpenSSH", name);
        if (File.Exists(systemTool))
        {
            return Task.FromResult<string?>(systemTool);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(directory.Trim().Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return Task.FromResult<string?>(candidate);
                }
            }
        }

        return Task.FromResult<string?>(null);
    }
}
