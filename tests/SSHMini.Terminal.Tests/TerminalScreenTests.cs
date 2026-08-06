using System.Text;
using SSHMini.Terminal;
using Xunit;

namespace SSHMini.Terminal.Tests;

public sealed class TerminalScreenTests
{
    [Fact]
    public void Process_RendersAsciiAndUtf8Chinese()
    {
        var screen = new TerminalScreen(16, 2);
        var parser = new VtParser(screen);

        Process(parser, "hello Chinese");
        Process(parser, "\r中文");

        Assert.Equal("中文o Chinese", Text(screen, 0));
    }

    [Fact]
    public void Process_AdvancesCursorByTwoCellsForChineseInput()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        Process(parser, "中a");

        Assert.True(screen.GetVisibleLine(0)[1].IsWideContinuation);
        Assert.Equal(3, screen.CursorColumn);
    }

    [Fact]
    public void Process_AppliesAnsi256AndTrueColorStyles()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        Process(parser, "\u001b[31;1;4;7mA\u001b[38;2;1;2;3;48;5;200mB");

        var firstStyle = screen.GetStyle(screen.GetVisibleLine(0)[0].StyleId);
        Assert.Equal(TerminalColor.Indexed(1), firstStyle.Foreground);
        Assert.True(firstStyle.Bold);
        Assert.True(firstStyle.Underline);
        Assert.True(firstStyle.Inverse);

        var secondStyle = screen.GetStyle(screen.GetVisibleLine(0)[1].StyleId);
        Assert.Equal(TerminalColor.Rgb(1, 2, 3), secondStyle.Foreground);
        Assert.Equal(TerminalColor.Indexed(200), secondStyle.Background);
    }

    [Fact]
    public void Process_MovesCursorAndErasesLine()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        Process(parser, "abc\rX\u001b[1CZ\u001b[1D\u001b[K");

        Assert.Equal("Xb", Text(screen, 0));
    }

    [Fact]
    public void Process_SwitchesAlternateScreenAndRestoresPrimary()
    {
        var screen = new TerminalScreen(12, 2);
        var parser = new VtParser(screen);

        Process(parser, "primary\u001b[?1049halt");
        Assert.True(screen.IsAlternateBufferActive);
        Assert.Equal("alt", Text(screen, 0));

        Process(parser, "\u001b[?1049l");
        Assert.False(screen.IsAlternateBufferActive);
        Assert.Equal("primary", Text(screen, 0));
    }

    [Fact]
    public void Process_HandlesBackspaceLineFeedAndTab()
    {
        var screen = new TerminalScreen(16, 2);
        var parser = new VtParser(screen);

        Process(parser, "abc\bX\nY\tZ");

        Assert.Equal("abX", Text(screen, 0));
        Assert.Equal("   Y    Z", Text(screen, 1));
    }

    [Fact]
    public void Process_TrimsScrollbackAtConfiguredCapacity()
    {
        var screen = new TerminalScreen(8, 2, scrollbackCapacity: 2);
        var parser = new VtParser(screen);

        Process(parser, "one\r\ntwo\r\nthree\r\nfour\r\nfive\r\n");

        Assert.Equal(2, screen.ScrollbackCount);
        screen.ScrollViewport(2);
        Assert.Equal("three", Text(screen, 0));
        Assert.Equal("four", Text(screen, 1));
    }

    [Fact]
    public void Process_ParsesAnsiSequenceSplitAcrossInputChunks()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        parser.Process("\u001b[3"u8);
        parser.Process("1mX"u8);

        var style = screen.GetStyle(screen.GetVisibleLine(0)[0].StyleId);
        Assert.Equal(TerminalColor.Indexed(1), style.Foreground);
        Assert.Equal("X", Text(screen, 0));
    }

    [Fact]
    public void Process_IgnoresUnknownSequenceWithoutDisplayingControls()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        Process(parser, "\u001b[?9999hOK");

        Assert.Equal("OK", Text(screen, 0));
    }

    [Fact]
    public void Process_UpdatesOscWindowTitle()
    {
        var screen = new TerminalScreen(8, 1);
        var parser = new VtParser(screen);

        Process(parser, "\u001b]2;SSHMini local\a");

        Assert.Equal("SSHMini local", screen.Title);
    }

    [Fact]
    public void InputEncoder_UsesApplicationCursorAndBracketedPasteModes()
    {
        Assert.Equal("\u001bOA"u8.ToArray(), TerminalInputEncoder.EncodeKey(TerminalKey.Up, applicationCursorKeys: true));
        Assert.Equal("\u001b[200~one\ntwo\u001b[201~", Encoding.UTF8.GetString(TerminalInputEncoder.EncodeText("one\ntwo", bracketedPaste: true)));
    }

    private static void Process(VtParser parser, string text) => parser.Process(Encoding.UTF8.GetBytes(text));

    private static string Text(TerminalScreen screen, int row)
    {
        var line = screen.GetVisibleLine(row);
        var builder = new StringBuilder();
        for (var column = 0; column < line.Columns; column++)
        {
            var cell = line[column];
            if (cell.IsWideContinuation)
            {
                continue;
            }

            builder.Append(cell.CodePoint == 0 ? ' ' : char.ConvertFromUtf32(cell.CodePoint));
        }

        return builder.ToString().TrimEnd();
    }
}
