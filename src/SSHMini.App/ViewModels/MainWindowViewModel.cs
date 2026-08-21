using System.Collections.ObjectModel;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Core.Validation;

namespace SSHMini.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private const int SearchDebounceMilliseconds = 200;
    private readonly ServerProfileRepository _repository;
    private readonly ServerGroupRepository _groupRepository;
    private readonly PrivateKeyRepository _privateKeyRepository;
    private readonly ProxyDefinitionRepository _proxyRepository;
    private readonly SyncRemoteRepository _syncRemoteRepository;
    private readonly QuickCommandRepository _quickCommandRepository;
    private readonly AppSettingsRepository _settingsRepository;
    private readonly ConfigurationImportExportService _configurationImportExportService;
    private readonly List<ServerProfile> _profiles = [];
    private readonly List<ServerGroup> _groups = [];
    private readonly List<PrivateKeyIdentity> _privateKeys = [];
    private readonly List<ProxyDefinition> _proxies = [];
    private readonly List<SyncRemoteConnection> _syncRemotes = [];
    private readonly List<QuickCommand> _quickCommands = [];
    private AppSettings _settings = new();
    private string _terminalFont = DefaultTerminalFont;
    private double _terminalFontSize = 14;
    private double _terminalLineHeight = 1.1;
    private CursorStyle _cursorStyle = CursorStyle.Block;
    private bool _cursorBlink = true;
    private bool _confirmMultilinePaste = true;
    private bool _connectOnDoubleClick = true;
    private bool _closeWindowExits = true;
    private bool _executeQuickCommandsImmediately;
    private ServerListFilter _filter = ServerListFilter.All;
    private string? _groupFilter;
    private string _searchText = string.Empty;
    private string _filterTitle = "全部服务器";
    private string _systemSshStatus = "系统 SSH 可用";
    private int _searchVersion;
    private Task? _searchRefreshTask;
    private WorkspacePage _activePage = WorkspacePage.Servers;
    private TerminalWorkspaceViewModel? _selectedWorkspace;

    private const string DefaultTerminalFont = "Menlo, Monaco, Cascadia Mono, Consolas";

    public MainWindowViewModel(
        ServerProfileRepository repository,
        ServerGroupRepository groupRepository,
        PrivateKeyRepository privateKeyRepository,
        ProxyDefinitionRepository proxyRepository,
        SyncRemoteRepository syncRemoteRepository,
        QuickCommandRepository quickCommandRepository,
        AppSettingsRepository settingsRepository,
        ConfigurationImportExportService configurationImportExportService)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _groupRepository = groupRepository ?? throw new ArgumentNullException(nameof(groupRepository));
        _privateKeyRepository = privateKeyRepository ?? throw new ArgumentNullException(nameof(privateKeyRepository));
        _proxyRepository = proxyRepository ?? throw new ArgumentNullException(nameof(proxyRepository));
        _syncRemoteRepository = syncRemoteRepository ?? throw new ArgumentNullException(nameof(syncRemoteRepository));
        _quickCommandRepository = quickCommandRepository ?? throw new ArgumentNullException(nameof(quickCommandRepository));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _configurationImportExportService = configurationImportExportService
            ?? throw new ArgumentNullException(nameof(configurationImportExportService));

        AddServerCommand = new RelayCommand(_ => AddServerRequested?.Invoke(this, EventArgs.Empty));
        EditServerCommand = new RelayCommand(profile =>
        {
            if (profile is ServerProfile server)
            {
                EditServerRequested?.Invoke(this, server.Clone());
            }
        });
        DeleteServerCommand = new RelayCommand(profile =>
        {
            if (profile is ServerProfile server)
            {
                DeleteServerRequested?.Invoke(this, server.Clone());
            }
        });
        ConnectServerCommand = new RelayCommand(profile =>
        {
            if (profile is ServerProfile server)
            {
                ConnectServerRequested?.Invoke(this, server.Clone());
            }
        });
        ShowAllCommand = new RelayCommand(_ => SetFilter(ServerListFilter.All, null, "全部服务器"));
        ShowRecentCommand = new RelayCommand(_ => SetFilter(ServerListFilter.Recent, null, "最近连接"));
        ShowGroupCommand = new RelayCommand(group =>
        {
            if (group is string groupName)
            {
                SetFilter(ServerListFilter.Group, groupName, groupName);
            }
        });
        ManageGroupsCommand = new RelayCommand(_ => ManageGroupsRequested?.Invoke(this, EventArgs.Empty));
        ImportConfigurationCommand = new RelayCommand(_ => ImportConfigurationRequested?.Invoke(this, EventArgs.Empty));
        ExportConfigurationCommand = new RelayCommand(_ => ExportConfigurationRequested?.Invoke(this, EventArgs.Empty));
        ShowServersPageCommand = new RelayCommand(_ => SetActivePage(WorkspacePage.Servers));
        ShowQuickCommandsPageCommand = new RelayCommand(_ => SetActivePage(WorkspacePage.QuickCommands));
        ShowAuthenticationPageCommand = new RelayCommand(_ => SetActivePage(WorkspacePage.Authentication));
        ShowProxiesPageCommand = new RelayCommand(_ => SetActivePage(WorkspacePage.Proxies));
        ShowSyncPageCommand = new RelayCommand(_ => SetActivePage(WorkspacePage.Sync));
        RunQuickCommandCommand = new RelayCommand(command =>
        {
            if (command is QuickCommand quickCommand)
            {
                QuickCommandRequested?.Invoke(this, CloneQuickCommand(quickCommand));
            }
        });

        SelectDashboardCommand = new RelayCommand(_ => SelectedWorkspace = null);
        SelectWorkspaceCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                SelectedWorkspace = ws;
            }
        });
        CloseWorkspaceCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                CloseWorkspaceRequested?.Invoke(this, ws);
            }
        });
        DuplicateWorkspaceCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                DuplicateWorkspaceRequested?.Invoke(this, ws);
            }
        });
        ReconnectWorkspaceCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                ReconnectWorkspaceRequested?.Invoke(this, ws);
            }
        });
        CloseOtherWorkspacesCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                CloseOtherWorkspacesRequested?.Invoke(this, ws);
            }
        });
        CloseWorkspacesToRightCommand = new RelayCommand(workspace =>
        {
            if (workspace is TerminalWorkspaceViewModel ws)
            {
                CloseWorkspacesToRightRequested?.Invoke(this, ws);
            }
        });
        QuickConnectCommand = new RelayCommand(profile =>
        {
            if (profile is ServerProfile server)
            {
                ConnectServerRequested?.Invoke(this, server.Clone());
            }
        });
    }

    public ObservableCollection<ServerProfile> VisibleProfiles { get; } = [];

    public ObservableCollection<string> Groups { get; } = [];

    public ObservableCollection<SessionTabViewModel> Sessions { get; } = [];

    public ObservableCollection<QuickCommandListItem> QuickCommands { get; } = [];

    public ObservableCollection<PrivateKeyIdentity> PrivateKeys { get; } = [];

    public ObservableCollection<ProxyDefinition> Proxies { get; } = [];

    public ObservableCollection<SyncRemoteConnection> SyncRemotes { get; } = [];

    public ObservableCollection<TerminalWorkspaceViewModel> Workspaces { get; } = [];

    public RelayCommand AddServerCommand { get; }

    public RelayCommand EditServerCommand { get; }

    public RelayCommand DeleteServerCommand { get; }

    public RelayCommand ConnectServerCommand { get; }

    public RelayCommand ShowAllCommand { get; }

    public RelayCommand ShowRecentCommand { get; }

    public RelayCommand ShowGroupCommand { get; }

    public RelayCommand ManageGroupsCommand { get; }

    public RelayCommand ImportConfigurationCommand { get; }

    public RelayCommand ExportConfigurationCommand { get; }

    public RelayCommand ShowServersPageCommand { get; }

    public RelayCommand ShowQuickCommandsPageCommand { get; }

    public RelayCommand ShowAuthenticationPageCommand { get; }

    public RelayCommand ShowProxiesPageCommand { get; }

    public RelayCommand ShowSyncPageCommand { get; }

    public RelayCommand RunQuickCommandCommand { get; }

    public RelayCommand SelectDashboardCommand { get; }

    public RelayCommand SelectWorkspaceCommand { get; }

    public RelayCommand CloseWorkspaceCommand { get; }

    public RelayCommand DuplicateWorkspaceCommand { get; }

    public RelayCommand ReconnectWorkspaceCommand { get; }

    public RelayCommand CloseOtherWorkspacesCommand { get; }

    public RelayCommand CloseWorkspacesToRightCommand { get; }

    public RelayCommand QuickConnectCommand { get; }

    public TerminalWorkspaceViewModel? SelectedWorkspace
    {
        get => _selectedWorkspace;
        set
        {
            if (SetProperty(ref _selectedWorkspace, value))
            {
                OnPropertyChanged(nameof(IsDashboardSelected));
                OnPropertyChanged(nameof(IsTerminalSelected));
                OnPropertyChanged(nameof(ActiveWindowTitle));
            }
        }
    }

    public bool IsDashboardSelected => SelectedWorkspace is null;

    public bool IsTerminalSelected => SelectedWorkspace is not null;

    public string ActiveWindowTitle => SelectedWorkspace is null
        ? "SSHMini"
        : $"{SelectedWorkspace.ServerName} - SSHMini";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value))
            {
                return;
            }

            _searchRefreshTask = RefreshAfterSearchDelayAsync(++_searchVersion);
        }
    }

    public string FilterTitle
    {
        get => _filterTitle;
        private set => SetProperty(ref _filterTitle, value);
    }

    public int VisibleProfileCount => VisibleProfiles.Count;

    public int QuickCommandCount => QuickCommands.Count;

    public int PrivateKeyCount => PrivateKeys.Count;

    public int ProxyCount => Proxies.Count;

    public int OpenWorkspaceCount => Workspaces.Count;

    public bool IsServersPage => _activePage == WorkspacePage.Servers;

    public bool IsQuickCommandsPage => _activePage == WorkspacePage.QuickCommands;

    public bool IsAuthenticationPage => _activePage == WorkspacePage.Authentication;

    public bool IsProxiesPage => _activePage == WorkspacePage.Proxies;

    public bool IsSyncPage => _activePage == WorkspacePage.Sync;

    private SessionTabViewModel? _selectedSession;

    public SessionTabViewModel? SelectedSession
    {
        get => _selectedSession;
        set => SetProperty(ref _selectedSession, value);
    }

    public bool ExecuteQuickCommandsImmediately
    {
        get => _executeQuickCommandsImmediately;
        set => SetProperty(ref _executeQuickCommandsImmediately, value);
    }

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

    public bool ConfirmMultilinePaste
    {
        get => _confirmMultilinePaste;
        private set => SetProperty(ref _confirmMultilinePaste, value);
    }

    public bool ConnectOnDoubleClick
    {
        get => _connectOnDoubleClick;
        private set => SetProperty(ref _connectOnDoubleClick, value);
    }

    public bool CloseWindowExits
    {
        get => _closeWindowExits;
        private set => SetProperty(ref _closeWindowExits, value);
    }

    public string SystemSshStatus
    {
        get => _systemSshStatus;
        private set => SetProperty(ref _systemSshStatus, value);
    }

    public event EventHandler? AddServerRequested;

    public event EventHandler<ServerProfile>? EditServerRequested;

    public event EventHandler<ServerProfile>? DeleteServerRequested;

    public event EventHandler<ServerProfile>? ConnectServerRequested;

    public event EventHandler? ManageGroupsRequested;

    public event EventHandler? ImportConfigurationRequested;

    public event EventHandler? ExportConfigurationRequested;

    public event EventHandler<QuickCommand>? QuickCommandRequested;

    public event EventHandler<TerminalWorkspaceViewModel>? CloseWorkspaceRequested;

    public event EventHandler<TerminalWorkspaceViewModel>? DuplicateWorkspaceRequested;

    public event EventHandler<TerminalWorkspaceViewModel>? ReconnectWorkspaceRequested;

    public event EventHandler<TerminalWorkspaceViewModel>? CloseOtherWorkspacesRequested;

    public event EventHandler<TerminalWorkspaceViewModel>? CloseWorkspacesToRightRequested;

    public event EventHandler<string>? RecoveryWarning;

    public event EventHandler<Exception>? OperationFailed;

    public event EventHandler<AppSettings>? SettingsChanged;

    public void SetSystemSshStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        SystemSshStatus = status;
    }

    public IReadOnlyList<ServerGroup> GetGroups() => _groups.Select(static group => group.Clone()).ToList();

    public IReadOnlyList<ServerProfile> GetProfiles() => _profiles.Select(static profile => profile.Clone()).ToList();

    public IReadOnlyList<PrivateKeyIdentity> GetPrivateKeys() => _privateKeys.Select(static identity => identity.Clone()).ToList();

    public IReadOnlyList<ProxyDefinition> GetProxies() => _proxies.Select(static proxy => proxy.Clone()).ToList();

    public IReadOnlyList<SyncRemoteConnection> GetSyncRemotes() => _syncRemotes.Select(SyncRemoteRepository.Clone).ToList();

    public async Task SaveSyncRemotesAsync(IEnumerable<SyncRemoteConnection> connections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connections);
        var next = connections
            .Select(SyncRemoteRepository.Clone)
            .Where(static connection => !string.IsNullOrWhiteSpace(connection.Name))
            .Select(static connection =>
            {
                connection.Id = string.IsNullOrWhiteSpace(connection.Id) ? Guid.NewGuid().ToString("N") : connection.Id.Trim();
                connection.Name = connection.Name.Trim();
                connection.RemoteEndpoint = connection.RemoteEndpoint.Trim();
                connection.ObjectKey = connection.ObjectKey.Trim();
                connection.RemoteDirectory = NormalizeOptional(connection.RemoteDirectory);
                connection.S3Bucket = NormalizeOptional(connection.S3Bucket);
                connection.S3Region = NormalizeOptional(connection.S3Region);
                return connection;
            })
            .OrderBy(static connection => connection.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (next.GroupBy(static connection => connection.Name, StringComparer.OrdinalIgnoreCase).Any(static group => group.Count() > 1))
        {
            throw new InvalidOperationException("同步远程名称不能重复。");
        }

        await _syncRemoteRepository.SaveAsync(next, cancellationToken);
        _syncRemotes.Clear();
        _syncRemotes.AddRange(next.Select(SyncRemoteRepository.Clone));
        RefreshSyncRemotes();
    }

    public async Task SaveProxiesAsync(IEnumerable<ProxyDefinition> proxies, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        var next = proxies
            .Select(static proxy => proxy.Clone())
            .Where(static proxy => !string.IsNullOrWhiteSpace(proxy.Name) && !string.IsNullOrWhiteSpace(proxy.Host))
            .Select(static proxy =>
            {
                proxy.Id = string.IsNullOrWhiteSpace(proxy.Id) ? Guid.NewGuid().ToString("N") : proxy.Id.Trim();
                proxy.Name = proxy.Name.Trim();
                proxy.Host = proxy.Host.Trim();
                return proxy;
            })
            .OrderBy(static proxy => proxy.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (next.GroupBy(static proxy => proxy.Name, StringComparer.OrdinalIgnoreCase).Any(static group => group.Count() > 1))
        {
            throw new InvalidOperationException("代理名称不能重复。");
        }

        foreach (var proxy in next)
        {
            var errors = ProxyDefinitionValidator.Validate(proxy)
                .Where(static issue => issue.Severity == ValidationSeverity.Error)
                .ToList();
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(errors[0].Message);
            }
        }

        await _proxyRepository.SaveAsync(next, cancellationToken);
        _proxies.Clear();
        _proxies.AddRange(next.Select(static proxy => proxy.Clone()));
        RefreshProxies();
    }

    public async Task SavePrivateKeysAsync(IEnumerable<PrivateKeyIdentity> identities, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identities);
        var next = identities
            .Select(static identity => identity.Clone())
            .Where(static identity => !string.IsNullOrWhiteSpace(identity.Name) && !string.IsNullOrWhiteSpace(identity.PrivateKeyPath))
            .Select(static identity =>
            {
                identity.Id = string.IsNullOrWhiteSpace(identity.Id) ? Guid.NewGuid().ToString("N") : identity.Id.Trim();
                identity.Name = identity.Name.Trim();
                identity.PrivateKeyPath = identity.PrivateKeyPath.Trim();
                identity.CreatedAt = identity.CreatedAt == default ? DateTimeOffset.UtcNow : identity.CreatedAt;
                return identity;
            })
            .OrderBy(static identity => identity.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (next.GroupBy(static identity => identity.Name, StringComparer.OrdinalIgnoreCase).Any(static group => group.Count() > 1))
        {
            throw new InvalidOperationException("认证名称不能重复。");
        }

        await _privateKeyRepository.SaveAsync(next, cancellationToken);
        _privateKeys.Clear();
        _privateKeys.AddRange(next.Select(static identity => identity.Clone()));
        RefreshPrivateKeys();
    }

    public async Task SaveGroupsAsync(IEnumerable<ServerGroup> groups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var nextGroups = groups
            .Select(static group => group.Clone())
            .Where(static group => !string.IsNullOrWhiteSpace(group.Name))
            .Select(static group =>
            {
                group.Id = string.IsNullOrWhiteSpace(group.Id) ? Guid.NewGuid().ToString("N") : group.Id.Trim();
                group.Name = group.Name.Trim();
                return group;
            })
            .OrderBy(static group => group.SortOrder)
            .ThenBy(static group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (nextGroups.GroupBy(static group => group.Name, StringComparer.OrdinalIgnoreCase).Any(static group => group.Count() > 1))
        {
            throw new InvalidOperationException("分组名称不能重复。");
        }

        for (var index = 0; index < nextGroups.Count; index++)
        {
            nextGroups[index].SortOrder = index;
        }

        var existingById = _groups.ToDictionary(static group => group.Id, StringComparer.Ordinal);
        var nextProfiles = _profiles.Select(static profile => profile.Clone()).ToList();
        foreach (var group in nextGroups)
        {
            if (existingById.TryGetValue(group.Id, out var existing)
                && !string.Equals(existing.Name, group.Name, StringComparison.Ordinal))
            {
                foreach (var profile in nextProfiles.Where(profile => string.Equals(profile.Group, existing.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    profile.Group = group.Name;
                }
            }
        }

        var allowedNames = nextGroups.Select(static group => group.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in nextProfiles.Where(profile => profile.Group is not null && !allowedNames.Contains(profile.Group)))
        {
            profile.Group = null;
        }

        await _groupRepository.SaveAsync(nextGroups, cancellationToken);
        await _repository.SaveAsync(nextProfiles, cancellationToken);

        _groups.Clear();
        _groups.AddRange(nextGroups.Select(static group => group.Clone()));
        ReplaceProfiles(nextProfiles);
    }

    public void AddSession(SessionTabViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Sessions.Add(session);
        SelectedSession = session;
    }

    public bool RemoveSession(SessionTabViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var removed = Sessions.Remove(session);
        if (ReferenceEquals(SelectedSession, session))
        {
            SelectedSession = Sessions.LastOrDefault();
        }

        return removed;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var result = await _repository.LoadAsync(cancellationToken);
        var groupResult = await _groupRepository.LoadAsync(cancellationToken);
        var privateKeyResult = await _privateKeyRepository.LoadAsync(cancellationToken);
        var proxyResult = await _proxyRepository.LoadAsync(cancellationToken);
        var syncRemoteResult = await _syncRemoteRepository.LoadAsync(cancellationToken);
        var quickCommandResult = await _quickCommandRepository.LoadAsync(cancellationToken);
        var settingsResult = await _settingsRepository.LoadAsync(cancellationToken);
        _profiles.Clear();
        _profiles.AddRange(result.Value.Select(static profile => profile.Clone()));
        _groups.Clear();
        _groups.AddRange(groupResult.Value.Select(static group => group.Clone()));
        _privateKeys.Clear();
        _privateKeys.AddRange(privateKeyResult.Value.Select(static identity => identity.Clone()));
        _proxies.Clear();
        _proxies.AddRange(proxyResult.Value.Select(static proxy => proxy.Clone()));
        _syncRemotes.Clear();
        _syncRemotes.AddRange(syncRemoteResult.Value.Select(SyncRemoteRepository.Clone));
        _quickCommands.Clear();
        _quickCommands.AddRange(quickCommandResult.Value.Select(CloneQuickCommand));
        ApplySettings(settingsResult.Value);

        var knownGroupNames = _groups.Select(static group => group.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var legacyGroup in _profiles.Select(static profile => profile.Group).Where(static group => !string.IsNullOrWhiteSpace(group)))
        {
            if (knownGroupNames.Add(legacyGroup!))
            {
                _groups.Add(new ServerGroup { Name = legacyGroup!, SortOrder = _groups.Count });
            }
        }

        SetFilter(
            _settings.ShowRecentServersOnStartup ? ServerListFilter.Recent : ServerListFilter.All,
            null,
            _settings.ShowRecentServersOnStartup ? "最近连接" : "全部服务器");
        RefreshPrivateKeys();
        RefreshProxies();
        RefreshSyncRemotes();
        RefreshQuickCommandEntries();

        var warning = new[] { result.Warning, groupResult.Warning, privateKeyResult.Warning, proxyResult.Warning, syncRemoteResult.Warning, quickCommandResult.Warning, settingsResult.Warning }
            .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item));
        if (!string.IsNullOrWhiteSpace(warning))
        {
            RecoveryWarning?.Invoke(this, warning);
        }
    }

    public async Task SaveProfileAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ServerProfileValidator.Normalize(profile);

        var nextProfiles = _profiles.Select(static current => current.Clone()).ToList();
        var index = nextProfiles.FindIndex(current => string.Equals(current.Id, profile.Id, StringComparison.Ordinal));
        if (index >= 0)
        {
            nextProfiles[index] = profile.Clone();
        }
        else
        {
            nextProfiles.Add(profile.Clone());
        }

        await _repository.SaveAsync(nextProfiles, cancellationToken);
        ReplaceProfiles(nextProfiles);
    }

    public async Task DeleteProfileAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var nextProfiles = _profiles
            .Where(current => !string.Equals(current.Id, profile.Id, StringComparison.Ordinal))
            .Select(static current => current.Clone())
            .ToList();

        await _repository.SaveAsync(nextProfiles, cancellationToken);
        ReplaceProfiles(nextProfiles);
    }

    public IReadOnlyList<QuickCommand> GetQuickCommands()
    {
        return _quickCommands
            .OrderBy(static command => command.SortOrder)
            .ThenBy(static command => command.Name, StringComparer.OrdinalIgnoreCase)
            .Select(CloneQuickCommand)
            .ToList();
    }

    public async Task SaveQuickCommandsAsync(IEnumerable<QuickCommand> commands, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var next = commands.Select(CloneQuickCommand).ToList();
        foreach (var command in next)
        {
            command.Id = string.IsNullOrWhiteSpace(command.Id) ? Guid.NewGuid().ToString("N") : command.Id.Trim();
            command.Name = command.Name.Trim();
            command.Command = command.Command.Trim();
            if (string.IsNullOrWhiteSpace(command.Name) || string.IsNullOrWhiteSpace(command.Command) || ContainsLineBreak(command.Command))
            {
                throw new InvalidOperationException("快捷命令的名称和命令不能为空，且命令不能包含换行。");
            }
        }

        await _quickCommandRepository.SaveAsync(next, cancellationToken);
        _quickCommands.Clear();
        _quickCommands.AddRange(next.Select(CloneQuickCommand));
        RefreshQuickCommandEntries();
    }

    public async Task ReplaceSyncedConfigurationAsync(
        IEnumerable<ServerProfile> servers,
        IEnumerable<ServerGroup> groups,
        IEnumerable<QuickCommand> commands,
        IEnumerable<ProxyDefinition> proxies,
        IEnumerable<PrivateKeyIdentity> privateKeys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(privateKeys);
        var nextServers = servers.Select(static server => server.Clone()).ToList();
        foreach (var server in nextServers)
        {
            ServerProfileValidator.Normalize(server);
        }

        var nextGroups = groups.Select(static group => group.Clone()).ToList();
        var nextCommands = commands.Select(CloneQuickCommand).ToList();
        var nextProxies = proxies.Select(static proxy => proxy.Clone()).ToList();
        var nextKeys = privateKeys.Select(static identity => identity.Clone()).ToList();
        await _repository.SaveAsync(nextServers, cancellationToken);
        await _groupRepository.SaveAsync(nextGroups, cancellationToken);
        await _quickCommandRepository.SaveAsync(nextCommands, cancellationToken);
        await _proxyRepository.SaveAsync(nextProxies, cancellationToken);
        await _privateKeyRepository.SaveAsync(nextKeys, cancellationToken);

        _groups.Clear();
        _groups.AddRange(nextGroups.Select(static group => group.Clone()));
        _quickCommands.Clear();
        _quickCommands.AddRange(nextCommands.Select(CloneQuickCommand));
        _proxies.Clear();
        _proxies.AddRange(nextProxies.Select(static proxy => proxy.Clone()));
        _privateKeys.Clear();
        _privateKeys.AddRange(nextKeys.Select(static identity => identity.Clone()));
        ReplaceProfiles(nextServers);
        RefreshPrivateKeys();
        RefreshProxies();
        RefreshQuickCommandEntries();
    }

    public async Task SetExecuteQuickCommandsImmediatelyAsync(bool enabled, CancellationToken cancellationToken)
    {
        var previous = _settings.ExecuteQuickCommandsImmediately;
        _settings.ExecuteQuickCommandsImmediately = enabled;
        ExecuteQuickCommandsImmediately = enabled;
        try
        {
            await _settingsRepository.SaveAsync(_settings, cancellationToken);
        }
        catch
        {
            _settings.ExecuteQuickCommandsImmediately = previous;
            ExecuteQuickCommandsImmediately = previous;
            throw;
        }
    }

    public AppSettings GetSettings() => CloneSettings(_settings);

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateSettings(settings);

        var next = CloneSettings(settings);
        next.TerminalFont = string.IsNullOrWhiteSpace(next.TerminalFont) ? null : next.TerminalFont.Trim();
        await _settingsRepository.SaveAsync(next, cancellationToken);
        ApplySettings(next);
    }

    public Task ExportConfigurationAsync(string path, CancellationToken cancellationToken) =>
        _configurationImportExportService.ExportAsync(path, cancellationToken);

    public Task<SSHMiniExport> ReadImportAsync(string path, CancellationToken cancellationToken) =>
        _configurationImportExportService.ReadImportAsync(path, cancellationToken);

    public Task<ConfigurationImportPreview> PreviewImportAsync(SSHMiniExport export, CancellationToken cancellationToken) =>
        _configurationImportExportService.PreviewImportAsync(export, cancellationToken);

    public async Task<ConfigurationImportResult> ImportConfigurationAsync(
        SSHMiniExport export,
        ImportDuplicateResolution duplicateResolution,
        CancellationToken cancellationToken)
    {
        var result = await _configurationImportExportService.ImportAsync(export, duplicateResolution, cancellationToken);
        var profiles = await _repository.LoadAsync(cancellationToken);
        var groups = await _groupRepository.LoadAsync(cancellationToken);
        var commands = await _quickCommandRepository.LoadAsync(cancellationToken);
        var settings = await _settingsRepository.LoadAsync(cancellationToken);

        _groups.Clear();
        _groups.AddRange(groups.Value.Select(static group => group.Clone()));
        _quickCommands.Clear();
        _quickCommands.AddRange(commands.Value.Select(CloneQuickCommand));
        ApplySettings(settings.Value);
        ReplaceProfiles(profiles.Value);
        RefreshQuickCommandEntries();

        var warning = new[] { profiles.Warning, groups.Warning, commands.Warning, settings.Warning }
            .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item));
        if (!string.IsNullOrWhiteSpace(warning))
        {
            RecoveryWarning?.Invoke(this, warning);
        }

        return result;
    }

    private void ReplaceProfiles(IEnumerable<ServerProfile> profiles)
    {
        _profiles.Clear();
        _profiles.AddRange(profiles.Select(static profile => profile.Clone()));
        RefreshFilteredProfiles();
    }

    private void SetFilter(ServerListFilter filter, string? group, string title)
    {
        _filter = filter;
        _groupFilter = group;
        FilterTitle = title;
        RefreshFilteredProfiles();
    }

    private async Task RefreshAfterSearchDelayAsync(int version)
    {
        await Task.Delay(SearchDebounceMilliseconds);
        if (version == _searchVersion)
        {
            RefreshFilteredProfiles();
        }
    }

    private void RefreshFilteredProfiles()
    {
        var filtered = _profiles
            .Where(profile => ServerProfileSearch.Matches(profile, SearchText))
            .Where(MatchesCurrentFilter)
            .OrderBy(static profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static profile => profile.Clone())
            .ToList();

        VisibleProfiles.Clear();
        foreach (var profile in filtered)
        {
            VisibleProfiles.Add(profile);
        }

        var groups = _groups
            .OrderBy(static group => group.SortOrder)
            .ThenBy(static group => group.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.Name)
            .ToList();

        Groups.Clear();
        foreach (var group in groups)
        {
            Groups.Add(group);
        }

        OnPropertyChanged(nameof(VisibleProfileCount));
    }

    private bool MatchesCurrentFilter(ServerProfile profile) => _filter switch
    {
        ServerListFilter.All => true,
        ServerListFilter.Recent => profile.LastConnectedAt.HasValue,
        ServerListFilter.Group => string.Equals(profile.Group, _groupFilter, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private void ReportOperationError(Exception exception) => OperationFailed?.Invoke(this, exception);

    private void RefreshPrivateKeys()
    {
        var identities = _privateKeys
            .OrderBy(static identity => identity.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static identity => identity.Clone())
            .ToList();
        PrivateKeys.Clear();
        foreach (var identity in identities)
        {
            PrivateKeys.Add(identity);
        }

        OnPropertyChanged(nameof(PrivateKeyCount));
    }

    private void RefreshProxies()
    {
        var proxies = _proxies
            .OrderBy(static proxy => proxy.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static proxy => proxy.Clone())
            .ToList();
        Proxies.Clear();
        foreach (var proxy in proxies)
        {
            Proxies.Add(proxy);
        }

        OnPropertyChanged(nameof(ProxyCount));
    }

    private void RefreshSyncRemotes()
    {
        var remotes = _syncRemotes
            .OrderBy(static remote => remote.Name, StringComparer.OrdinalIgnoreCase)
            .Select(SyncRemoteRepository.Clone)
            .ToList();
        SyncRemotes.Clear();
        foreach (var remote in remotes)
        {
            SyncRemotes.Add(remote);
        }
    }

    private void RefreshQuickCommandEntries()
    {
        var entries = _quickCommands
            .OrderBy(static command => command.SortOrder)
            .ThenBy(static command => command.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static command => new QuickCommandListItem(CloneQuickCommand(command)))
            .ToList();
        QuickCommands.Clear();
        foreach (var entry in entries)
        {
            QuickCommands.Add(entry);
        }

        OnPropertyChanged(nameof(QuickCommandCount));
    }

    private void SetActivePage(WorkspacePage page)
    {
        if (_activePage == page)
        {
            return;
        }

        _activePage = page;
        OnPropertyChanged(nameof(IsServersPage));
        OnPropertyChanged(nameof(IsQuickCommandsPage));
        OnPropertyChanged(nameof(IsAuthenticationPage));
        OnPropertyChanged(nameof(IsProxiesPage));
        OnPropertyChanged(nameof(IsSyncPage));
    }

    private static bool ContainsLineBreak(string value) => value.Contains('\r') || value.Contains('\n');

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static QuickCommand CloneQuickCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };

    private void ApplySettings(AppSettings settings)
    {
        _settings = NormalizeLoadedSettings(settings);
        TerminalFont = string.IsNullOrWhiteSpace(_settings.TerminalFont) ? DefaultTerminalFont : _settings.TerminalFont;
        TerminalFontSize = _settings.TerminalFontSize;
        TerminalLineHeight = _settings.TerminalLineHeight;
        CursorStyle = _settings.CursorStyle;
        CursorBlink = _settings.CursorBlink;
        ConfirmMultilinePaste = _settings.ConfirmMultilinePaste;
        ConnectOnDoubleClick = _settings.ConnectOnDoubleClick;
        CloseWindowExits = _settings.CloseWindowExits;
        ExecuteQuickCommandsImmediately = _settings.ExecuteQuickCommandsImmediately;
        SettingsChanged?.Invoke(this, CloneSettings(_settings));
    }

    private static void ValidateSettings(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.Theme) || !Enum.IsDefined(settings.CursorStyle))
        {
            throw new ArgumentException("设置包含无效的枚举值。", nameof(settings));
        }

        if (!double.IsFinite(settings.TerminalFontSize) || settings.TerminalFontSize is < 8 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "终端字号必须在 8 到 32 之间。");
        }

        if (!double.IsFinite(settings.TerminalLineHeight) || settings.TerminalLineHeight is < 0.9 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "终端行高必须在 0.9 到 2 之间。");
        }

        if (settings.ScrollbackLines is not 1000 and not 5000 and not 20000)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "回滚行数无效。");
        }

        if (settings.ServerAliveIntervalSeconds is < 1 or > 3600
            || settings.ServerAliveCountMax is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "保活设置无效。");
        }
    }

    private static AppSettings NormalizeLoadedSettings(AppSettings settings)
    {
        var normalized = CloneSettings(settings);
        if (!Enum.IsDefined(normalized.Theme))
        {
            normalized.Theme = ApplicationTheme.System;
        }

        if (!Enum.IsDefined(normalized.CursorStyle))
        {
            normalized.CursorStyle = CursorStyle.Block;
        }

        if (!double.IsFinite(normalized.TerminalFontSize) || normalized.TerminalFontSize is < 8 or > 32)
        {
            normalized.TerminalFontSize = 14;
        }

        if (!double.IsFinite(normalized.TerminalLineHeight) || normalized.TerminalLineHeight is < 0.9 or > 2)
        {
            normalized.TerminalLineHeight = 1.1;
        }

        if (normalized.ScrollbackLines is not 1000 and not 5000 and not 20000)
        {
            normalized.ScrollbackLines = 5000;
        }

        if (normalized.ServerAliveIntervalSeconds is < 1 or > 3600)
        {
            normalized.ServerAliveIntervalSeconds = 30;
        }

        if (normalized.ServerAliveCountMax is < 1 or > 100)
        {
            normalized.ServerAliveCountMax = 3;
        }

        normalized.TerminalThemePreset = string.IsNullOrWhiteSpace(normalized.TerminalThemePreset) ? "One Dark" : normalized.TerminalThemePreset.Trim();
        normalized.TerminalFont = string.IsNullOrWhiteSpace(normalized.TerminalFont) ? null : normalized.TerminalFont.Trim();
        return normalized;
    }

    private static AppSettings CloneSettings(AppSettings settings) => new()
    {
        Theme = settings.Theme,
        TerminalThemePreset = settings.TerminalThemePreset,
        TerminalFont = settings.TerminalFont,
        TerminalFontSize = settings.TerminalFontSize,
        TerminalLineHeight = settings.TerminalLineHeight,
        ScrollbackLines = settings.ScrollbackLines,
        CursorStyle = settings.CursorStyle,
        CursorBlink = settings.CursorBlink,
        ConfirmMultilinePaste = settings.ConfirmMultilinePaste,
        ServerAliveIntervalSeconds = settings.ServerAliveIntervalSeconds,
        ServerAliveCountMax = settings.ServerAliveCountMax,
        ShowRecentServersOnStartup = settings.ShowRecentServersOnStartup,
        ConnectOnDoubleClick = settings.ConnectOnDoubleClick,
        CloseWindowExits = settings.CloseWindowExits,
        ExecuteQuickCommandsImmediately = settings.ExecuteQuickCommandsImmediately
    };

    private enum ServerListFilter
    {
        All,
        Recent,
        Group
    }

    private enum WorkspacePage
    {
        Servers,
        QuickCommands,
        Authentication,
        Proxies,
        Sync
    }
}
