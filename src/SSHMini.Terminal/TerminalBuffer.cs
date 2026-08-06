namespace SSHMini.Terminal;

internal sealed class TerminalBuffer
{
    public TerminalBuffer(int columns, int rows, ushort blankStyleId, bool keepsHistory)
    {
        Lines = CreateLines(columns, rows, blankStyleId);
        KeepsHistory = keepsHistory;
        BottomMargin = rows - 1;
    }

    public List<TerminalLine> Lines { get; set; }

    public List<TerminalLine> History { get; } = [];

    public bool KeepsHistory { get; }

    public int CursorColumn { get; set; }

    public int CursorRow { get; set; }

    public int SavedCursorColumn { get; set; }

    public int SavedCursorRow { get; set; }

    public ushort CurrentStyleId { get; set; }

    public int TopMargin { get; set; }

    public int BottomMargin { get; set; }

    public bool InsertMode { get; set; }

    public bool AutoWrap { get; set; } = true;

    public static List<TerminalLine> CreateLines(int columns, int rows, ushort styleId)
    {
        var lines = new List<TerminalLine>(rows);
        for (var row = 0; row < rows; row++)
        {
            lines.Add(new TerminalLine(columns, styleId));
        }

        return lines;
    }
}
