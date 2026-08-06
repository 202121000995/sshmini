using System.Text;

namespace SSHMini.Terminal;

public enum TerminalKey
{
    Enter,
    Tab,
    Backspace,
    Escape,
    Up,
    Down,
    Right,
    Left,
    Home,
    End,
    Delete,
    PageUp,
    PageDown
}

/// <summary>Encodes user input into the VT sequences expected by a pseudo terminal.</summary>
public static class TerminalInputEncoder
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static byte[] EncodeText(string text, bool bracketedPaste)
    {
        ArgumentNullException.ThrowIfNull(text);
        return bracketedPaste
            ? Utf8.GetBytes($"\u001b[200~{text}\u001b[201~")
            : Utf8.GetBytes(text);
    }

    public static byte[] EncodeControl(char character) => [(byte)(char.ToUpperInvariant(character) & 0x1f)];

    public static byte[] EncodeKey(TerminalKey key, bool applicationCursorKeys) => key switch
    {
        TerminalKey.Enter => "\r"u8.ToArray(),
        TerminalKey.Tab => "\t"u8.ToArray(),
        TerminalKey.Backspace => "\u007f"u8.ToArray(),
        TerminalKey.Escape => "\u001b"u8.ToArray(),
        TerminalKey.Up => applicationCursorKeys ? "\u001bOA"u8.ToArray() : "\u001b[A"u8.ToArray(),
        TerminalKey.Down => applicationCursorKeys ? "\u001bOB"u8.ToArray() : "\u001b[B"u8.ToArray(),
        TerminalKey.Right => applicationCursorKeys ? "\u001bOC"u8.ToArray() : "\u001b[C"u8.ToArray(),
        TerminalKey.Left => applicationCursorKeys ? "\u001bOD"u8.ToArray() : "\u001b[D"u8.ToArray(),
        TerminalKey.Home => "\u001b[H"u8.ToArray(),
        TerminalKey.End => "\u001b[F"u8.ToArray(),
        TerminalKey.Delete => "\u001b[3~"u8.ToArray(),
        TerminalKey.PageUp => "\u001b[5~"u8.ToArray(),
        TerminalKey.PageDown => "\u001b[6~"u8.ToArray(),
        _ => []
    };
}
