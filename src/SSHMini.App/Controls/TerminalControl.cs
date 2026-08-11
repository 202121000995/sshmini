using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;
using TerminalCursorStyle = SSHMini.Core.Models.CursorStyle;

namespace SSHMini.App.Controls;

/// <summary>Renders a terminal screen directly from its cell buffer without per-character controls.</summary>
public sealed class TerminalControl : Control
{
    private const double DefaultCellWidth = 8;
    private const double DefaultCellHeight = 18;
    private static readonly Color[] AnsiColors =
    [
        Color.Parse("#282c34"), Color.Parse("#e06c75"), Color.Parse("#98c379"), Color.Parse("#e5c07b"),
        Color.Parse("#61afef"), Color.Parse("#c678dd"), Color.Parse("#56b6c2"), Color.Parse("#dcdfe4"),
        Color.Parse("#5c6370"), Color.Parse("#e06c75"), Color.Parse("#98c379"), Color.Parse("#e5c07b"),
        Color.Parse("#61afef"), Color.Parse("#c678dd"), Color.Parse("#56b6c2"), Color.Parse("#ffffff")
    ];

    private EventHandler? _screenChangedHandler;
    private int _redrawQueued;
    private double _cellWidth = DefaultCellWidth;
    private double _cellHeight = DefaultCellHeight;
    private SelectionPosition? _selectionStart;
    private SelectionPosition? _selectionEnd;
    private readonly DispatcherTimer _cursorBlinkTimer;
    private readonly TerminalTextInputMethodClient _inputMethodClient;
    private string? _preeditText;

    static TerminalControl()
    {
        InputElement.TextInputMethodClientRequestedEvent.AddClassHandler<TerminalControl>(
            static (terminal, eventArgs) => eventArgs.Client = terminal._inputMethodClient);
    }

    public static readonly StyledProperty<TerminalScreen?> ScreenProperty =
        AvaloniaProperty.Register<TerminalControl, TerminalScreen?>(nameof(Screen));

    public static readonly StyledProperty<string> TerminalFontFamilyProperty =
        AvaloniaProperty.Register<TerminalControl, string>(nameof(TerminalFontFamily), "Menlo, Monaco, Cascadia Mono, Consolas");

    public static readonly StyledProperty<double> TerminalFontSizeProperty =
        AvaloniaProperty.Register<TerminalControl, double>(nameof(TerminalFontSize), 13d);

    public static readonly StyledProperty<double> TerminalLineHeightProperty =
        AvaloniaProperty.Register<TerminalControl, double>(nameof(TerminalLineHeight), 1.2d);

    public static readonly StyledProperty<TerminalCursorStyle> CursorStyleProperty =
        AvaloniaProperty.Register<TerminalControl, TerminalCursorStyle>(nameof(CursorStyle), TerminalCursorStyle.Block);

    public static readonly StyledProperty<bool> CursorBlinkProperty =
        AvaloniaProperty.Register<TerminalControl, bool>(nameof(CursorBlink), true);

    public static readonly StyledProperty<Color> DefaultForegroundProperty =
        AvaloniaProperty.Register<TerminalControl, Color>(nameof(DefaultForeground), Color.Parse("#dcdfe4"));

    public static readonly StyledProperty<Color> DefaultBackgroundProperty =
        AvaloniaProperty.Register<TerminalControl, Color>(nameof(DefaultBackground), Color.Parse("#111318"));

    public TerminalControl()
    {
        _inputMethodClient = new TerminalTextInputMethodClient(this);
        Focusable = true;
        InputMethod.SetIsInputMethodEnabled(this, true);
        TextInputOptions.SetContentType(this, TextInputContentType.Normal);
        TextInputOptions.SetMultiline(this, true);
        _cursorBlinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _cursorBlinkTimer.Tick += OnCursorBlinkTimerTick;
    }

    public event EventHandler<ReadOnlyMemory<byte>>? InputEncoded;

    public event EventHandler<TerminalSize>? TerminalSizeChanged;

    public event EventHandler<TerminalPasteEventArgs>? PasteRequested;

    public TerminalScreen? Screen
    {
        get => GetValue(ScreenProperty);
        set => SetValue(ScreenProperty, value);
    }

    public string TerminalFontFamily
    {
        get => GetValue(TerminalFontFamilyProperty);
        set => SetValue(TerminalFontFamilyProperty, value);
    }

    public double TerminalFontSize
    {
        get => GetValue(TerminalFontSizeProperty);
        set => SetValue(TerminalFontSizeProperty, value);
    }

    public double TerminalLineHeight
    {
        get => GetValue(TerminalLineHeightProperty);
        set => SetValue(TerminalLineHeightProperty, value);
    }

    public TerminalCursorStyle CursorStyle
    {
        get => GetValue(CursorStyleProperty);
        set => SetValue(CursorStyleProperty, value);
    }

    public bool CursorBlink
    {
        get => GetValue(CursorBlinkProperty);
        set => SetValue(CursorBlinkProperty, value);
    }

    public Color DefaultForeground
    {
        get => GetValue(DefaultForegroundProperty);
        set => SetValue(DefaultForegroundProperty, value);
    }

    public Color DefaultBackground
    {
        get => GetValue(DefaultBackgroundProperty);
        set => SetValue(DefaultBackgroundProperty, value);
    }

    public TerminalSize GetTerminalSize()
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var columns = Math.Max(1, (int)(Bounds.Width / _cellWidth));
        var rows = Math.Max(1, (int)(Bounds.Height / _cellHeight));
        return new TerminalSize(columns, rows, (int)(Bounds.Width * scaling), (int)(Bounds.Height * scaling));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ScreenProperty)
        {
            DetachScreen(change.GetOldValue<TerminalScreen?>());
            AttachScreen(change.GetNewValue<TerminalScreen?>());
            QueueRedraw();
        }
        else if (change.Property == TerminalFontFamilyProperty
            || change.Property == TerminalFontSizeProperty
            || change.Property == TerminalLineHeightProperty)
        {
            UpdateCellMetrics();
            SynchronizeSize();
            QueueRedraw();
        }
        else if (change.Property == CursorStyleProperty || change.Property == CursorBlinkProperty)
        {
            QueueRedraw();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs eventArgs)
    {
        base.OnSizeChanged(eventArgs);
        SynchronizeSize();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs eventArgs)
    {
        base.OnAttachedToVisualTree(eventArgs);
        _cursorBlinkTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs eventArgs)
    {
        _cursorBlinkTimer.Stop();
        base.OnDetachedFromVisualTree(eventArgs);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(new SolidColorBrush(DefaultBackground), Bounds);

        var screen = Screen;
        if (screen is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        UpdateCellMetrics();
        lock (screen.SynchronizationRoot)
        {
            RenderBackgrounds(context, screen);
            RenderSelection(context, screen);
            RenderText(context, screen);
            RenderPreedit(context, screen);
            RenderCursor(context, screen);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs eventArgs)
    {
        base.OnPointerPressed(eventArgs);
        Focus();

        if (eventArgs.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _selectionStart = GetSelectionPosition(eventArgs.GetPosition(this));
            _selectionEnd = _selectionStart;
            eventArgs.Pointer.Capture(this);
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs eventArgs)
    {
        base.OnPointerMoved(eventArgs);
        if (_selectionStart is not null && eventArgs.Pointer.Captured == this)
        {
            _selectionEnd = GetSelectionPosition(eventArgs.GetPosition(this));
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs eventArgs)
    {
        base.OnPointerReleased(eventArgs);
        if (eventArgs.Pointer.Captured == this)
        {
            eventArgs.Pointer.Capture(null);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs eventArgs)
    {
        base.OnPointerWheelChanged(eventArgs);
        var screen = Screen;
        if (screen is null)
        {
            return;
        }

        lock (screen.SynchronizationRoot)
        {
            screen.ScrollViewport((int)-Math.Sign(eventArgs.Delta.Y) * 3);
        }
    }

    protected override void OnTextInput(TextInputEventArgs eventArgs)
    {
        base.OnTextInput(eventArgs);
        var screen = Screen;
        if (screen is null || string.IsNullOrEmpty(eventArgs.Text))
        {
            return;
        }

        SetPreeditText(null);
        InputEncoded?.Invoke(this, TerminalInputEncoder.EncodeText(eventArgs.Text, bracketedPaste: false));
        eventArgs.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        var screen = Screen;
        if (screen is null)
        {
            return;
        }

        if (IsCopyGesture(eventArgs) || IsForceCopyGesture(eventArgs))
        {
            if (HasSelection)
            {
                _ = CopySelectionAsync();
            }

            if (OperatingSystem.IsMacOS() || HasSelection || IsForceCopyGesture(eventArgs))
            {
                eventArgs.Handled = true;
                return;
            }
        }

        if (IsPasteGesture(eventArgs))
        {
            _ = RequestPasteAsync();
            eventArgs.Handled = true;
            return;
        }

        if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control) && TryEncodeControl(eventArgs.Key, out var control))
        {
            InputEncoded?.Invoke(this, TerminalInputEncoder.EncodeControl(control));
            eventArgs.Handled = true;
            return;
        }

        if (TryMapKey(eventArgs.Key, out var terminalKey))
        {
            InputEncoded?.Invoke(this, TerminalInputEncoder.EncodeKey(terminalKey, screen.ApplicationCursorKeys));
            eventArgs.Handled = true;
        }
    }

    private void AttachScreen(TerminalScreen? screen)
    {
        if (screen is null)
        {
            return;
        }

        _screenChangedHandler = (_, _) => QueueRedraw();
        screen.Changed += _screenChangedHandler;
        SynchronizeSize();
    }

    private void DetachScreen(TerminalScreen? screen)
    {
        if (screen is not null && _screenChangedHandler is not null)
        {
            screen.Changed -= _screenChangedHandler;
        }

        _screenChangedHandler = null;
    }

    private void QueueRedraw()
    {
        if (Interlocked.Exchange(ref _redrawQueued, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _redrawQueued, 0);
            _inputMethodClient.NotifyCursorRectangleChanged();
            InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    private void SynchronizeSize()
    {
        var screen = Screen;
        if (screen is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        UpdateCellMetrics();
        var size = GetTerminalSize();
        lock (screen.SynchronizationRoot)
        {
            screen.Resize(size.Columns, size.Rows);
        }

        TerminalSizeChanged?.Invoke(this, size);
    }

    private void UpdateCellMetrics()
    {
        var typeface = new Typeface(new FontFamily(TerminalFontFamily));
        var measurement = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, TerminalFontSize, Brushes.Transparent);
        _cellWidth = Math.Max(1, measurement.Width);
        _cellHeight = Math.Max(1, TerminalFontSize * TerminalLineHeight);
    }

    private void RenderBackgrounds(DrawingContext context, TerminalScreen screen)
    {
        var overlap = 1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        for (var row = 0; row < screen.Rows; row++)
        {
            var line = screen.GetVisibleLine(row);
            var runStart = 0;
            var runBackground = DefaultBackground;
            for (var column = 0; column <= screen.Columns; column++)
            {
                var background = column < screen.Columns
                    ? ResolveBackground(screen.GetStyle(line[column].StyleId))
                    : DefaultBackground;
                if (background == runBackground)
                {
                    continue;
                }

                if (runBackground != DefaultBackground)
                {
                    context.FillRectangle(
                        new SolidColorBrush(runBackground),
                        new Rect(
                            runStart * _cellWidth,
                            row * _cellHeight,
                            ((column - runStart) * _cellWidth) + overlap,
                            _cellHeight + overlap));
                }

                runStart = column;
                runBackground = background;
            }
        }
    }

    private void RenderSelection(DrawingContext context, TerminalScreen screen)
    {
        if (!TryGetSelection(out var start, out var end))
        {
            return;
        }

        var brush = new SolidColorBrush(Color.Parse("#3d6fa8"));
        for (var row = start.Row; row <= end.Row; row++)
        {
            var firstColumn = row == start.Row ? start.Column : 0;
            var lastColumn = row == end.Row ? end.Column : screen.Columns - 1;
            context.FillRectangle(brush, new Rect(
                firstColumn * _cellWidth,
                row * _cellHeight,
                (lastColumn - firstColumn + 1) * _cellWidth,
                _cellHeight));
        }
    }

    private void RenderText(DrawingContext context, TerminalScreen screen)
    {
        var typeface = new Typeface(new FontFamily(TerminalFontFamily));
        var italicTypeface = new Typeface(new FontFamily(TerminalFontFamily), FontStyle.Italic);
        for (var row = 0; row < screen.Rows; row++)
        {
            var line = screen.GetVisibleLine(row);
            var run = new StringBuilder();
            TerminalStyle? runStyle = null;
            var runColumn = 0;
            var runCellCount = 0;

            void FlushRun()
            {
                if (run.Length == 0 || runStyle is null)
                {
                    return;
                }

                var style = runStyle.Value;
                var foreground = ResolveForeground(style);
                var activeTypeface = style.Italic ? italicTypeface : typeface;
                var formatted = new FormattedText(
                    run.ToString(),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    activeTypeface,
                    TerminalFontSize,
                    new SolidColorBrush(foreground));
                var origin = new Point(runColumn * _cellWidth, row * _cellHeight);
                var targetCellWidth = runCellCount * _cellWidth;
                context.DrawText(formatted, origin);

                if (style.Underline)
                {
                    context.DrawLine(new Pen(new SolidColorBrush(foreground), 1),
                        new Point(origin.X, origin.Y + _cellHeight - 2),
                        new Point(origin.X + targetCellWidth, origin.Y + _cellHeight - 2));
                }

                if (style.Strikethrough)
                {
                    var targetWidth = runCellCount * _cellWidth;
                    context.DrawLine(new Pen(new SolidColorBrush(foreground), 1),
                        new Point(origin.X, origin.Y + _cellHeight / 2),
                        new Point(origin.X + targetWidth, origin.Y + _cellHeight / 2));
                }

                run.Clear();
                runStyle = null;
                runCellCount = 0;
            }

            for (var column = 0; column < screen.Columns; column++)
            {
                var cell = line[column];
                if (cell.CodePoint == 0 || cell.IsWideContinuation)
                {
                    FlushRun();
                    continue;
                }

                var style = screen.GetStyle(cell.StyleId);
                if (runStyle is not null && runStyle.Value != style)
                {
                    FlushRun();
                }

                if (column + 1 < screen.Columns && line[column + 1].IsWideContinuation)
                {
                    FlushRun();
                    RenderWideText(
                        context,
                        char.ConvertFromUtf32(cell.CodePoint),
                        style,
                        typeface,
                        italicTypeface,
                        new Point(column * _cellWidth, row * _cellHeight));
                    continue;
                }

                if (run.Length == 0)
                {
                    runColumn = column;
                    runStyle = style;
                }

                run.Append(char.ConvertFromUtf32(cell.CodePoint));
                runCellCount++;
            }

            FlushRun();
        }
    }

    private void RenderWideText(
        DrawingContext context,
        string text,
        TerminalStyle style,
        Typeface typeface,
        Typeface italicTypeface,
        Point origin)
    {
        var foreground = ResolveForeground(style);
        var activeTypeface = style.Italic ? italicTypeface : typeface;
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            activeTypeface,
            TerminalFontSize,
            new SolidColorBrush(foreground));
        var targetCellWidth = 2 * _cellWidth;
        context.DrawText(formatted, origin);

        if (style.Underline)
        {
            context.DrawLine(
                new Pen(new SolidColorBrush(foreground), 1),
                new Point(origin.X, origin.Y + _cellHeight - 2),
                new Point(origin.X + targetCellWidth, origin.Y + _cellHeight - 2));
        }

        if (style.Strikethrough)
        {
            var targetWidth = 2 * _cellWidth;
            context.DrawLine(
                new Pen(new SolidColorBrush(foreground), 1),
                new Point(origin.X, origin.Y + _cellHeight / 2),
                new Point(origin.X + targetWidth, origin.Y + _cellHeight / 2));
        }
    }

    private void RenderPreedit(DrawingContext context, TerminalScreen screen)
    {
        if (string.IsNullOrEmpty(_preeditText) || screen.ScrollOffset != 0)
        {
            return;
        }

        var formatted = new FormattedText(
            _preeditText,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily(TerminalFontFamily)),
            TerminalFontSize,
            new SolidColorBrush(DefaultForeground));
        var origin = new Point(screen.CursorColumn * _cellWidth, screen.CursorRow * _cellHeight);
        context.DrawText(formatted, origin);
        context.DrawLine(
            new Pen(new SolidColorBrush(DefaultForeground), 1),
            new Point(origin.X, origin.Y + _cellHeight - 2),
            new Point(origin.X + formatted.Width, origin.Y + _cellHeight - 2));
    }

    private void RenderCursor(DrawingContext context, TerminalScreen screen)
    {
        if (!screen.CursorVisible || screen.ScrollOffset != 0 || (CursorBlink && (Environment.TickCount64 / 500) % 2 == 0))
        {
            return;
        }

        var cursorColor = DefaultForeground;
        var bounds = CellBounds(screen.CursorColumn, screen.CursorRow);
        var brush = new SolidColorBrush(cursorColor);
        switch (CursorStyle)
        {
            case TerminalCursorStyle.Beam:
                context.FillRectangle(brush, new Rect(bounds.X, bounds.Y, Math.Min(2, bounds.Width), bounds.Height));
                break;
            case TerminalCursorStyle.Underline:
                context.FillRectangle(brush, new Rect(bounds.X, bounds.Bottom - Math.Min(2, bounds.Height), bounds.Width, Math.Min(2, bounds.Height)));
                break;
            default:
                context.FillRectangle(brush, bounds);
                break;
        }
    }

    private void OnCursorBlinkTimerTick(object? sender, EventArgs eventArgs)
    {
        if (CursorBlink)
        {
            InvalidateVisual();
        }
    }

    private Rect CellBounds(int column, int row) => new(column * _cellWidth, row * _cellHeight, _cellWidth, _cellHeight);

    private Rect GetInputMethodCursorRectangle()
    {
        var screen = Screen;
        if (screen is null)
        {
            return default;
        }

        lock (screen.SynchronizationRoot)
        {
            return CellBounds(screen.CursorColumn, screen.CursorRow);
        }
    }

    private void SetPreeditText(string? text)
    {
        text = string.IsNullOrEmpty(text) ? null : text;
        if (string.Equals(_preeditText, text, StringComparison.Ordinal))
        {
            return;
        }

        _preeditText = text;
        QueueRedraw();
    }

    private Color ResolveForeground(TerminalStyle style)
    {
        var color = style.Inverse ? ResolveColor(style.Background, DefaultBackground) : ResolveColor(style.Foreground, DefaultForeground);
        if (style.Dim)
        {
            var bg = ResolveBackground(style);
            color = Color.FromRgb(
                (byte)((color.R + bg.R) / 2),
                (byte)((color.G + bg.G) / 2),
                (byte)((color.B + bg.B) / 2));
        }

        return color;
    }

    private Color ResolveBackground(TerminalStyle style) => style.Inverse ? ResolveColor(style.Foreground, DefaultForeground) : ResolveColor(style.Background, DefaultBackground);

    private static Color ResolveColor(TerminalColor color, Color fallback)
    {
        if (color.Kind == TerminalColorKind.Default)
        {
            return fallback;
        }

        if (color.Kind == TerminalColorKind.Rgb)
        {
            return Color.FromRgb(color.Red, color.Green, color.Blue);
        }

        var index = color.Index;
        if (index < AnsiColors.Length)
        {
            return AnsiColors[index];
        }

        if (index is >= 16 and <= 231)
        {
            var value = index - 16;
            var red = value / 36;
            var green = (value / 6) % 6;
            var blue = value % 6;
            return Color.FromRgb(CubeColor(red), CubeColor(green), CubeColor(blue));
        }

        var grayscale = (byte)(8 + ((index - 232) * 10));
        return Color.FromRgb(grayscale, grayscale, grayscale);
    }

    private static byte CubeColor(int value) => value == 0 ? (byte)0 : (byte)(55 + (value * 40));

    private static bool TryEncodeControl(Key key, out char control)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            control = (char)('A' + (key - Key.A));
            return true;
        }

        control = default;
        return false;
    }

    private static bool TryMapKey(Key key, out TerminalKey terminalKey)
    {
        terminalKey = key switch
        {
            Key.Enter => TerminalKey.Enter,
            Key.Tab => TerminalKey.Tab,
            Key.Back => TerminalKey.Backspace,
            Key.Escape => TerminalKey.Escape,
            Key.Up => TerminalKey.Up,
            Key.Down => TerminalKey.Down,
            Key.Right => TerminalKey.Right,
            Key.Left => TerminalKey.Left,
            Key.Home => TerminalKey.Home,
            Key.End => TerminalKey.End,
            Key.Delete => TerminalKey.Delete,
            Key.PageUp => TerminalKey.PageUp,
            Key.PageDown => TerminalKey.PageDown,
            _ => default
        };

        return key is Key.Enter or Key.Tab or Key.Back or Key.Escape or Key.Up or Key.Down or Key.Right or Key.Left or Key.Home or Key.End or Key.Delete or Key.PageUp or Key.PageDown;
    }

    private bool HasSelection => TryGetSelection(out _, out _);

    private SelectionPosition GetSelectionPosition(Point position)
    {
        var screen = Screen;
        if (screen is null)
        {
            return default;
        }

        return new SelectionPosition(
            Math.Clamp((int)(position.X / _cellWidth), 0, screen.Columns - 1),
            Math.Clamp((int)(position.Y / _cellHeight), 0, screen.Rows - 1));
    }

    private bool TryGetSelection(out SelectionPosition start, out SelectionPosition end)
    {
        start = default;
        end = default;
        if (_selectionStart is null || _selectionEnd is null || _selectionStart == _selectionEnd)
        {
            return false;
        }

        start = _selectionStart.Value;
        end = _selectionEnd.Value;
        if (end.Row < start.Row || (end.Row == start.Row && end.Column < start.Column))
        {
            (start, end) = (end, start);
        }

        return true;
    }

    private async Task CopySelectionAsync()
    {
        var selectedText = GetSelectedText();
        if (string.IsNullOrEmpty(selectedText))
        {
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(selectedText);
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal copy failed: {exception.GetType().Name}.");
        }
    }

    private async Task RequestPasteAsync()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            var text = clipboard is null ? null : await clipboard.TryGetTextAsync();
            if (!string.IsNullOrEmpty(text))
            {
                PasteRequested?.Invoke(this, new TerminalPasteEventArgs(text));
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Terminal paste failed: {exception.GetType().Name}.");
        }
    }

    private string GetSelectedText()
    {
        var screen = Screen;
        if (screen is null || !TryGetSelection(out var start, out var end))
        {
            return string.Empty;
        }

        var lines = new List<string>();
        lock (screen.SynchronizationRoot)
        {
            for (var row = start.Row; row <= end.Row; row++)
            {
                var line = screen.GetVisibleLine(row);
                var firstColumn = row == start.Row ? start.Column : 0;
                var lastColumn = row == end.Row ? end.Column : screen.Columns - 1;
                var text = new StringBuilder();
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    var cell = line[column];
                    if (!cell.IsWideContinuation)
                    {
                        text.Append(cell.CodePoint == 0 ? ' ' : char.ConvertFromUtf32(cell.CodePoint));
                    }
                }

                lines.Add(text.ToString().TrimEnd());
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static bool IsCopyGesture(KeyEventArgs eventArgs) =>
        eventArgs.Key == Key.C
        && eventArgs.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    private static bool IsForceCopyGesture(KeyEventArgs eventArgs) =>
        eventArgs.Key == Key.C
        && eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control)
        && eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift);

    private static bool IsPasteGesture(KeyEventArgs eventArgs) =>
        eventArgs.Key == Key.V
        && eventArgs.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    private readonly record struct SelectionPosition(int Column, int Row);

    private sealed class TerminalTextInputMethodClient : TextInputMethodClient
    {
        private readonly TerminalControl _owner;

        public TerminalTextInputMethodClient(TerminalControl owner) => _owner = owner;

        public override Visual TextViewVisual => _owner;

        public override bool SupportsPreedit => true;

        public override bool SupportsSurroundingText => false;

        public override string SurroundingText => string.Empty;

        public override Rect CursorRectangle => _owner.GetInputMethodCursorRectangle();

        public override TextSelection Selection
        {
            get => default;
            set { }
        }

        public override void SetPreeditText(string? preeditText) => _owner.SetPreeditText(preeditText);

        public override void SetPreeditText(string? preeditText, int? cursorPosition) => _owner.SetPreeditText(preeditText);

        public void NotifyCursorRectangleChanged() => RaiseCursorRectangleChanged();
    }
}

/// <summary>Contains clipboard text that the terminal host may approve before writing to a session.</summary>
public sealed class TerminalPasteEventArgs(string text) : EventArgs
{
    public string Text { get; } = text;

    public int LineCount { get; } = text.Count(static character => character == '\n') + 1;
}
