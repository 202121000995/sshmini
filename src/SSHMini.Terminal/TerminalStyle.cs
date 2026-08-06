namespace SSHMini.Terminal;

/// <summary>Describes display attributes applied to terminal cells.</summary>
public readonly record struct TerminalStyle(
    TerminalColor Foreground,
    TerminalColor Background,
    bool Bold,
    bool Underline,
    bool Inverse)
{
    public static TerminalStyle Default => new(TerminalColor.Default, TerminalColor.Default, false, false, false);
}
