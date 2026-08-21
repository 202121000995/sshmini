using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using SSHMini.App.Models;
using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class TerminalWorkspaceViewModel : ViewModelBase, IAsyncDisposable
{
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#10B981"));
    private static readonly IBrush AmberBrush = new SolidColorBrush(Color.Parse("#F59E0B"));
    private static readonly IBrush GrayBrush = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#EF4444"));

    private string _terminalFont = "Menlo, Monaco, Cascadia Mono, Consolas";
    private double _terminalFontSize = 14;
    private double _terminalLineHeight = 1.1;
    private CursorStyle _cursorStyle = CursorStyle.Block;
    private bool _cursorBlink = true;
    private Color _defaultForeground = Color.Parse("#ABB2BF");
    private Color _defaultBackground = Color.Parse("#1E222B");
    private IBrush _terminalBackground = new SolidColorBrush(Color.Parse("#1E222B"));
    private IBrush _headerBackground = new SolidColorBrush(Color.Parse("#181B22"));
    private IBrush _commandBarBackground = new SolidColorBrush(Color.Parse("#14171D"));
    private IBrush _terminalBorder = new SolidColorBrush(Color.Parse("#2C313C"));
    private IBrush _primaryText = new SolidColorBrush(Color.Parse("#ECEFF4"));
    private IBrush _mutedText = new SolidColorBrush(Color.Parse("#828997"));
    private IBrush _onlineText = new SolidColorBrush(Color.Parse("#98C379"));
    private IBrush _commandBackground = new SolidColorBrush(Color.Parse("#282C34"));
    private IBrush _commandBorder = new SolidColorBrush(Color.Parse("#3E4451"));
    private IBrush _commandText = new SolidColorBrush(Color.Parse("#DCDFE4"));
    private readonly List<QuickCommand> _allCommands = [];
    private string _quickCommandSearchText = string.Empty;
    private QuickCommand? _selectedQuickCommand;
    private TerminalThemePreset _selectedTheme = TerminalThemePreset.Default;

    public TerminalWorkspaceViewModel(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        Sftp = new SftpFileManagerViewModel(Session.Sftp);
        Session.PropertyChanged += OnSessionPropertyChanged;
        ApplySettings(settings);
        UpdateCommands(commands);
    }

    public SessionTabViewModel Session { get; }

    public SftpFileManagerViewModel Sftp { get; }

    public ObservableCollection<QuickCommand> Commands { get; } = [];

    public IReadOnlyList<TerminalThemePreset> AvailableThemes => TerminalThemePreset.AllPresets;

    public TerminalThemePreset SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (SetProperty(ref _selectedTheme, value))
            {
                ApplyThemePreset(value);
            }
        }
    }

    public IBrush StatusDotBrush => Session.State switch
    {
        SessionState.Connected => GreenBrush,
        SessionState.Connecting => AmberBrush,
        SessionState.Disconnecting => GrayBrush,
        SessionState.Disconnected => GrayBrush,
        SessionState.Failed => RedBrush,
        _ => GrayBrush
    };

    public string StatusText => Session.State switch
    {
        SessionState.Connected => "已连接 (SSH2)",
        SessionState.Connecting => "正在连接...",
        SessionState.Disconnecting => "正在断开...",
        SessionState.Disconnected => "已断开",
        SessionState.Failed => "连接失败",
        _ => "准备就绪"
    };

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

        var targetPreset = TerminalThemePreset.AllPresets.FirstOrDefault(p =>
            string.Equals(p.Name, settings.TerminalThemePreset, StringComparison.OrdinalIgnoreCase))
            ?? (settings.Theme == ApplicationTheme.Light
                ? TerminalThemePreset.AllPresets.First(p => p.Name == "Clean Light")
                : TerminalThemePreset.Default);
        SelectedTheme = targetPreset;

        lock (Session.Screen.SynchronizationRoot)
        {
            Session.Screen.SetScrollbackCapacity(settings.ScrollbackLines);
        }
    }

    public void ApplyThemePreset(TerminalThemePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        DefaultForeground = preset.ForegroundColor;
        DefaultBackground = preset.BackgroundColor;
        TerminalBackground = new SolidColorBrush(preset.BackgroundColor);
        HeaderBackground = new SolidColorBrush(preset.HeaderBgColor);
        CommandBarBackground = new SolidColorBrush(preset.CommandBarBgColor);
        TerminalBorder = new SolidColorBrush(preset.BorderColor);
        PrimaryText = new SolidColorBrush(preset.PrimaryTextColor);
        MutedText = new SolidColorBrush(preset.MutedTextColor);
        OnlineText = new SolidColorBrush(preset.OnlineTextColor);
        CommandBackground = new SolidColorBrush(preset.CommandBgColor);
        CommandBorder = new SolidColorBrush(preset.CommandBorderColor);
        CommandText = new SolidColorBrush(preset.CommandTextColor);
    }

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

    public ValueTask DisposeAsync()
    {
        Session.PropertyChanged -= OnSessionPropertyChanged;
        return Session.DisposeAsync();
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionTabViewModel.State))
        {
            OnPropertyChanged(nameof(StatusDotBrush));
            OnPropertyChanged(nameof(StatusText));
        }
    }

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
