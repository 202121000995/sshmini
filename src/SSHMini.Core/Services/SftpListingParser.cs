using System.Globalization;
using System.Text.RegularExpressions;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Parses the portable long-listing format emitted by the system sftp client.</summary>
public sealed partial class SftpListingParser
{
    [GeneratedRegex("^(?<mode>[bcdlps-][rwxStTs-]{9}[+@.]?)\\s+(?:\\d+|\\?)\\s+\\S+\\s+\\S+\\s+(?<size>\\d+)\\s+(?<month>\\w{3})\\s+(?<day>\\d{1,2})\\s+(?<time>\\d{2}:\\d{2}|\\d{4})\\s+(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ListingLine();

    public IReadOnlyList<SftpDirectoryEntry> Parse(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var entries = new List<SftpDirectoryEntry>();
        foreach (var line in output.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var match = ListingLine().Match(line.Trim());
            if (!match.Success)
            {
                continue;
            }

            var name = match.Groups["name"].Value;
            var linkSeparator = name.IndexOf(" -> ", StringComparison.Ordinal);
            if (linkSeparator >= 0)
            {
                name = name[..linkSeparator];
            }

            var pathSeparator = name.TrimEnd('/').LastIndexOf('/');
            if (pathSeparator >= 0)
            {
                name = name[(pathSeparator + 1)..];
            }

            if (name is "." or "..")
            {
                continue;
            }

            var mode = match.Groups["mode"].Value;
            var kind = mode[0] switch
            {
                'd' => SftpEntryKind.Directory,
                'l' => SftpEntryKind.Link,
                '-' => SftpEntryKind.File,
                _ => SftpEntryKind.Other
            };
            _ = long.TryParse(match.Groups["size"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size);
            var modified = string.Join(
                " ",
                match.Groups["month"].Value,
                match.Groups["day"].Value,
                match.Groups["time"].Value);
            entries.Add(new SftpDirectoryEntry(name, kind, size, modified));
        }

        return entries
            .OrderByDescending(static entry => entry.IsDirectory)
            .ThenBy(static entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
