namespace SSHMini.Platform.Abstractions;

/// <summary>
/// Locates the operating system OpenSSH command-line programs.
/// </summary>
public interface ISystemSshLocator
{
    /// <summary>Locates the requested OpenSSH executable, or returns <see langword="null"/>.</summary>
    Task<string?> FindExecutableAsync(string executableName, CancellationToken cancellationToken);
}
