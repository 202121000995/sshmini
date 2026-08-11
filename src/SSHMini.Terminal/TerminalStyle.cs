namespace SSHMini.Terminal;

/// <summary>Describes display attributes applied to terminal cells.</summary>
public readonly record struct TerminalStyle(
    TerminalColor Foreground,
    TerminalColor Background,
    bool Bold,
    bool Dim,
    bool Italic,
    bool Underline,
    bool Strikethrough,
    bool Inverse)
{
    public static TerminalStyle Default => new(TerminalColor.Default, TerminalColor.Default, false, false, false, false, false, false);
}
