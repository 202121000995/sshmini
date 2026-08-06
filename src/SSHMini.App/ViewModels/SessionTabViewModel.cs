using Avalonia.Threading;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.App.ViewModels;

public sealed class SessionTabViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly SshSession _session;
    private readonly SftpFileManager? _sftp;
    private SessionState _state;
    private bool _disposed;

    public SessionTabViewModel(SshSession session, SftpFileManager? sftp = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _sftp = sftp;
        _state = session.State;
        _session.StateChanged += OnStateChanged;
    }

    public string Name => _session.Profile.Name;

    public string ServerId => _session.Profile.Id;

    public ServerProfile Profile => _session.Profile;

    public TerminalScreen Screen => _session.Screen;

    public SftpFileManager? Sftp => _sftp;

    public SessionState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken) => await _session.ConnectAsync(cancellationToken);

    public async Task WriteAsync(ReadOnlyMemory<byte> input, CancellationToken cancellationToken) =>
        await _session.Terminal.WriteAsync(input, cancellationToken);

    public void Resize(TerminalSize size) => _session.Resize(size);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.StateChanged -= OnStateChanged;
        try
        {
            if (_sftp is not null)
            {
                await _sftp.DisposeAsync();
            }
        }
        finally
        {
            await _session.DisposeAsync();
        }
    }

    private void OnStateChanged(object? sender, SessionState state) => Dispatcher.UIThread.Post(() => State = state);
}
