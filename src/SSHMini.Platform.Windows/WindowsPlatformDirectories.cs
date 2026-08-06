using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.Windows;

/// <summary>Resolves Windows storage locations, including the portable layout.</summary>
public sealed class WindowsPlatformDirectories : IPlatformDirectories
{
    public WindowsPlatformDirectories(string applicationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);

        IsPortable = File.Exists(Path.Combine(applicationDirectory, "portable.flag"));
        var root = IsPortable
            ? Path.Combine(applicationDirectory, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SSHMini");

        ConfigurationDirectory = root;
        CacheDirectory = Path.Combine(root, "cache");
        LogDirectory = Path.Combine(root, "logs");
    }

    public string ConfigurationDirectory { get; }

    public string CacheDirectory { get; }

    public string LogDirectory { get; }

    public bool IsPortable { get; }
}
