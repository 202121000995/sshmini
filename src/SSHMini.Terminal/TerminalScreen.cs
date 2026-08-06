using System.Text;

namespace SSHMini.Terminal;

/// <summary>Stores primary and alternate terminal screens, cursor state, styles, and scrollback.</summary>
public sealed class TerminalScreen
{
    private readonly List<TerminalStyle> _styles = [TerminalStyle.Default];
    private readonly Dictionary<TerminalStyle, ushort> _styleIds = new() { [TerminalStyle.Default] = 0 };
    private TerminalBuffer _primary;
    private TerminalBuffer _alternate;
    private TerminalBuffer _active;
    private int _scrollOffset;
    private string _title = string.Empty;

    public TerminalScreen(int columns = 80, int rows = 24, int scrollbackCapacity = 5000)
    {
        ValidateDimensions(columns, rows);
        if (scrollbackCapacity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scrollbackCapacity));
        }

        Columns = columns;
        Rows = rows;
        ScrollbackCapacity = scrollbackCapacity;
        _primary = new TerminalBuffer(columns, rows, 0, keepsHistory: true);
        _alternate = new TerminalBuffer(columns, rows, 0, keepsHistory: false);
        _active = _primary;
    }

    public event EventHandler? Changed;

    public event EventHandler<string>? TitleChanged;

    /// <summary>Coordinates output parsing and rendering without requiring platform dependencies.</summary>
    public object SynchronizationRoot { get; } = new();

    public int Columns { get; private set; }

    public int Rows { get; private set; }

    public int ScrollbackCapacity { get; private set; }

    public int CursorColumn => _active.CursorColumn;

    public int CursorRow => _active.CursorRow;

    public bool CursorVisible { get; internal set; } = true;

    public bool ApplicationCursorKeys { get; internal set; }

    public bool BracketedPaste { get; internal set; }

    public bool MouseTracking { get; internal set; }

    public bool IsAlternateBufferActive => ReferenceEquals(_active, _alternate);

    public int ScrollOffset => _scrollOffset;

    public int ScrollbackCount => _primary.History.Count;

    public string Title => _title;

    public TerminalStyle CurrentStyle => GetStyle(_active.CurrentStyleId);

    public TerminalStyle GetStyle(ushort styleId) => styleId < _styles.Count ? _styles[styleId] : TerminalStyle.Default;

    public TerminalLine GetVisibleLine(int row)
    {
        if (row < 0 || row >= Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        if (IsAlternateBufferActive)
        {
            return _alternate.Lines[row];
        }

        var history = _primary.History;
        var first = Math.Max(0, history.Count + Rows - Rows - _scrollOffset);
        var index = first + row;
        return index < history.Count ? history[index] : _primary.Lines[index - history.Count];
    }

    public void Resize(int columns, int rows)
    {
        ValidateDimensions(columns, rows);
        if (columns == Columns && rows == Rows)
        {
            return;
        }

        ResizeBuffer(_primary, columns, rows, addRemovedRowsToHistory: true);
        ResizeBuffer(_alternate, columns, rows, addRemovedRowsToHistory: false);
        Columns = columns;
        Rows = rows;
        _scrollOffset = Math.Min(_scrollOffset, _primary.History.Count);
        NotifyChanged();
    }

    public void SetScrollbackCapacity(int capacity)
    {
        if (capacity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        ScrollbackCapacity = capacity;
        TrimHistory();
        _scrollOffset = Math.Min(_scrollOffset, _primary.History.Count);
        NotifyChanged();
    }

    public void ScrollViewport(int lines)
    {
        if (IsAlternateBufferActive || lines == 0)
        {
            return;
        }

        _scrollOffset = Math.Clamp(_scrollOffset + lines, 0, _primary.History.Count);
        NotifyChanged();
    }

    public void ResetViewport() => ScrollViewport(-_scrollOffset);

    internal void Reset()
    {
        _styles.Clear();
        _styles.Add(TerminalStyle.Default);
        _styleIds.Clear();
        _styleIds[TerminalStyle.Default] = 0;
        _primary = new TerminalBuffer(Columns, Rows, 0, keepsHistory: true);
        _alternate = new TerminalBuffer(Columns, Rows, 0, keepsHistory: false);
        _active = _primary;
        _scrollOffset = 0;
        CursorVisible = true;
        ApplicationCursorKeys = false;
        BracketedPaste = false;
        MouseTracking = false;
    }

    internal void SetTitle(string title)
    {
        title = title.Length > 512 ? title[..512] : title;
        if (string.Equals(_title, title, StringComparison.Ordinal))
        {
            return;
        }

        _title = title;
        TitleChanged?.Invoke(this, title);
    }

    internal void SetCurrentStyle(TerminalStyle style) => _active.CurrentStyleId = InternStyle(style);

    internal void SetAutoWrap(bool enabled) => _active.AutoWrap = enabled;

    internal void SetInsertMode(bool enabled) => _active.InsertMode = enabled;

    internal void PutRune(Rune rune)
    {
        var width = GetDisplayWidth(rune);
        if (width == 0)
        {
            return;
        }

        if (_active.CursorColumn >= Columns)
        {
            if (_active.AutoWrap)
            {
                CarriageReturn();
                LineFeed();
            }
            else
            {
                _active.CursorColumn = Columns - 1;
            }
        }

        if (width == 2 && Columns == 1)
        {
            width = 1;
        }

        if (width == 2 && _active.CursorColumn == Columns - 1)
        {
            if (_active.AutoWrap)
            {
                CarriageReturn();
                LineFeed();
            }
            else
            {
                width = 1;
            }
        }

        var line = _active.Lines[_active.CursorRow];
        if (_active.InsertMode)
        {
            line.InsertBlank(_active.CursorColumn, width, _active.CurrentStyleId);
        }

        line.SetCharacter(_active.CursorColumn, rune.Value, _active.CurrentStyleId, width == 2);
        _active.CursorColumn += width;
        _scrollOffset = 0;
    }

    internal void Backspace()
    {
        if (_active.CursorColumn > 0)
        {
            _active.CursorColumn--;
        }
    }

    internal void Tab()
    {
        var next = ((_active.CursorColumn / 8) + 1) * 8;
        _active.CursorColumn = Math.Min(next, Columns - 1);
    }

    internal void CarriageReturn() => _active.CursorColumn = 0;

    internal void LineFeed()
    {
        if (_active.CursorRow == _active.BottomMargin)
        {
            ScrollUp(1);
        }
        else
        {
            _active.CursorRow = Math.Min(_active.CursorRow + 1, Rows - 1);
        }

        _scrollOffset = 0;
    }

    internal void ReverseIndex()
    {
        if (_active.CursorRow == _active.TopMargin)
        {
            ScrollDown(1);
        }
        else
        {
            _active.CursorRow = Math.Max(0, _active.CursorRow - 1);
        }
    }

    internal void NextLine()
    {
        CarriageReturn();
        LineFeed();
    }

    internal void MoveCursorRelative(int columns, int rows)
    {
        _active.CursorColumn = Math.Clamp(_active.CursorColumn + columns, 0, Columns - 1);
        _active.CursorRow = Math.Clamp(_active.CursorRow + rows, 0, Rows - 1);
    }

    internal void MoveCursorTo(int row, int column)
    {
        _active.CursorRow = Math.Clamp(row, 0, Rows - 1);
        _active.CursorColumn = Math.Clamp(column, 0, Columns - 1);
    }

    internal void SaveCursor()
    {
        _active.SavedCursorRow = _active.CursorRow;
        _active.SavedCursorColumn = _active.CursorColumn;
    }

    internal void RestoreCursor() => MoveCursorTo(_active.SavedCursorRow, _active.SavedCursorColumn);

    internal void EraseDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                EraseLine(0);
                for (var row = _active.CursorRow + 1; row < Rows; row++)
                {
                    _active.Lines[row].Clear(_active.CurrentStyleId);
                }

                break;
            case 1:
                EraseLine(1);
                for (var row = 0; row < _active.CursorRow; row++)
                {
                    _active.Lines[row].Clear(_active.CurrentStyleId);
                }

                break;
            case 2:
                foreach (var line in _active.Lines)
                {
                    line.Clear(_active.CurrentStyleId);
                }

                break;
            case 3:
                _primary.History.Clear();
                _scrollOffset = 0;
                break;
        }
    }

    internal void EraseLine(int mode)
    {
        var line = _active.Lines[_active.CursorRow];
        switch (mode)
        {
            case 0:
                line.ClearRange(_active.CursorColumn, Columns - _active.CursorColumn, _active.CurrentStyleId);
                break;
            case 1:
                line.ClearRange(0, _active.CursorColumn + 1, _active.CurrentStyleId);
                break;
            case 2:
                line.Clear(_active.CurrentStyleId);
                break;
        }
    }

    internal void InsertCharacters(int count) =>
        _active.Lines[_active.CursorRow].InsertBlank(_active.CursorColumn, count, _active.CurrentStyleId);

    internal void DeleteCharacters(int count) =>
        _active.Lines[_active.CursorRow].DeleteCells(_active.CursorColumn, count, _active.CurrentStyleId);

    internal void EraseCharacters(int count) =>
        _active.Lines[_active.CursorRow].ClearRange(_active.CursorColumn, count, _active.CurrentStyleId);

    internal void InsertLines(int count)
    {
        if (_active.CursorRow < _active.TopMargin || _active.CursorRow > _active.BottomMargin)
        {
            return;
        }

        count = Math.Min(Math.Max(count, 1), _active.BottomMargin - _active.CursorRow + 1);
        for (var index = 0; index < count; index++)
        {
            _active.Lines.Insert(_active.CursorRow, new TerminalLine(Columns, _active.CurrentStyleId));
            _active.Lines.RemoveAt(_active.BottomMargin + 1);
        }
    }

    internal void DeleteLines(int count)
    {
        if (_active.CursorRow < _active.TopMargin || _active.CursorRow > _active.BottomMargin)
        {
            return;
        }

        count = Math.Min(Math.Max(count, 1), _active.BottomMargin - _active.CursorRow + 1);
        for (var index = 0; index < count; index++)
        {
            _active.Lines.RemoveAt(_active.CursorRow);
            _active.Lines.Insert(_active.BottomMargin, new TerminalLine(Columns, _active.CurrentStyleId));
        }
    }

    internal void SetScrollMargins(int top, int bottom)
    {
        if (top < 0 || bottom < top || bottom >= Rows)
        {
            return;
        }

        _active.TopMargin = top;
        _active.BottomMargin = bottom;
        MoveCursorTo(0, 0);
    }

    internal void ResetScrollMargins()
    {
        _active.TopMargin = 0;
        _active.BottomMargin = Rows - 1;
    }

    internal void ScrollUp(int count)
    {
        count = Math.Min(Math.Max(count, 1), _active.BottomMargin - _active.TopMargin + 1);
        for (var index = 0; index < count; index++)
        {
            var removed = _active.Lines[_active.TopMargin];
            _active.Lines.RemoveAt(_active.TopMargin);
            _active.Lines.Insert(_active.BottomMargin, new TerminalLine(Columns, _active.CurrentStyleId));

            if (_active.KeepsHistory && _active.TopMargin == 0 && _active.BottomMargin == Rows - 1)
            {
                _primary.History.Add(removed);
                TrimHistory();
            }
        }
    }

    internal void ScrollDown(int count)
    {
        count = Math.Min(Math.Max(count, 1), _active.BottomMargin - _active.TopMargin + 1);
        for (var index = 0; index < count; index++)
        {
            _active.Lines.RemoveAt(_active.BottomMargin);
            _active.Lines.Insert(_active.TopMargin, new TerminalLine(Columns, _active.CurrentStyleId));
        }
    }

    internal void UseAlternateBuffer(bool enabled, bool clear)
    {
        if (enabled)
        {
            _active = _alternate;
            if (clear)
            {
                _alternate = new TerminalBuffer(Columns, Rows, 0, keepsHistory: false);
                _active = _alternate;
            }
        }
        else
        {
            _active = _primary;
        }

        _scrollOffset = 0;
    }

    internal void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private ushort InternStyle(TerminalStyle style)
    {
        if (_styleIds.TryGetValue(style, out var styleId))
        {
            return styleId;
        }

        if (_styles.Count >= ushort.MaxValue)
        {
            return 0;
        }

        styleId = checked((ushort)_styles.Count);
        _styles.Add(style);
        _styleIds.Add(style, styleId);
        return styleId;
    }

    private void ResizeBuffer(TerminalBuffer buffer, int columns, int rows, bool addRemovedRowsToHistory)
    {
        var resized = buffer.Lines.Select(line => line.Resize(columns, buffer.CurrentStyleId)).ToList();
        if (rows < resized.Count)
        {
            var removedCount = resized.Count - rows;
            if (addRemovedRowsToHistory)
            {
                _primary.History.AddRange(resized.Take(removedCount));
                TrimHistory();
            }

            resized = resized.Skip(removedCount).ToList();
        }
        else
        {
            while (resized.Count < rows)
            {
                resized.Add(new TerminalLine(columns, buffer.CurrentStyleId));
            }
        }

        buffer.Lines = resized;
        buffer.CursorColumn = Math.Clamp(buffer.CursorColumn, 0, columns - 1);
        buffer.CursorRow = Math.Clamp(buffer.CursorRow, 0, rows - 1);
        buffer.SavedCursorColumn = Math.Clamp(buffer.SavedCursorColumn, 0, columns - 1);
        buffer.SavedCursorRow = Math.Clamp(buffer.SavedCursorRow, 0, rows - 1);
        buffer.TopMargin = 0;
        buffer.BottomMargin = rows - 1;
    }

    private void TrimHistory()
    {
        var excess = _primary.History.Count - ScrollbackCapacity;
        if (excess > 0)
        {
            _primary.History.RemoveRange(0, excess);
        }
    }

    private static int GetDisplayWidth(Rune rune)
    {
        var value = rune.Value;
        if (value is >= 0x0300 and <= 0x036f or >= 0x1ab0 and <= 0x1aff or >= 0x1dc0 and <= 0x1dff or >= 0x20d0 and <= 0x20ff)
        {
            return 0;
        }

        return value is >= 0x1100 and <= 0x115f
            or >= 0x2e80 and <= 0xa4cf
            or >= 0xac00 and <= 0xd7a3
            or >= 0xf900 and <= 0xfaff
            or >= 0xfe10 and <= 0xfe6f
            or >= 0xff00 and <= 0xff60
            or >= 0xffe0 and <= 0xffe6
            or >= 0x1f300 and <= 0x1faff
            ? 2
            : 1;
    }

    private static void ValidateDimensions(int columns, int rows)
    {
        if (columns is < 1 or > 1000 || rows is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException($"Terminal dimensions must be between 1 and 1000 cells.");
        }
    }
}
