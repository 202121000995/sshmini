using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>
/// Matches one server profile against the fields exposed by the compact server search.
/// </summary>
public static class ServerProfileSearch
{
    /// <summary>Returns whether the search term occurs in any searchable profile field.</summary>
    public static bool Matches(ServerProfile profile, string? searchTerm)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return true;
        }

        var term = searchTerm.Trim();
        return Contains(profile.Name, term)
            || Contains(profile.Host, term)
            || Contains(profile.Username, term)
            || Contains(profile.Group, term)
            || Contains(profile.Remarks, term);
    }

    private static bool Contains(string? value, string term) =>
        value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
}
