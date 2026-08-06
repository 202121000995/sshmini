using SSHMini.Platform.Abstractions;

namespace SSHMini.Core.Services;

/// <summary>Creates and exposes the directories used for configuration, cache, and logs.</summary>
public sealed class ConfigurationDirectoryService
{
    private readonly IPlatformDirectories _directories;

    public ConfigurationDirectoryService(IPlatformDirectories directories)
    {
        _directories = directories ?? throw new ArgumentNullException(nameof(directories));
    }

    public string ConfigurationDirectory => _directories.ConfigurationDirectory;

    public string CacheDirectory => _directories.CacheDirectory;

    public string LogDirectory => _directories.LogDirectory;

    public bool IsPortable => _directories.IsPortable;

    public void EnsureExists()
    {
        Directory.CreateDirectory(ConfigurationDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
