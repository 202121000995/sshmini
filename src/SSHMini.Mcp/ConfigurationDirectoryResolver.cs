namespace SSHMini.Mcp;

/// <summary>Resolves the same configuration directory policy used by the desktop application.</summary>
public static class ConfigurationDirectoryResolver
{
    public static string Resolve(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var configuredDirectory = GetOption(args, "--configuration-directory")
            ?? Environment.GetEnvironmentVariable("SSHMINI_CONFIGURATION_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            return Path.GetFullPath(configuredDirectory);
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "SSHMini");
        }

        if (OperatingSystem.IsWindows())
        {
            var applicationDirectory = GetOption(args, "--application-directory")
                ?? Environment.GetEnvironmentVariable("SSHMINI_APPLICATION_DIRECTORY")
                ?? AppContext.BaseDirectory;
            applicationDirectory = Path.GetFullPath(applicationDirectory);
            return File.Exists(Path.Combine(applicationDirectory, "portable.flag"))
                ? Path.Combine(applicationDirectory, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SSHMini");
        }

        throw new PlatformNotSupportedException("SSHMini supports macOS and Windows only.");
    }

    private static string? GetOption(IReadOnlyList<string> args, string optionName)
    {
        for (var index = 0; index < args.Count; index++)
        {
            if (!string.Equals(args[index], optionName, StringComparison.Ordinal))
            {
                continue;
            }

            if (index == args.Count - 1 || string.IsNullOrWhiteSpace(args[index + 1]))
            {
                throw new ArgumentException($"{optionName} requires a directory path.", optionName);
            }

            return args[index + 1];
        }

        return null;
    }
}
