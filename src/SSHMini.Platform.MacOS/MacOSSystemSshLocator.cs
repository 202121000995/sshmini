using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.MacOS;

/// <summary>Locates the OpenSSH tools shipped with macOS before considering PATH.</summary>
public sealed class MacOSSystemSshLocator : ISystemSshLocator
{
    public Task<string?> FindExecutableAsync(string executableName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(FindTool(executableName));
    }

    private static string? FindTool(string name)
    {
        var systemTool = Path.Combine("/usr/bin", name);
        if (File.Exists(systemTool))
        {
            return systemTool;
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
