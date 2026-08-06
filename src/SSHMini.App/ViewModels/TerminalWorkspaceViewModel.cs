using System.Collections.ObjectModel;
using Avalonia.Media;
using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class TerminalWorkspaceViewModel : ViewModelBase, IAsyncDisposable
{
    private string _terminalFont = "Menlo, Monaco, Cascadia Mono, Consolas";
    private double _terminalFontSize = 14;
    private double _terminalLineHeight = 1.1;
    private CursorStyle _cursorStyle = CursorStyle.Block;
    private bool _cursorBlink = true;
    private Color _defaultForeground = Color.Parse("#DDE4EA");
    private Color _defaultBackground = Color.Parse("#111318");
    private IBrush _terminalBackground = new SolidColorBrush(Color.Parse("#10161B"));
    private IBrush _headerBackground = new SolidColorBrush(Color.Parse("#161F26"));
    private IBrush _commandBarBackground = new SolidColorBrush(Color.Parse("#111A20"));
    private IBrush _terminalBorder = new SolidColorBrush(Color.Parse("#2D3A43"));
    private IBrush _primaryText = new SolidColorBrush(Color.Parse("#F3F7F8"));
    private IBrush _mutedText = new SolidColorBrush(Color.Parse("#8EA1AD"));
    private IBrush _onlineText = new SolidColorBrush(Color.Parse("#70D6B5"));
    private IBrush _commandBackground = new SolidColorBrush(Color.Parse("#203039"));
    private IBrush _commandBorder = new SolidColorBrush(Color.Parse("#314551"));
    private IBrush _commandText = new SolidColorBrush(Color.Parse("#D7E7E9"));
    private readonly List<QuickCommand> _allCommands = [];
    private string _quickCommandSearchText = string.Empty;
    private QuickCommand? _selectedQuickCommand;
    public TerminalWorkspaceViewModel(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        Sftp = new SftpFileManagerViewModel(Session.Sftp);
        ApplySettings(settings);
        UpdateCommands(commands);
    }

    public SessionTabViewModel Session { get; }

    public SftpFileManagerViewModel Sftp { get; }

    public ObservableCollection<QuickCommand> Commands { get; } = [];

    public string QuickCommandSearchText
    {
        get => _quickCommandSearchText;
        set
        {
            if (SetProperty(ref _quickCommandSearchText, value))
            {
                RefreshCommandResults();
            }
        }
    }

    public QuickCommand? SelectedQuickCommand
    {
        get => _selectedQuickCommand;
        set => SetProperty(ref _selectedQuickCommand, value);
    }

    public string ServerName => Session.Name;

    public string Endpoint => $"{Session.Profile.Username}@{Session.Profile.Host}:{Session.Profile.Port}";

    public string TerminalFont
    {
        get => _terminalFont;
        private set => SetProperty(ref _terminalFont, value);
    }

    public double TerminalFontSize
    {
        get => _terminalFontSize;
        private set => SetProperty(ref _terminalFontSize, value);
    }

    public double TerminalLineHeight
    {
        get => _terminalLineHeight;
        private set => SetProperty(ref _terminalLineHeight, value);
    }

    public CursorStyle CursorStyle
    {
        get => _cursorStyle;
        private set => SetProperty(ref _cursorStyle, value);
    }

    public bool CursorBlink
    {
        get => _cursorBlink;
        private set => SetProperty(ref _cursorBlink, value);
    }

    public bool ConfirmMultilinePaste { get; private set; } = true;

    public Color DefaultForeground
    {
        get => _defaultForeground;
        private set => SetProperty(ref _defaultForeground, value);
    }

    public Color DefaultBackground
    {
        get => _defaultBackground;
        private set => SetProperty(ref _defaultBackground, value);
    }

    public IBrush TerminalBackground
    {
        get => _terminalBackground;
        private set => SetProperty(ref _terminalBackground, value);
    }

    public IBrush HeaderBackground
    {
        get => _headerBackground;
        private set => SetProperty(ref _headerBackground, value);
    }

    public IBrush CommandBarBackground
    {
        get => _commandBarBackground;
        private set => SetProperty(ref _commandBarBackground, value);
    }

    public IBrush TerminalBorder
    {
        get => _terminalBorder;
        private set => SetProperty(ref _terminalBorder, value);
    }

    public IBrush PrimaryText
    {
        get => _primaryText;
        private set => SetProperty(ref _primaryText, value);
    }

    public IBrush MutedText
    {
        get => _mutedText;
        private set => SetProperty(ref _mutedText, value);
    }

    public IBrush OnlineText
    {
        get => _onlineText;
        private set => SetProperty(ref _onlineText, value);
    }

    public IBrush CommandBackground
    {
        get => _commandBackground;
        private set => SetProperty(ref _commandBackground, value);
    }

    public IBrush CommandBorder
    {
        get => _commandBorder;
        private set => SetProperty(ref _commandBorder, value);
    }

    public IBrush CommandText
    {
        get => _commandText;
        private set => SetProperty(ref _commandText, value);
    }

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        TerminalFont = string.IsNullOrWhiteSpace(settings.TerminalFont)
            ? "Menlo, Monaco, Cascadia Mono, Consolas"
            : settings.TerminalFont;
        TerminalFontSize = settings.TerminalFontSize;
        TerminalLineHeight = settings.TerminalLineHeight;
        CursorStyle = settings.CursorStyle;
        CursorBlink = settings.CursorBlink;
        ConfirmMultilinePaste = settings.ConfirmMultilinePaste;
        ApplyPalette(settings.Theme == ApplicationTheme.Light);
        lock (Session.Screen.SynchronizationRoot)
        {
            Session.Screen.SetScrollbackCapacity(settings.ScrollbackLines);
        }
    }

    private void ApplyPalette(bool light)
    {
        DefaultForeground = Color.Parse(light ? "#17212B" : "#DDE4EA");
        DefaultBackground = Color.Parse(light ? "#FFFFFF" : "#111318");
        TerminalBackground = Brush(light ? "#FFFFFF" : "#10161B");
        HeaderBackground = Brush(light ? "#F7F9FA" : "#161F26");
        CommandBarBackground = Brush(light ? "#F1F4F6" : "#111A20");
        TerminalBorder = Brush(light ? "#D7E0E5" : "#2D3A43");
        PrimaryText = Brush(light ? "#17212B" : "#F3F7F8");
        MutedText = Brush(light ? "#667785" : "#8EA1AD");
        OnlineText = Brush(light ? "#0F766E" : "#70D6B5");
        CommandBackground = Brush(light ? "#FFFFFF" : "#203039");
        CommandBorder = Brush(light ? "#C9D3DA" : "#314551");
        CommandText = Brush(light ? "#24313B" : "#D7E7E9");
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));

    public void UpdateCommands(IEnumerable<QuickCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _allCommands.Clear();
        _allCommands.AddRange(commands
            .OrderBy(static command => command.SortOrder)
            .ThenBy(static command => command.Name, StringComparer.OrdinalIgnoreCase)
            .Select(CloneCommand)
            .ToList());
        RefreshCommandResults();
    }

    public ValueTask DisposeAsync() => Session.DisposeAsync();

    private void RefreshCommandResults()
    {
        var selectedId = SelectedQuickCommand?.Id;
        var query = QuickCommandSearchText.Trim();
        var next = _allCommands
            .Where(command => string.IsNullOrEmpty(query)
                || command.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || command.Command.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(CloneCommand)
            .ToList();
        Commands.Clear();
        foreach (var command in next)
        {
            Commands.Add(command);
        }

        SelectedQuickCommand = selectedId is null
            ? null
            : Commands.FirstOrDefault(command => string.Equals(command.Id, selectedId, StringComparison.Ordinal));
    }

    private static QuickCommand CloneCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };
}
