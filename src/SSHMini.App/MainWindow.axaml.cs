using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using SSHMini.App.ViewModels;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Terminal;

namespace SSHMini.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IPseudoTerminalFactory? _pseudoTerminalFactory;
    private readonly ISystemSshLocator? _sshLocator;
    private readonly PrivateKeyMaterialStore _privateKeyMaterialStore;
    private readonly SyncCredentialVault _syncCredentialVault;
    private readonly HashSet<TerminalWorkspaceWindow> _terminalWindows = [];
    private readonly Dictionary<string, string> _transientPasswords = new(StringComparer.Ordinal);
    private TerminalWorkspaceWindow? _lastActiveTerminal;
    private string? _syncMasterPassword;

    public MainWindow(
        MainWindowViewModel viewModel,
        IPseudoTerminalFactory? pseudoTerminalFactory,
        ISystemSshLocator? sshLocator,
        PrivateKeyMaterialStore privateKeyMaterialStore,
        SyncCredentialVault syncCredentialVault)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _pseudoTerminalFactory = pseudoTerminalFactory;
        _sshLocator = sshLocator;
        _privateKeyMaterialStore = privateKeyMaterialStore ?? throw new ArgumentNullException(nameof(privateKeyMaterialStore));
        _syncCredentialVault = syncCredentialVault ?? throw new ArgumentNullException(nameof(syncCredentialVault));
        InitializeComponent();
        DataContext = _viewModel;
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        PropertyChanged += OnWindowPropertyChanged;
        _viewModel.AddServerRequested += OnAddServerRequested;
        _viewModel.EditServerRequested += OnEditServerRequested;
        _viewModel.DeleteServerRequested += OnDeleteServerRequested;
        _viewModel.ConnectServerRequested += OnConnectServerRequested;
        _viewModel.ManageGroupsRequested += OnManageGroupsRequested;
        _viewModel.ImportConfigurationRequested += OnImportConfigurationRequested;
        _viewModel.ExportConfigurationRequested += OnExportConfigurationRequested;
        _viewModel.RecoveryWarning += OnRecoveryWarning;
        _viewModel.OperationFailed += OnOperationFailed;
        _viewModel.SettingsChanged += OnSettingsChanged;
    }

    private async void OnOpened(object? sender, EventArgs eventArgs)
    {
        try
        {
            await _viewModel.InitializeAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法加载服务器", "无法读取已保存的服务器信息。请检查应用配置目录后重试。");
            System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private async void OnAddServerRequested(object? sender, EventArgs eventArgs) => await OpenEditorAsync(null);

    private async void OnEditServerRequested(object? sender, ServerProfile profile) => await OpenEditorAsync(profile);

    private async void OnDeleteServerRequested(object? sender, ServerProfile profile)
    {
        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "删除服务器", $"要删除“{profile.Name}”吗？此操作不会删除远程数据。", "删除");
        if (confirmed != true)
        {
            return;
        }

        try
        {
            await _viewModel.DeleteProfileAsync(profile, CancellationToken.None);
            _transientPasswords.Remove(profile.Id);
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法删除服务器", exception);
        }
    }

    private async void OnConnectServerRequested(object? sender, ServerProfile profile) => await ConnectProfileAsync(profile);

    private async Task OpenEditorAsync(ServerProfile? profile)
    {
        var result = await new ServerEditorWindow(
            profile,
            _viewModel.Groups,
            _viewModel.GetPrivateKeys(),
            _viewModel.GetProxies(),
            _viewModel.GetProfiles()).ShowDialog<ServerEditorResult?>(this);
        if (result is null)
        {
            return;
        }

        try
        {
            await _viewModel.SaveProfileAsync(result.Profile, CancellationToken.None);
            if (result.Profile.AuthType == AuthType.Password && !string.IsNullOrWhiteSpace(result.Password))
            {
                _transientPasswords[result.Profile.Id] = result.Password;
            }
            else
            {
                _transientPasswords.Remove(result.Profile.Id);
            }
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法保存服务器", exception);
        }
    }

    private async void OnCopyServerNameClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is Control { DataContext: ServerProfile profile })
        {
            await CopyTextToClipboardAsync(profile.Name);
        }
    }

    private async void OnCopyServerHostClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is Control { DataContext: ServerProfile profile })
        {
            await CopyTextToClipboardAsync(profile.Host);
        }
    }

    private async Task CopyTextToClipboardAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private async void OnRecoveryWarning(object? sender, string warning) =>
        await ConfirmationDialog.ShowInformationAsync(this, "配置恢复", warning);

    private async void OnOperationFailed(object? sender, Exception exception) =>
        await ShowSaveFailureAsync("无法更新服务器", exception);

    private async Task ShowSaveFailureAsync(string title, Exception exception)
    {
        await ConfirmationDialog.ShowInformationAsync(this, title, "更改尚未保存。请检查配置目录是否可写后重试。");
        System.Diagnostics.Trace.TraceError(exception.ToString());
    }

    private async void OnOpenSettingsClick(object? sender, RoutedEventArgs eventArgs)
    {
        var settings = await new SettingsWindow(_viewModel.GetSettings()).ShowDialog<AppSettings?>(this);
        if (settings is null)
        {
            return;
        }

        try
        {
            await _viewModel.SaveSettingsAsync(settings, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法保存设置", exception);
        }
    }

    private async void OnAddSyncRemoteClick(object? sender, RoutedEventArgs eventArgs) => await OpenSyncEditorAsync(null);

    private async void OnEditSyncRemoteClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is Control { DataContext: SyncRemoteConnection connection })
        {
            await OpenSyncEditorAsync(connection);
        }
    }

    private async Task OpenSyncEditorAsync(SyncRemoteConnection? initialConnection)
    {
        var credentials = await UnlockSyncCredentialsAsync();
        if (credentials is null)
        {
            return;
        }

        var result = await new SyncWindow(_viewModel.GetSyncRemotes(), credentials, initialConnection).ShowDialog<SyncWindowResult?>(this);
        if (result is null)
        {
            return;
        }

        try
        {
            await PersistSyncRemoteAsync(result.Connection, result, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法保存远程位置", "远程位置保存失败。请检查配置目录是否可写后重试。");
            System.Diagnostics.Trace.TraceError($"Sync remote save failed: {exception.GetType().Name}.");
        }
    }

    private async Task PersistSyncRemoteAsync(
        SyncRemoteConnection connection,
        SyncWindowResult result,
        CancellationToken cancellationToken)
    {
        var remotes = _viewModel.GetSyncRemotes()
            .Where(remote => !string.Equals(remote.Id, connection.Id, StringComparison.Ordinal))
            .Append(connection)
            .ToList();
        await _viewModel.SaveSyncRemotesAsync(remotes, cancellationToken);
        await _syncCredentialVault.UpsertAsync(
            connection.Id,
            new SyncRemoteCredentials
            {
                WebDavUsername = result.WebDavUsername,
                WebDavPassword = result.WebDavPassword,
                S3AccessKeyId = result.S3AccessKeyId,
                S3SecretAccessKey = result.S3SecretAccessKey,
                S3SessionToken = result.S3SessionToken,
                ArchivePassword = result.ArchivePassword
            },
            _syncMasterPassword!,
            cancellationToken);
    }

    private async void OnUploadSyncRemoteClick(object? sender, RoutedEventArgs eventArgs) =>
        await RunSyncTransferAsync(sender, SyncDirection.Upload);

    private async void OnDownloadSyncRemoteClick(object? sender, RoutedEventArgs eventArgs) =>
        await RunSyncTransferAsync(sender, SyncDirection.Download);

    private async Task RunSyncTransferAsync(object? sender, SyncDirection direction)
    {
        if (sender is not Control { DataContext: SyncRemoteConnection connection })
        {
            return;
        }

        var credentials = await UnlockSyncCredentialsAsync();
        if (credentials is null
            || !credentials.TryGetValue(connection.Id, out var remoteCredentials)
            || remoteCredentials is null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "缺少凭据", "该远程位置没有已保存的凭据，请先编辑并保存。");
            return;
        }

        try
        {
            if (direction == SyncDirection.Download)
            {
                var confirmed = await ConfirmationDialog.ShowConfirmationAsync(
                    this,
                    "下载同步配置",
                    "下载成功后将替换本机服务器、分组、快捷命令和私钥引用。",
                    "下载并替换");
                if (confirmed != true)
                {
                    return;
                }

                await DownloadSyncAsync(connection, remoteCredentials, CancellationToken.None);
                await ConfirmationDialog.ShowInformationAsync(this, "同步完成", "远程加密配置已下载并应用。");
            }
            else
            {
                await UploadSyncAsync(connection, remoteCredentials, CancellationToken.None);
                await ConfirmationDialog.ShowInformationAsync(this, "同步完成", "本机加密配置已上传。");
            }
        }
        catch (SyncArchiveException)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "同步失败", "同步密码错误或远程归档已损坏。");
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "同步失败", "无法完成远程同步。请检查远程地址、凭据和网络连接。");
            System.Diagnostics.Trace.TraceError($"Sync failed: {exception.GetType().Name}.");
        }
    }

    private async void OnDeleteSyncRemoteClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: SyncRemoteConnection connection })
        {
            return;
        }

        var credentials = await UnlockSyncCredentialsAsync();
        if (credentials is null)
        {
            return;
        }

        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "删除远程位置", $"要删除“{connection.Name}”吗？", "删除");
        if (confirmed != true)
        {
            return;
        }

        try
        {
            var remotes = _viewModel.GetSyncRemotes()
                .Where(remote => !string.Equals(remote.Id, connection.Id, StringComparison.Ordinal))
                .ToList();
            await _viewModel.SaveSyncRemotesAsync(remotes, CancellationToken.None);
            await _syncCredentialVault.RemoveAsync(connection.Id, _syncMasterPassword!, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法删除远程位置", "远程位置删除失败。");
            System.Diagnostics.Trace.TraceError($"Sync remote delete failed: {exception.GetType().Name}.");
        }
    }

    private async Task<IReadOnlyDictionary<string, SyncRemoteCredentials>?> UnlockSyncCredentialsAsync()
    {
        var vault = await UnlockCredentialVaultAsync();
        return vault?.CredentialsByRemoteId;
    }

    private async Task<SyncCredentialVaultLoadResult?> UnlockCredentialVaultAsync()
    {
        if (string.IsNullOrEmpty(_syncMasterPassword))
        {
            var password = await new SyncVaultPasswordWindow(!_syncCredentialVault.Exists).ShowDialog<string?>(this);
            if (string.IsNullOrWhiteSpace(password))
            {
                return null;
            }

            _syncMasterPassword = password;
        }

        try
        {
            return await _syncCredentialVault.LoadAsync(_syncMasterPassword, CancellationToken.None);
        }
        catch (SyncCredentialVaultException)
        {
            _syncMasterPassword = null;
            await ConfirmationDialog.ShowInformationAsync(this, "无法解锁同步凭据", "主密码错误或同步凭据库已损坏。");
            return null;
        }
    }

    private async Task UploadSyncAsync(SyncRemoteConnection connection, SyncRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var snapshot = await CreateSyncSnapshotAsync(cancellationToken);
        byte[]? payload = null;
        try
        {
            var archive = new EncryptedSyncArchiveService();
            payload = await Task.Run(() => archive.CreateArchive(snapshot, credentials.ArchivePassword ?? string.Empty), cancellationToken);
            await TransferSyncUploadAsync(connection, credentials, payload, cancellationToken);
        }
        finally
        {
            if (payload is not null)
            {
                Array.Clear(payload);
            }

            foreach (var keyFile in snapshot.KeyFiles.Values)
            {
                Array.Clear(keyFile);
            }
        }
    }

    private async Task DownloadSyncAsync(SyncRemoteConnection connection, SyncRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var payload = await TransferSyncDownloadAsync(connection, credentials, cancellationToken);
        SyncArchiveSnapshot? snapshot = null;
        try
        {
            var archive = new EncryptedSyncArchiveService();
            snapshot = await Task.Run(() => archive.ReadArchive(payload, credentials.ArchivePassword ?? string.Empty), cancellationToken);
            var restoredKeys = await RestoreSyncedPrivateKeysAsync(snapshot, cancellationToken);
            var remappedPaths = restoredKeys.PathMap;
            var servers = snapshot.Servers.Select(server =>
            {
                var copy = server.Clone();
                if (!string.IsNullOrWhiteSpace(copy.PrivateKeyPath)
                    && remappedPaths.TryGetValue(copy.PrivateKeyPath, out var restoredPath))
                {
                    copy.PrivateKeyPath = restoredPath;
                }

                return copy;
            }).ToList();

            var previousManagedPaths = _viewModel.GetPrivateKeys()
                .Where(static identity => identity.SourceType == PrivateKeySourceType.Text)
                .Select(static identity => identity.PrivateKeyPath)
                .ToHashSet(StringComparer.Ordinal);
            await _viewModel.ReplaceSyncedConfigurationAsync(
                servers,
                snapshot.Groups,
                snapshot.GlobalQuickCommands,
                snapshot.Proxies,
                restoredKeys.Identities,
                cancellationToken);
            var activePaths = restoredKeys.Identities.Select(static identity => identity.PrivateKeyPath).ToHashSet(StringComparer.Ordinal);
            foreach (var oldPath in previousManagedPaths.Where(path => !activePaths.Contains(path)))
            {
                _privateKeyMaterialStore.DeleteManagedFile(oldPath);
            }
        }
        finally
        {
            Array.Clear(payload);
            if (snapshot is not null)
            {
                foreach (var keyFile in snapshot.KeyFiles.Values)
                {
                    Array.Clear(keyFile);
                }
            }
        }
    }

    private async Task<SyncArchiveSnapshot> CreateSyncSnapshotAsync(CancellationToken cancellationToken)
    {
        var keyFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var identities = new List<SyncPrivateKeyIdentity>();
        foreach (var identity in _viewModel.GetPrivateKeys())
        {
            var keyFile = await _privateKeyMaterialStore.ReadBytesAsync(identity.PrivateKeyPath, cancellationToken);
            if (keyFile is null)
            {
                throw new FileNotFoundException("A configured private-key file is unavailable.", identity.PrivateKeyPath);
            }

            keyFiles.Add(identity.Id, keyFile);
            identities.Add(new SyncPrivateKeyIdentity
            {
                Id = identity.Id,
                Name = identity.Name,
                SourceType = identity.SourceType,
                CreatedAt = identity.CreatedAt,
                KeyFileId = identity.Id,
                SourcePath = identity.PrivateKeyPath
            });
        }

        return new SyncArchiveSnapshot
        {
            Servers = _viewModel.GetProfiles().Select(static server => server.Clone()).ToList(),
            Groups = _viewModel.GetGroups().Select(static group => group.Clone()).ToList(),
            GlobalQuickCommands = _viewModel.GetQuickCommands().Select(CloneCommand).ToList(),
            Proxies = _viewModel.GetProxies().Select(static proxy => proxy.Clone()).ToList(),
            PrivateKeyIdentities = identities,
            KeyFiles = keyFiles
        };
    }

    private async Task<(List<PrivateKeyIdentity> Identities, Dictionary<string, string> PathMap)> RestoreSyncedPrivateKeysAsync(
        SyncArchiveSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var identities = new List<PrivateKeyIdentity>();
        var pathMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in snapshot.PrivateKeyIdentities)
        {
            var bytes = snapshot.KeyFiles[source.KeyFileId];
            var path = await _privateKeyMaterialStore.SaveBytesAsync(source.Id, bytes, cancellationToken);
            identities.Add(new PrivateKeyIdentity
            {
                Id = source.Id,
                Name = source.Name,
                PrivateKeyPath = path,
                SourceType = source.SourceType,
                CreatedAt = source.CreatedAt
            });
            if (!string.IsNullOrWhiteSpace(source.SourcePath))
            {
                pathMap[source.SourcePath] = path;
            }
        }

        return (identities, pathMap);
    }

    private async Task TransferSyncUploadAsync(
        SyncRemoteConnection connection,
        SyncRemoteCredentials credentials,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        if (connection.Provider == SyncProvider.WebDav)
        {
            using var client = new HttpClient();
            var webDavRequest = CreateWebDavRequest(connection, credentials);
            await new WebDavSyncTransport(client).UploadAsync(webDavRequest, payload, cancellationToken);
            return;
        }

        var s3Request = new S3SyncRequest(
            connection,
            credentials.S3AccessKeyId ?? string.Empty,
            credentials.S3SecretAccessKey ?? string.Empty,
            credentials.S3SessionToken);
        await new S3SyncTransport(new AwsS3SyncClientFactory()).UploadAsync(s3Request, payload, cancellationToken);
    }

    private async Task<byte[]> TransferSyncDownloadAsync(
        SyncRemoteConnection connection,
        SyncRemoteCredentials credentials,
        CancellationToken cancellationToken)
    {
        if (connection.Provider == SyncProvider.WebDav)
        {
            using var client = new HttpClient();
            var webDavRequest = CreateWebDavRequest(connection, credentials);
            return await new WebDavSyncTransport(client).DownloadAsync(webDavRequest, cancellationToken);
        }

        var s3Request = new S3SyncRequest(
            connection,
            credentials.S3AccessKeyId ?? string.Empty,
            credentials.S3SecretAccessKey ?? string.Empty,
            credentials.S3SessionToken);
        return await new S3SyncTransport(new AwsS3SyncClientFactory()).DownloadAsync(s3Request, cancellationToken);
    }

    private static WebDavSyncRequest CreateWebDavRequest(SyncRemoteConnection connection, SyncRemoteCredentials credentials)
    {
        var endpoint = new Uri(connection.RemoteEndpoint, UriKind.Absolute);
        var path = CombineRemotePath(connection.RemoteDirectory, connection.ObjectKey).TrimStart('/');
        var archiveUrl = endpoint.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
            ? new Uri(endpoint, path)
            : new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/{path}");
        return new WebDavSyncRequest(
            archiveUrl,
            archiveUrl,
            credentials.WebDavUsername ?? string.Empty,
            credentials.WebDavPassword ?? string.Empty,
            endpoint,
            connection.RemoteDirectory);
    }

    private static string CombineRemotePath(string? directory, string objectKey)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return objectKey;
        }

        return $"{directory.Trim().TrimEnd('/')}/{objectKey.TrimStart('/')}";
    }

    private async void OnManageGroupsRequested(object? sender, EventArgs eventArgs)
    {
        var groups = await new GroupManagerWindow(_viewModel.GetGroups()).ShowDialog<List<ServerGroup>?>(this);
        if (groups is null)
        {
            return;
        }

        try
        {
            await _viewModel.SaveGroupsAsync(groups, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法保存分组", "分组更改尚未保存。请检查配置目录后重试。");
            System.Diagnostics.Trace.TraceError($"Group save failed: {exception.GetType().Name}.");
        }
    }

    private async void OnExportConfigurationRequested(object? sender, EventArgs eventArgs)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 SSHMini 配置",
            SuggestedFileName = $"sshmini-export-{DateTimeOffset.Now:yyyyMMdd}.json",
            DefaultExtension = "json",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("SSHMini 配置文件") { Patterns = ["*.json"] }]
        });
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            await _viewModel.ExportConfigurationAsync(path, CancellationToken.None);
            await ConfirmationDialog.ShowInformationAsync(this, "导出完成", "配置已导出。导出文件不包含私钥内容。");
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法导出配置", exception);
        }
    }

    private async void OnImportConfigurationRequested(object? sender, EventArgs eventArgs)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入 SSHMini 配置",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("SSHMini 配置文件") { Patterns = ["*.json"] }]
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var export = await _viewModel.ReadImportAsync(path, CancellationToken.None);
            var preview = await _viewModel.PreviewImportAsync(export, CancellationToken.None);
            var resolution = ImportDuplicateResolution.Skip;
            if (preview.DuplicateServerCount > 0)
            {
                var selection = await ImportConflictDialog.ShowAsync(this, preview.DuplicateServerCount);
                if (selection is null)
                {
                    return;
                }

                resolution = selection.Value;
            }

            var result = await _viewModel.ImportConfigurationAsync(export, resolution, CancellationToken.None);
            await ConfirmationDialog.ShowInformationAsync(this, "导入完成", $"新增 {result.AddedServerCount} 个服务器，覆盖 {result.OverwrittenServerCount} 个，跳过 {result.SkippedServerCount} 个，并导入 {result.ImportedCommandCount} 条快捷命令。私钥内容不会导入。");
        }
        catch (ConfigurationImportException exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法导入配置", exception.Message);
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法导入配置", exception);
        }
    }

    private async void OnServerDoubleTapped(object? sender, RoutedEventArgs eventArgs)
    {
        if (_viewModel.ConnectOnDoubleClick && sender is Control { DataContext: ServerProfile profile })
        {
            await ConnectProfileAsync(profile);
        }
    }

    private async void OnAddQuickCommandClick(object? sender, RoutedEventArgs eventArgs)
    {
        var result = await new QuickCommandEditorWindow(
            new QuickCommand { SortOrder = _viewModel.QuickCommandCount }).ShowDialog<QuickCommand?>(this);
        if (result is null)
        {
            return;
        }

        var next = _viewModel.QuickCommands.Select(static item => CloneCommand(item.Command)).Append(result).ToList();
        await SaveQuickCommandsAsync(next);
    }

    private async void OnEditQuickCommandClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: QuickCommandListItem item })
        {
            return;
        }

        var result = await new QuickCommandEditorWindow(item.Command).ShowDialog<QuickCommand?>(this);
        if (result is null)
        {
            return;
        }

        var next = _viewModel.QuickCommands
            .Select(static entry => CloneCommand(entry.Command))
            .Select(command => string.Equals(command.Id, item.Command.Id, StringComparison.Ordinal) ? result : command)
            .ToList();
        await SaveQuickCommandsAsync(next);
    }

    private async void OnDeleteQuickCommandClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: QuickCommandListItem item })
        {
            return;
        }

        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "删除快捷命令", $"要删除“{item.Name}”吗？", "删除");
        if (confirmed != true)
        {
            return;
        }

        await SaveQuickCommandsAsync(_viewModel.QuickCommands
            .Where(entry => !string.Equals(entry.Command.Id, item.Command.Id, StringComparison.Ordinal))
            .Select(static entry => CloneCommand(entry.Command))
            .ToList());
    }

    private async void OnCopyQuickCommandClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: QuickCommandListItem item })
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(item.Command.Command);
        }
    }

    private async void OnRunQuickCommandClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is Control { DataContext: QuickCommandListItem item })
        {
            await DispatchQuickCommandAsync(item.Command);
        }
    }

    private async Task SaveQuickCommandsAsync(IReadOnlyList<QuickCommand> commands)
    {
        try
        {
            await _viewModel.SaveQuickCommandsAsync(commands, CancellationToken.None);
            RefreshTerminalQuickCommands();
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法保存快捷命令", exception);
        }
    }

    private async void OnAddPrivateKeyClick(object? sender, RoutedEventArgs eventArgs)
    {
        var result = await new PrivateKeyEditorWindow(null).ShowDialog<PrivateKeyEditorResult?>(this);
        if (result is null)
        {
            return;
        }

        var identity = await SavePrivateKeyMaterialAsync(result);
        await SavePrivateKeysAsync(_viewModel.GetPrivateKeys().Append(identity).ToList());
    }

    private async void OnEditPrivateKeyClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: PrivateKeyIdentity identity })
        {
            return;
        }

        var result = await new PrivateKeyEditorWindow(identity).ShowDialog<PrivateKeyEditorResult?>(this);
        if (result is null)
        {
            return;
        }

        var updatedIdentity = await SavePrivateKeyMaterialAsync(result);
        await SavePrivateKeysAsync(_viewModel.GetPrivateKeys()
            .Select(current => string.Equals(current.Id, identity.Id, StringComparison.Ordinal) ? updatedIdentity : current)
            .ToList());
        if (identity.SourceType == PrivateKeySourceType.Text && updatedIdentity.SourceType == PrivateKeySourceType.File)
        {
            _privateKeyMaterialStore.DeleteManagedFile(identity.PrivateKeyPath);
        }
    }

    private async void OnDeletePrivateKeyClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: PrivateKeyIdentity identity })
        {
            return;
        }

        var detail = identity.SourceType == PrivateKeySourceType.Text
            ? $"要移除“{identity.Name}”吗？将删除 SSHMini 保存的私钥文件。"
            : $"要移除“{identity.Name}”吗？不会删除原始私钥文件。";
        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "移除私钥引用", detail, "移除");
        if (confirmed != true)
        {
            return;
        }

        await SavePrivateKeysAsync(_viewModel.GetPrivateKeys()
            .Where(current => !string.Equals(current.Id, identity.Id, StringComparison.Ordinal))
            .ToList());
        if (identity.SourceType == PrivateKeySourceType.Text)
        {
            _privateKeyMaterialStore.DeleteManagedFile(identity.PrivateKeyPath);
        }
    }

    private async Task SavePrivateKeysAsync(IReadOnlyList<PrivateKeyIdentity> identities)
    {
        try
        {
            await _viewModel.SavePrivateKeysAsync(identities, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法保存私钥引用", exception);
        }
    }

    private async void OnAddProxyClick(object? sender, RoutedEventArgs eventArgs)
    {
        var result = await new ProxyEditorWindow(null).ShowDialog<ProxyDefinition?>(this);
        if (result is not null)
        {
            await SaveProxiesAsync(_viewModel.GetProxies().Append(result).ToList());
            await PersistProxyCredentialsAsync(result);
        }
    }

    private async void OnEditProxyClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: ProxyDefinition proxy })
        {
            return;
        }

        if (_syncCredentialVault.Exists)
        {
            var vault = await UnlockCredentialVaultAsync();
            if (vault is not null
                && vault.ProxiesByProxyId.TryGetValue(proxy.Id, out var storedCredentials))
            {
                proxy.Username = storedCredentials.Username;
                proxy.Password = storedCredentials.Password;
                proxy.Method = storedCredentials.Method;
            }
        }

        var result = await new ProxyEditorWindow(proxy).ShowDialog<ProxyDefinition?>(this);
        if (result is null)
        {
            return;
        }

        await SaveProxiesAsync(_viewModel.GetProxies()
            .Select(current => string.Equals(current.Id, proxy.Id, StringComparison.Ordinal) ? result : current)
            .ToList());
        await PersistProxyCredentialsAsync(result);
    }

    private async void OnDeleteProxyClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Control { DataContext: ProxyDefinition proxy })
        {
            return;
        }

        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "删除代理", $"要删除“{proxy.Name}”吗？已引用它的服务器不会自动修改。", "删除");
        if (confirmed != true)
        {
            return;
        }

        await SaveProxiesAsync(_viewModel.GetProxies()
            .Where(current => !string.Equals(current.Id, proxy.Id, StringComparison.Ordinal))
            .ToList());
        if (_syncCredentialVault.Exists)
        {
            var vault = await UnlockCredentialVaultAsync();
            if (vault is not null)
            {
                await _syncCredentialVault.RemoveProxyAsync(proxy.Id, _syncMasterPassword!, CancellationToken.None);
            }
        }
    }

    private async Task PersistProxyCredentialsAsync(ProxyDefinition proxy)
    {
        var hasCredentials = proxy.Type is ProxyType.Socks5 or ProxyType.Shadowsocks
            && (!string.IsNullOrEmpty(proxy.Username)
                || !string.IsNullOrEmpty(proxy.Password)
                || !string.IsNullOrEmpty(proxy.Method));
        if (!hasCredentials)
        {
            if (_syncCredentialVault.Exists)
            {
                var vault = await UnlockCredentialVaultAsync();
                if (vault is not null)
                {
                    await _syncCredentialVault.RemoveProxyAsync(proxy.Id, _syncMasterPassword!, CancellationToken.None);
                }
            }

            return;
        }

        var unlockResult = await UnlockCredentialVaultAsync();
        if (unlockResult is null)
        {
            return;
        }

        await _syncCredentialVault.UpsertProxyAsync(
            proxy.Id,
            new ProxyCredentials
            {
                Username = proxy.Username,
                Password = proxy.Password,
                Method = proxy.Method
            },
            _syncMasterPassword!,
            CancellationToken.None);
    }

    private async Task SaveProxiesAsync(IReadOnlyList<ProxyDefinition> proxies)
    {
        try
        {
            await _viewModel.SaveProxiesAsync(proxies, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ShowSaveFailureAsync("无法保存代理", exception);
        }
    }

    private async Task<PrivateKeyIdentity> SavePrivateKeyMaterialAsync(PrivateKeyEditorResult result)
    {
        var identity = result.Identity.Clone();
        if (identity.SourceType == PrivateKeySourceType.Text)
        {
            identity.PrivateKeyPath = await _privateKeyMaterialStore.SaveTextAsync(
                identity.Id,
                result.KeyText ?? throw new InvalidOperationException("私钥文本不能为空。"),
                CancellationToken.None);
        }

        return identity;
    }

    private async Task DispatchQuickCommandAsync(QuickCommand command)
    {
        if (command.Command.Contains('\r') || command.Command.Contains('\n'))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法执行快捷命令", "快捷命令不能包含换行。");
            return;
        }

        var terminalWindow = _lastActiveTerminal;
        if (terminalWindow is null || !_terminalWindows.Contains(terminalWindow))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "SSH 未连接", "请先打开并完成认证的终端，再执行快捷命令。");
            return;
        }

        if (!terminalWindow.IsConnected)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "SSH 未连接", "目标服务器尚未建立 SSH 会话。");
            return;
        }

        if (QuickCommandSafety.RequiresExecutionConfirmation(command.Command))
        {
            var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "确认执行快捷命令", "该命令包含高风险关键字，立即执行前需要确认。", "立即执行");
            if (confirmed != true)
            {
                return;
            }
        }

        terminalWindow.ActivateWorkspace();
        try
        {
            await terminalWindow.ExecuteQuickCommandAsync(command, CancellationToken.None);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Quick command execution failed: {exception.GetType().Name}.");
        }
    }

    private void RefreshTerminalQuickCommands()
    {
        foreach (var terminalWindow in _terminalWindows)
        {
            terminalWindow.UpdateQuickCommands(_viewModel.GetQuickCommands());
        }
    }

    private async Task ConnectProfileAsync(ServerProfile profile)
    {
        var existingWorkspace = _terminalWindows.FirstOrDefault(window => window.HasServer(profile.Id));
        if (existingWorkspace is not null)
        {
            existingWorkspace.SelectServer(profile.Id);
            existingWorkspace.ActivateWorkspace();
            _lastActiveTerminal = existingWorkspace;
            return;
        }

        if (_pseudoTerminalFactory is null || _sshLocator is null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "SSH 不可用", "此平台尚未提供 SSH 终端实现。");
            return;
        }

        var sshExecutable = await _sshLocator.FindExecutableAsync("ssh", CancellationToken.None);
        if (sshExecutable is null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "未找到 SSH", "请安装系统 OpenSSH 客户端后重试。");
            return;
        }

        var settings = _viewModel.GetSettings();
        if (profile.AuthType == AuthType.PrivateKey)
        {
            await _privateKeyMaterialStore.RepairOpenSshPrivateKeyLineEndingAsync(profile.PrivateKeyPath ?? string.Empty, CancellationToken.None);
            _privateKeyMaterialStore.RepairManagedFilePermissions(profile.PrivateKeyPath ?? string.Empty);
        }

        ResolvedProxy? proxy;
        try
        {
            proxy = await ResolveProxyAsync(profile);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法使用代理", "请检查所选代理或跳板服务器配置。");
            System.Diagnostics.Trace.TraceError($"Proxy resolution failed: {exception.GetType().Name}.");
            return;
        }

        _transientPasswords.TryGetValue(profile.Id, out var transientPassword);
        transientPassword ??= profile.Password;
        var sftpExecutable = await _sshLocator.FindExecutableAsync("sftp", CancellationToken.None);
        var session = new SessionTabViewModel(
            new SshSession(
                profile,
                _pseudoTerminalFactory.Create(),
                sshExecutable,
                connectionOptions: new SshConnectionOptions(settings.ServerAliveIntervalSeconds, settings.ServerAliveCountMax, proxy),
                screen: new TerminalScreen(scrollbackCapacity: settings.ScrollbackLines),
                transientPassword: transientPassword),
            sftpExecutable is null
                ? null
                : new SftpFileManager(profile, _pseudoTerminalFactory, sftpExecutable, proxy, transientPassword));
        var terminalWindow = GetReusableTerminalWorkspace();
        if (terminalWindow is null)
        {
            terminalWindow = new TerminalWorkspaceWindow(session, settings, _viewModel.GetQuickCommands());
            terminalWindow.Closed += OnTerminalWorkspaceClosed;
            terminalWindow.Activated += OnTerminalWorkspaceActivated;
            _terminalWindows.Add(terminalWindow);
        }
        else
        {
            terminalWindow.AddSession(session, settings, _viewModel.GetQuickCommands());
        }

        terminalWindow.ActivateWorkspace();
        _lastActiveTerminal = terminalWindow;

        try
        {
            await terminalWindow.ConnectSessionAsync(profile.Id, CancellationToken.None);
            var updatedProfile = profile.Clone();
            updatedProfile.LastConnectedAt = DateTimeOffset.UtcNow;
            await _viewModel.SaveProfileAsync(updatedProfile, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await terminalWindow.CloseSessionAsync(profile.Id);
            await ConfirmationDialog.ShowInformationAsync(this, "无法启动 SSH", "无法启动 SSH 进程。请检查服务器信息和系统 SSH 安装。");
            System.Diagnostics.Trace.TraceError($"SSH start failed: {exception.GetType().Name}.");
        }
    }

    private TerminalWorkspaceWindow? GetReusableTerminalWorkspace()
    {
        if (_lastActiveTerminal is not null && _terminalWindows.Contains(_lastActiveTerminal))
        {
            return _lastActiveTerminal;
        }

        return _terminalWindows.LastOrDefault();
    }

    private void OnTerminalWorkspaceClosed(object? sender, EventArgs eventArgs)
    {
        if (sender is not TerminalWorkspaceWindow window)
        {
            return;
        }

        window.Closed -= OnTerminalWorkspaceClosed;
        window.Activated -= OnTerminalWorkspaceActivated;
        _terminalWindows.Remove(window);
        if (ReferenceEquals(_lastActiveTerminal, window))
        {
            _lastActiveTerminal = _terminalWindows.LastOrDefault();
        }
    }

    private void OnTerminalWorkspaceActivated(object? sender, EventArgs eventArgs)
    {
        if (sender is TerminalWorkspaceWindow window)
        {
            _lastActiveTerminal = window;
        }
    }

    private async Task OpenScpTransferWindowAsync(ServerProfile profile, ScpTransferDirection direction)
    {
        if (_pseudoTerminalFactory is null || _sshLocator is null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "scp 不可用", "此平台尚未提供 SCP 终端实现。");
            return;
        }

        var scpExecutable = await _sshLocator.FindExecutableAsync("scp", CancellationToken.None);
        if (scpExecutable is null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "未找到 scp", "请安装系统 OpenSSH 客户端后重试。");
            return;
        }

        ResolvedProxy? proxy;
        try
        {
            proxy = await ResolveProxyAsync(profile);
        }
        catch (Exception exception)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法使用代理", "请检查所选代理或跳板服务器配置。");
            System.Diagnostics.Trace.TraceError($"SCP proxy resolution failed: {exception.GetType().Name}.");
            return;
        }

        new ScpTransferWindow(profile, direction, _pseudoTerminalFactory, scpExecutable, proxy).Show();
    }

    private async Task<ResolvedProxy?> ResolveProxyAsync(ServerProfile profile)
    {
        ResolvedProxy.Network? systemProxy = null;
        if (profile.ProxyMode == ProxyMode.System)
        {
            systemProxy = OperatingSystem.IsWindows()
                ? WindowsSystemProxyResolver.Resolve()
                : await MacOSSystemProxyResolver.ResolveAsync(CancellationToken.None);
            if (systemProxy is null)
            {
                throw new InvalidOperationException("未检测到可用的系统 HTTP 或 SOCKS5 代理。");
            }
        }

        var resolved = ProxyResolver.Resolve(profile, _viewModel.GetProxies(), _viewModel.GetProfiles(), systemProxy);
        if (resolved is ResolvedProxy.Network network
            && profile.ProxyMode == ProxyMode.Managed
            && !string.IsNullOrWhiteSpace(profile.ManagedProxyId)
            && _syncCredentialVault.Exists)
        {
            var vault = await UnlockCredentialVaultAsync();
            if (vault is not null
                && vault.ProxiesByProxyId.TryGetValue(profile.ManagedProxyId, out var storedCredentials))
            {
                return network with
                {
                    Username = storedCredentials.Username,
                    Password = storedCredentials.Password,
                    Method = storedCredentials.Method
                };
            }
        }

        return resolved;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        ApplyTheme(settings.Theme);
        foreach (var terminalWindow in _terminalWindows)
        {
            terminalWindow.ApplySettings(settings);
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (!_viewModel.CloseWindowExits && !eventArgs.IsProgrammatic)
        {
            eventArgs.Cancel = true;
            Hide();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.Property == WindowStateProperty && WindowState == WindowState.Minimized)
        {
            Hide();
        }
    }

    private static void ApplyTheme(ApplicationTheme theme)
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        application.RequestedThemeVariant = theme switch
        {
            ApplicationTheme.Light => ThemeVariant.Light,
            ApplicationTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    private void OnClosed(object? sender, EventArgs eventArgs)
    {
        Opened -= OnOpened;
        Closing -= OnClosing;
        Closed -= OnClosed;
        PropertyChanged -= OnWindowPropertyChanged;
        _viewModel.AddServerRequested -= OnAddServerRequested;
        _viewModel.EditServerRequested -= OnEditServerRequested;
        _viewModel.DeleteServerRequested -= OnDeleteServerRequested;
        _viewModel.ConnectServerRequested -= OnConnectServerRequested;
        _viewModel.ManageGroupsRequested -= OnManageGroupsRequested;
        _viewModel.ImportConfigurationRequested -= OnImportConfigurationRequested;
        _viewModel.ExportConfigurationRequested -= OnExportConfigurationRequested;
        _viewModel.RecoveryWarning -= OnRecoveryWarning;
        _viewModel.OperationFailed -= OnOperationFailed;
        _viewModel.SettingsChanged -= OnSettingsChanged;
        _transientPasswords.Clear();
        _syncMasterPassword = null;
    }

    private static QuickCommand CloneCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };
}

internal enum SyncDirection
{
    Upload,
    Download
}
