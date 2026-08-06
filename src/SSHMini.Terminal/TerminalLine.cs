namespace SSHMini.Terminal;

/// <summary>Represents one fixed-width terminal row.</summary>
public sealed class TerminalLine
{
    private readonly TerminalCell[] _cells;

    internal TerminalLine(int columns, ushort blankStyleId)
    {
        _cells = new TerminalCell[columns];
        Clear(blankStyleId);
    }

    public int Columns => _cells.Length;

    public TerminalCell this[int column] => _cells[column];

    internal TerminalLine Resize(int columns, ushort blankStyleId)
    {
        var resized = new TerminalLine(columns, blankStyleId);
        Array.Copy(_cells, resized._cells, Math.Min(_cells.Length, columns));
        return resized;
    }

    internal void Clear(ushort styleId) => ClearRange(0, _cells.Length, styleId);

    internal void ClearRange(int start, int count, ushort styleId)
    {
        var end = Math.Min(_cells.Length, Math.Max(start, 0) + Math.Max(count, 0));
        for (var column = Math.Max(start, 0); column < end; column++)
        {
            _cells[column] = new TerminalCell(0, styleId, false);
        }
    }

    internal void InsertBlank(int column, int count, ushort styleId)
    {
        if (count <= 0 || column >= _cells.Length)
        {
            return;
        }

        column = Math.Max(column, 0);
        count = Math.Min(count, _cells.Length - column);
        Array.Copy(_cells, column, _cells, column + count, _cells.Length - column - count);
        ClearRange(column, count, styleId);
    }

    internal void DeleteCells(int column, int count, ushort styleId)
    {
        if (count <= 0 || column >= _cells.Length)
        {
            return;
        }

        column = Math.Max(column, 0);
        count = Math.Min(count, _cells.Length - column);
        Array.Copy(_cells, column + count, _cells, column, _cells.Length - column - count);
        ClearRange(_cells.Length - count, count, styleId);
    }

    internal void SetCharacter(int column, int codePoint, ushort styleId, bool wide)
    {
        ClearWideCharacterAt(column, styleId);
        _cells[column] = new TerminalCell(codePoint, styleId, false);

        if (wide && column + 1 < _cells.Length)
        {
            _cells[column + 1] = new TerminalCell(0, styleId, true);
        }
    }

    private void ClearWideCharacterAt(int column, ushort styleId)
    {
        if (_cells[column].IsWideContinuation && column > 0)
        {
            _cells[column - 1] = new TerminalCell(0, styleId, false);
        }

        if (!_cells[column].IsWideContinuation
            && column + 1 < _cells.Length
            && _cells[column + 1].IsWideContinuation)
        {
            _cells[column + 1] = new TerminalCell(0, styleId, false);
        }
    }
}
