using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace SSHMini.Terminal;

/// <summary>Incrementally parses UTF-8 text and the commonly used ANSI/VT control sequences.</summary>
public sealed class VtParser
{
    private const int MaximumCsiLength = 128;
    private const int MaximumOscLength = 4096;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, false);
    private readonly TerminalScreen _screen;
    private readonly Decoder _decoder = Utf8.GetDecoder();
    private readonly StringBuilder _csi = new();
    private readonly List<byte> _osc = [];
    private byte[] _textBuffer = new byte[4096];
    private int _textLength;
    private ParserState _state;

    public VtParser(TerminalScreen screen)
    {
        _screen = screen ?? throw new ArgumentNullException(nameof(screen));
    }

    public void Process(ReadOnlySpan<byte> data)
    {
        lock (_screen.SynchronizationRoot)
        {
            ProcessCore(data);
        }
    }

    public void Reset()
    {
        lock (_screen.SynchronizationRoot)
        {
            _decoder.Reset();
            _csi.Clear();
            _osc.Clear();
            _textLength = 0;
            _state = ParserState.Ground;
            _screen.Reset();
            _screen.NotifyChanged();
        }
    }

    private void ProcessCore(ReadOnlySpan<byte> data)
    {
        var changed = false;

        foreach (var value in data)
        {
            switch (_state)
            {
                case ParserState.Ground:
                    if (value == 0x1b)
                    {
                        changed |= FlushText();
                        _state = ParserState.Escape;
                    }
                    else if (value < 0x20 || value == 0x7f)
                    {
                        changed |= FlushText();
                        changed |= HandleControl(value);
                    }
                    else
                    {
                        AppendText(value);
                    }

                    break;

                case ParserState.Escape:
                    changed |= HandleEscape(value);
                    break;

                case ParserState.EscapeIgnore:
                    _state = ParserState.Ground;
                    break;

                case ParserState.Csi:
                    changed |= HandleCsi(value);
                    break;

                case ParserState.Osc:
                    changed |= HandleOsc(value);
                    break;

                case ParserState.OscEscape:
                    changed |= HandleOscEscape(value);
                    break;
            }
        }

        changed |= FlushText();
        if (changed || data.Length > 0)
        {
            _screen.NotifyChanged();
        }
    }

    private bool HandleControl(byte value)
    {
        switch (value)
        {
            case 0x07:
                return false;
            case 0x08:
                _screen.Backspace();
                return true;
            case 0x09:
                _screen.Tab();
                return true;
            case 0x0a:
            case 0x0b:
            case 0x0c:
                _screen.LineFeed();
                return true;
            case 0x0d:
                _screen.CarriageReturn();
                return true;
            default:
                return false;
        }
    }

    private bool HandleEscape(byte value)
    {
        _state = ParserState.Ground;
        switch (value)
        {
            case (byte)'[':
                _csi.Clear();
                _state = ParserState.Csi;
                return false;
            case (byte)']':
                _osc.Clear();
                _state = ParserState.Osc;
                return false;
            case (byte)'7':
                _screen.SaveCursor();
                return true;
            case (byte)'8':
                _screen.RestoreCursor();
                return true;
            case (byte)'D':
                _screen.LineFeed();
                return true;
            case (byte)'M':
                _screen.ReverseIndex();
                return true;
            case (byte)'E':
                _screen.NextLine();
                return true;
            case (byte)'c':
                _screen.Reset();
                return true;
            case (byte)'(':
            case (byte)')':
            case (byte)'*':
            case (byte)'+':
            case (byte)'#':
            case (byte)'%':
                _state = ParserState.EscapeIgnore;
                return false;
            default:
                return false;
        }
    }

    private bool HandleCsi(byte value)
    {
        if (value == 0x1b)
        {
            _csi.Clear();
            _state = ParserState.Escape;
            return false;
        }

        if (value is >= 0x40 and <= 0x7e)
        {
            _state = ParserState.Ground;
            var changed = DispatchCsi((char)value);
            _csi.Clear();
            return changed;
        }

        if (_csi.Length < MaximumCsiLength && value is >= 0x20 and <= 0x3f)
        {
            _csi.Append((char)value);
        }

        return false;
    }

    private bool HandleOsc(byte value)
    {
        if (value == 0x07)
        {
            DispatchOsc();
            _state = ParserState.Ground;
            return true;
        }

        if (value == 0x1b)
        {
            _state = ParserState.OscEscape;
            return false;
        }

        if (_osc.Count < MaximumOscLength)
        {
            _osc.Add(value);
        }

        return false;
    }

    private bool HandleOscEscape(byte value)
    {
        if (value == (byte)'\\')
        {
            DispatchOsc();
            _state = ParserState.Ground;
            return true;
        }

        if (_osc.Count + 2 <= MaximumOscLength)
        {
            _osc.Add(0x1b);
            _osc.Add(value);
        }

        _state = ParserState.Osc;
        return false;
    }

    private bool DispatchCsi(char final)
    {
        var raw = _csi.ToString();
        var privatePrefix = raw.Length > 0 && raw[0] is '?' or '>' ? raw[0] : '\0';
        if (privatePrefix != '\0')
        {
            raw = raw[1..];
        }

        var parameters = ParseParameters(raw);
        switch (final)
        {
            case 'A':
                _screen.MoveCursorRelative(0, -Count(parameters, 0));
                return true;
            case 'B':
                _screen.MoveCursorRelative(0, Count(parameters, 0));
                return true;
            case 'C':
                _screen.MoveCursorRelative(Count(parameters, 0), 0);
                return true;
            case 'D':
                _screen.MoveCursorRelative(-Count(parameters, 0), 0);
                return true;
            case 'E':
                _screen.MoveCursorRelative(0, Count(parameters, 0));
                _screen.CarriageReturn();
                return true;
            case 'F':
                _screen.MoveCursorRelative(0, -Count(parameters, 0));
                _screen.CarriageReturn();
                return true;
            case 'G':
                _screen.MoveCursorTo(_screen.CursorRow, Position(parameters, 0) - 1);
                return true;
            case 'H':
            case 'f':
                _screen.MoveCursorTo(Position(parameters, 0) - 1, Position(parameters, 1) - 1);
                return true;
            case 'd':
                _screen.MoveCursorTo(Position(parameters, 0) - 1, _screen.CursorColumn);
                return true;
            case 'J':
                _screen.EraseDisplay(Value(parameters, 0, 0));
                return true;
            case 'K':
                _screen.EraseLine(Value(parameters, 0, 0));
                return true;
            case 'X':
                _screen.EraseCharacters(Count(parameters, 0));
                return true;
            case '@':
                _screen.InsertCharacters(Count(parameters, 0));
                return true;
            case 'P':
                _screen.DeleteCharacters(Count(parameters, 0));
                return true;
            case 'L':
                _screen.InsertLines(Count(parameters, 0));
                return true;
            case 'M':
                _screen.DeleteLines(Count(parameters, 0));
                return true;
            case 'S':
                _screen.ScrollUp(Count(parameters, 0));
                return true;
            case 'T':
                _screen.ScrollDown(Count(parameters, 0));
                return true;
            case 'm':
                ApplySgr(parameters);
                return true;
            case 'r':
                if (parameters.Count == 0)
                {
                    _screen.ResetScrollMargins();
                }
                else
                {
                    _screen.SetScrollMargins(Position(parameters, 0) - 1, Position(parameters, 1, _screen.Rows) - 1);
                }

                return true;
            case 's':
                _screen.SaveCursor();
                return true;
            case 'u':
                _screen.RestoreCursor();
                return true;
            case 'h':
                SetModes(parameters, privatePrefix, enabled: true);
                return true;
            case 'l':
                SetModes(parameters, privatePrefix, enabled: false);
                return true;
            default:
                return false;
        }
    }

    private void ApplySgr(IReadOnlyList<int?> parameters)
    {
        var style = _screen.CurrentStyle;
        if (parameters.Count == 0)
        {
            _screen.SetCurrentStyle(TerminalStyle.Default);
            return;
        }

        for (var index = 0; index < parameters.Count; index++)
        {
            var code = parameters[index] ?? 0;
            switch (code)
            {
                case 0:
                    style = TerminalStyle.Default;
                    break;
                case 1:
                    style = style with { Bold = true };
                    break;
                case 2:
                    style = style with { Dim = true };
                    break;
                case 3:
                    style = style with { Italic = true };
                    break;
                case 4:
                    style = style with { Underline = true };
                    break;
                case 7:
                    style = style with { Inverse = true };
                    break;
                case 9:
                    style = style with { Strikethrough = true };
                    break;
                case 22:
                    style = style with { Bold = false, Dim = false };
                    break;
                case 23:
                    style = style with { Italic = false };
                    break;
                case 24:
                    style = style with { Underline = false };
                    break;
                case 27:
                    style = style with { Inverse = false };
                    break;
                case 29:
                    style = style with { Strikethrough = false };
                    break;
                case >= 30 and <= 37:
                    style = style with { Foreground = TerminalColor.Indexed((byte)(code - 30)) };
                    break;
                case 39:
                    style = style with { Foreground = TerminalColor.Default };
                    break;
                case >= 40 and <= 47:
                    style = style with { Background = TerminalColor.Indexed((byte)(code - 40)) };
                    break;
                case 49:
                    style = style with { Background = TerminalColor.Default };
                    break;
                case >= 90 and <= 97:
                    style = style with { Foreground = TerminalColor.Indexed((byte)(code - 90 + 8)) };
                    break;
                case >= 100 and <= 107:
                    style = style with { Background = TerminalColor.Indexed((byte)(code - 100 + 8)) };
                    break;
                case 38:
                    style = style with { Foreground = ParseExtendedColor(parameters, ref index, style.Foreground) };
                    break;
                case 48:
                    style = style with { Background = ParseExtendedColor(parameters, ref index, style.Background) };
                    break;
            }
        }

        _screen.SetCurrentStyle(style);
    }

    private void SetModes(IReadOnlyList<int?> parameters, char privatePrefix, bool enabled)
    {
        foreach (var parameter in parameters)
        {
            var mode = parameter ?? 0;
            if (privatePrefix == '?')
            {
                switch (mode)
                {
                    case 1:
                        _screen.ApplicationCursorKeys = enabled;
                        break;
                    case 7:
                        SetAutoWrap(enabled);
                        break;
                    case 25:
                        _screen.CursorVisible = enabled;
                        break;
                    case 47:
                    case 1047:
                        _screen.UseAlternateBuffer(enabled, clear: enabled);
                        break;
                    case 1049:
                        if (enabled)
                        {
                            _screen.SaveCursor();
                            _screen.UseAlternateBuffer(true, clear: true);
                        }
                        else
                        {
                            _screen.UseAlternateBuffer(false, clear: false);
                            _screen.RestoreCursor();
                        }

                        break;
                    case 1000:
                    case 1002:
                    case 1003:
                    case 1006:
                        _screen.MouseTracking = enabled;
                        break;
                    case 2004:
                        _screen.BracketedPaste = enabled;
                        break;
                }
            }
            else if (mode == 4)
            {
                SetInsertMode(enabled);
            }
        }
    }

    private void SetAutoWrap(bool enabled)
    {
        _screen.SetAutoWrap(enabled);
    }

    private void SetInsertMode(bool enabled)
    {
        _screen.SetInsertMode(enabled);
    }

    private void DispatchOsc()
    {
        var text = Utf8.GetString(CollectionsMarshal.AsSpan(_osc));
        _osc.Clear();
        var separator = text.IndexOf(';');
        if (separator <= 0)
        {
            return;
        }

        var command = text[..separator];
        if (command is "0" or "2")
        {
            _screen.SetTitle(text[(separator + 1)..]);
        }
    }

    private bool FlushText()
    {
        if (_textLength == 0)
        {
            return false;
        }

        var characters = ArrayPool<char>.Shared.Rent(Utf8.GetMaxCharCount(_textLength));
        try
        {
            var count = _decoder.GetChars(_textBuffer, 0, _textLength, characters, 0, flush: false);
            foreach (var rune in new string(characters, 0, count).EnumerateRunes())
            {
                _screen.PutRune(rune);
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(characters);
            _textLength = 0;
        }

        return true;
    }

    private void AppendText(byte value)
    {
        if (_textLength == _textBuffer.Length)
        {
            Array.Resize(ref _textBuffer, _textBuffer.Length * 2);
        }

        _textBuffer[_textLength++] = value;
    }

    private static List<int?> ParseParameters(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }

        return value.Split(';').Select(static part => int.TryParse(part, out var number) ? (int?)number : null).ToList();
    }

    private static int Count(IReadOnlyList<int?> parameters, int index) =>
        Value(parameters, index, 1) is 0 ? 1 : Value(parameters, index, 1);

    private static int Position(IReadOnlyList<int?> parameters, int index, int fallback = 1) =>
        Value(parameters, index, fallback) is 0 ? fallback : Value(parameters, index, fallback);

    private static int Value(IReadOnlyList<int?> parameters, int index, int fallback) =>
        index < parameters.Count && parameters[index].HasValue ? parameters[index]!.Value : fallback;

    private static TerminalColor ParseExtendedColor(IReadOnlyList<int?> parameters, ref int index, TerminalColor fallback)
    {
        if (index + 1 >= parameters.Count)
        {
            return fallback;
        }

        var mode = parameters[++index] ?? -1;
        if (mode == 5 && index + 1 < parameters.Count)
        {
            return TerminalColor.Indexed((byte)Math.Clamp(parameters[++index] ?? 0, 0, 255));
        }

        if (mode == 2 && index + 3 < parameters.Count)
        {
            var red = (byte)Math.Clamp(parameters[++index] ?? 0, 0, 255);
            var green = (byte)Math.Clamp(parameters[++index] ?? 0, 0, 255);
            var blue = (byte)Math.Clamp(parameters[++index] ?? 0, 0, 255);
            return TerminalColor.Rgb(red, green, blue);
        }

        return fallback;
    }

    private enum ParserState
    {
        Ground,
        Escape,
        EscapeIgnore,
        Csi,
        Osc,
        OscEscape
    }
}
