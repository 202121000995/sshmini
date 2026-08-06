namespace SSHMini.Platform.Abstractions;

/// <summary>Provides the platform-specific storage locations used by SSHMini.</summary>
public interface IPlatformDirectories
{
    string ConfigurationDirectory { get; }

    string CacheDirectory { get; }

    string LogDirectory { get; }

    bool IsPortable { get; }
}
