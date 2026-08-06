using System.Collections.ObjectModel;
using System.ComponentModel;
using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class TerminalWindowViewModel : ViewModelBase, IAsyncDisposable
{
    private TerminalWorkspaceViewModel? _selectedWorkspace;
    private string _lastServerId = string.Empty;
    private bool _disposed;

    public TerminalWindowViewModel(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands)
    {
        AddSession(session, settings, commands);
    }

    public ObservableCollection<TerminalWorkspaceViewModel> Workspaces { get; } = [];

    public TerminalWorkspaceViewModel? SelectedWorkspace
    {
        get => _selectedWorkspace;
        set
        {
            if (!SetProperty(ref _selectedWorkspace, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ServerId));
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(WindowTitle));
        }
    }

    public string ServerId => SelectedWorkspace?.Session.ServerId ?? _lastServerId;

    public bool IsConnected => SelectedWorkspace?.Session.State == SessionState.Connected;

    public string WindowTitle => SelectedWorkspace is null
        ? "SSHMini"
        : $"{SelectedWorkspace.ServerName} - SSHMini";

    public void AddSession(
        SessionTabViewModel session,
        AppSettings settings,
        IEnumerable<QuickCommand> commands)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(session);
        if (HasServer(session.ServerId))
        {
            throw new InvalidOperationException("A terminal session for this server is already open.");
        }

        var workspace = new TerminalWorkspaceViewModel(session, settings, commands);
        Workspaces.Add(workspace);
        _lastServerId = session.ServerId;
        SelectedWorkspace = workspace;
    }

    public bool SelectServer(string serverId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        var workspace = Workspaces.FirstOrDefault(candidate =>
            string.Equals(candidate.Session.ServerId, serverId, StringComparison.Ordinal));
        if (workspace is null)
        {
            return false;
        }

        _lastServerId = workspace.Session.ServerId;
        SelectedWorkspace = workspace;
        return true;
    }

    public bool HasServer(string serverId) => Workspaces.Any(workspace =>
        string.Equals(workspace.Session.ServerId, serverId, StringComparison.Ordinal));

    public Task ConnectSessionAsync(string serverId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        var workspace = Workspaces.FirstOrDefault(candidate =>
            string.Equals(candidate.Session.ServerId, serverId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The terminal session does not exist.");
        return workspace.Session.ConnectAsync(cancellationToken);
    }

    public void UpdateQuickCommands(IEnumerable<QuickCommand> commands)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(commands);
        var commandList = commands.ToList();
        foreach (var workspace in Workspaces)
        {
            workspace.UpdateCommands(commandList);
        }
    }

    public void ApplySettings(AppSettings settings)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var workspace in Workspaces)
        {
            workspace.ApplySettings(settings);
        }
    }

    public async Task<bool> CloseSessionAsync(TerminalWorkspaceViewModel workspace)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(workspace);
        if (!Workspaces.Remove(workspace))
        {
            return false;
        }

        _lastServerId = workspace.Session.ServerId;
        if (ReferenceEquals(SelectedWorkspace, workspace))
        {
            SelectedWorkspace = Workspaces.LastOrDefault();
        }

        await workspace.DisposeAsync();
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var workspaces = Workspaces.ToArray();
        Workspaces.Clear();
        SelectedWorkspace = null;
        await Task.WhenAll(workspaces.Select(static workspace => workspace.DisposeAsync().AsTask()));
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
