using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Identifies server profiles that address the same SSH account.</summary>
public static class ServerProfileDuplicateDetector
{
    public static bool IsDuplicate(ServerProfile first, ServerProfile second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        return first.Port == second.Port
            && string.Equals(Normalize(first.Host), Normalize(second.Host), StringComparison.OrdinalIgnoreCase)
            && string.Equals(Normalize(first.Username), Normalize(second.Username), StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string value) => value?.Trim() ?? string.Empty;
}
