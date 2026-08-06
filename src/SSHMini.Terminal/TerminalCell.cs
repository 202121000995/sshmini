namespace SSHMini.Terminal;

/// <summary>Contains one rendered character cell and an index into the screen style table.</summary>
public readonly record struct TerminalCell(int CodePoint, ushort StyleId, bool IsWideContinuation)
{
    public bool IsEmpty => CodePoint == 0 && !IsWideContinuation;
}
