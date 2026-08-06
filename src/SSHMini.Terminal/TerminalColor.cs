namespace SSHMini.Terminal;

public enum TerminalColorKind : byte
{
    Default,
    Indexed,
    Rgb
}

/// <summary>Represents a default, indexed, or RGB terminal color.</summary>
public readonly record struct TerminalColor(TerminalColorKind Kind, byte Red, byte Green, byte Blue)
{
    public static TerminalColor Default => default;

    public static TerminalColor Indexed(byte index) => new(TerminalColorKind.Indexed, index, 0, 0);

    public static TerminalColor Rgb(byte red, byte green, byte blue) => new(TerminalColorKind.Rgb, red, green, blue);

    public byte Index => Red;
}
