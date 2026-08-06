using System.Text.RegularExpressions;

namespace SSHMini.Core.Services;

/// <summary>Performs the intentionally simple danger-keyword check used before immediate execution.</summary>
public static partial class QuickCommandSafety
{
    public static bool RequiresExecutionConfirmation(string? command) =>
        !string.IsNullOrWhiteSpace(command) && DangerousKeyword().IsMatch(command);

    [GeneratedRegex(@"\b(rm|reboot|shutdown|poweroff|mkfs|dd|fdisk|parted|iptables|nft)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousKeyword();
}
