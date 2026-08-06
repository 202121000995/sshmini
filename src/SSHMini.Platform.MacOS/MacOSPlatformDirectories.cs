using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.MacOS;

/// <summary>Resolves the standard macOS application-support, cache, and log locations.</summary>
public sealed class MacOSPlatformDirectories : IPlatformDirectories
{
    public MacOSPlatformDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        ConfigurationDirectory = Path.Combine(home, "Library", "Application Support", "SSHMini");
        CacheDirectory = Path.Combine(home, "Library", "Caches", "SSHMini");
        LogDirectory = Path.Combine(home, "Library", "Logs", "SSHMini");
    }

    public string ConfigurationDirectory { get; }

    public string CacheDirectory { get; }

    public string LogDirectory { get; }

    public bool IsPortable => false;
}
