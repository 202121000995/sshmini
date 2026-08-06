using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.App;

public partial class SyncWindow : Window
{
    private readonly Control _webDavPanel;
    private readonly Control _s3Panel;
    private readonly TextBox _webDavUsernameInput;
    private readonly TextBox _webDavPasswordInput;
    private readonly TextBox _s3AccessKeyInput;
    private readonly TextBox _s3SecretKeyInput;
    private readonly TextBox _s3SessionTokenInput;
    private readonly TextBox _archivePasswordInput;
    private readonly IReadOnlyDictionary<string, SyncRemoteCredentials> _savedCredentials;

    public SyncWindow(
        IEnumerable<SyncRemoteConnection> savedConnections,
        IReadOnlyDictionary<string, SyncRemoteCredentials> savedCredentials,
        SyncRemoteConnection? initialConnection = null)
    {
        ArgumentNullException.ThrowIfNull(savedConnections);
        ArgumentNullException.ThrowIfNull(savedCredentials);
        InitializeComponent();
        _webDavPanel = this.FindControl<Control>("WebDavPanel") ?? throw new InvalidOperationException("WebDAV 控件未加载。");
        _s3Panel = this.FindControl<Control>("S3Panel") ?? throw new InvalidOperationException("S3 控件未加载。");
        _webDavUsernameInput = this.FindControl<TextBox>("WebDavUsernameInput") ?? throw new InvalidOperationException("WebDAV 用户名控件未加载。");
        _webDavPasswordInput = this.FindControl<TextBox>("WebDavPasswordInput") ?? throw new InvalidOperationException("WebDAV 密码控件未加载。");
        _s3AccessKeyInput = this.FindControl<TextBox>("S3AccessKeyInput") ?? throw new InvalidOperationException("S3 Access Key 控件未加载。");
        _s3SecretKeyInput = this.FindControl<TextBox>("S3SecretKeyInput") ?? throw new InvalidOperationException("S3 Secret Key 控件未加载。");
        _s3SessionTokenInput = this.FindControl<TextBox>("S3SessionTokenInput") ?? throw new InvalidOperationException("S3 Session Token 控件未加载。");
        _archivePasswordInput = this.FindControl<TextBox>("ArchivePasswordInput") ?? throw new InvalidOperationException("同步密码控件未加载。");
        SavedConnections = savedConnections.Select(SyncRemoteRepository.Clone).ToList();
        _savedCredentials = savedCredentials.ToDictionary(static pair => pair.Key, static pair => pair.Value.Clone(), StringComparer.Ordinal);
        EditableConnection = initialConnection is null
            ? new SyncRemoteConnection { Provider = SyncProvider.WebDav, ObjectKey = "sync.sshmini" }
            : SyncRemoteRepository.Clone(initialConnection);
        DataContext = this;
        ApplySavedCredentials(EditableConnection.Id);
        UpdateProviderPanels();
    }

    public IReadOnlyList<SyncRemoteConnection> SavedConnections { get; }

    public SyncRemoteConnection EditableConnection { get; private set; }

    public IReadOnlyList<SyncProviderOption> Providers { get; } =
    [
        new(SyncProvider.WebDav, "WebDAV"),
        new(SyncProvider.S3, "S3")
    ];

    private void OnSavedRemoteChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is not ComboBox { SelectedItem: SyncRemoteConnection selected })
        {
            return;
        }

        EditableConnection = SyncRemoteRepository.Clone(selected);
        DataContext = null;
        DataContext = this;
        ApplySavedCredentials(EditableConnection.Id);
        UpdateProviderPanels();
    }

    private void OnProviderChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is ComboBox { SelectedValue: SyncProvider provider })
        {
            EditableConnection.Provider = provider;
        }

        UpdateProviderPanels();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs) => await CloseWithResultAsync(SyncOperation.Save);

    private async void OnTestClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (!TryValidate(out _, out var archivePassword))
        {
            return;
        }

        var connection = SyncRemoteRepository.Clone(EditableConnection);
        try
        {
            var tested = await TestConnectionAsync(connection, archivePassword!, CancellationToken.None);
            await ConfirmationDialog.ShowInformationAsync(this, "测试结果", tested ? "连接测试通过，可以保存。" : "连接测试失败，请检查地址、凭据和网络。");
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Sync connection test failed: {exception.GetType().Name}.");
            await ConfirmationDialog.ShowInformationAsync(this, "测试失败", "无法连接到远程位置。请检查地址、凭据和网络连接。");
        }
    }

    private async Task<bool> TestConnectionAsync(
        SyncRemoteConnection connection,
        string archivePassword,
        CancellationToken cancellationToken)
    {
        if (connection.Provider == SyncProvider.WebDav)
        {
            using var client = new HttpClient();
            var request = CreateWebDavRequest(connection, _webDavUsernameInput.Text ?? string.Empty, _webDavPasswordInput.Text ?? string.Empty);
            return await new WebDavSyncTransport(client).TestAsync(request, cancellationToken);
        }

        var s3Request = new S3SyncRequest(
            connection,
            _s3AccessKeyInput.Text ?? string.Empty,
            _s3SecretKeyInput.Text ?? string.Empty,
            _s3SessionTokenInput.Text);
        return await new S3SyncTransport(new AwsS3SyncClientFactory()).TestAsync(s3Request, cancellationToken);
    }

    private async Task CloseWithResultAsync(SyncOperation operation)
    {
        if (!TryValidate(out var connection, out var archivePassword))
        {
            return;
        }

        Close(new SyncWindowResult(
            operation,
            connection!,
            archivePassword!,
            _webDavUsernameInput.Text,
            _webDavPasswordInput.Text,
            _s3AccessKeyInput.Text,
            _s3SecretKeyInput.Text,
            _s3SessionTokenInput.Text));
    }

    private bool TryValidate(out SyncRemoteConnection? connection, out string? archivePassword)
    {
        connection = null;
        archivePassword = null;
        EditableConnection.Name = EditableConnection.Name.Trim();
        EditableConnection.RemoteEndpoint = EditableConnection.RemoteEndpoint.Trim();
        EditableConnection.ObjectKey = EditableConnection.ObjectKey.Trim();
        EditableConnection.RemoteDirectory = NormalizeOptional(EditableConnection.RemoteDirectory);
        EditableConnection.S3Bucket = NormalizeOptional(EditableConnection.S3Bucket);
        EditableConnection.S3Region = NormalizeOptional(EditableConnection.S3Region);
        archivePassword = _archivePasswordInput.Text;
        if (string.IsNullOrWhiteSpace(EditableConnection.Name) || string.IsNullOrWhiteSpace(archivePassword))
        {
            _ = ConfirmationDialog.ShowInformationAsync(this, "检查同步", "同步名称和同步密码不能为空。");
            return false;
        }

        if (EditableConnection.Provider == SyncProvider.WebDav)
        {
            if (!Uri.TryCreate(EditableConnection.RemoteEndpoint, UriKind.Absolute, out var endpoint)
                || endpoint.Scheme is not ("http" or "https")
                || string.IsNullOrWhiteSpace(EditableConnection.ObjectKey)
                || string.IsNullOrWhiteSpace(_webDavUsernameInput.Text)
                || string.IsNullOrWhiteSpace(_webDavPasswordInput.Text))
            {
                _ = ConfirmationDialog.ShowInformationAsync(this, "检查同步", "请填写 WebDAV 地址、远程目录/文件和凭据。");
                return false;
            }
        }
        else if (string.IsNullOrWhiteSpace(EditableConnection.S3Bucket)
                 || string.IsNullOrWhiteSpace(EditableConnection.S3Region)
                 || string.IsNullOrWhiteSpace(EditableConnection.ObjectKey)
                 || string.IsNullOrWhiteSpace(_s3AccessKeyInput.Text)
                 || string.IsNullOrWhiteSpace(_s3SecretKeyInput.Text))
        {
            _ = ConfirmationDialog.ShowInformationAsync(this, "检查同步", "请填写 S3 Bucket、区域、对象键和访问凭据。");
            return false;
        }

        connection = SyncRemoteRepository.Clone(EditableConnection);
        return true;
    }

    private static WebDavSyncRequest CreateWebDavRequest(SyncRemoteConnection connection, string username, string password)
    {
        var endpoint = new Uri(connection.RemoteEndpoint, UriKind.Absolute);
        var path = CombineRemotePath(connection.RemoteDirectory, connection.ObjectKey).TrimStart('/');
        var archiveUrl = endpoint.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
            ? new Uri(endpoint, path)
            : new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/{path}");
        return new WebDavSyncRequest(archiveUrl, archiveUrl, username, password, endpoint, connection.RemoteDirectory);
    }

    private static string CombineRemotePath(string? directory, string objectKey)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return objectKey;
        }

        return $"{directory.Trim().TrimEnd('/')}/{objectKey.TrimStart('/')}";
    }

    private void UpdateProviderPanels()
    {
        _webDavPanel.IsVisible = EditableConnection.Provider == SyncProvider.WebDav;
        _s3Panel.IsVisible = EditableConnection.Provider == SyncProvider.S3;
    }

    private void ApplySavedCredentials(string remoteId)
    {
        if (!_savedCredentials.TryGetValue(remoteId, out var credentials))
        {
            return;
        }

        _webDavUsernameInput.Text = credentials.WebDavUsername;
        _webDavPasswordInput.Text = credentials.WebDavPassword;
        _s3AccessKeyInput.Text = credentials.S3AccessKeyId;
        _s3SecretKeyInput.Text = credentials.S3SecretAccessKey;
        _s3SessionTokenInput.Text = credentials.S3SessionToken;
        _archivePasswordInput.Text = credentials.ArchivePassword;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record SyncProviderOption(SyncProvider Value, string DisplayName);

public enum SyncOperation
{
    Save
}

public sealed record SyncWindowResult(
    SyncOperation Operation,
    SyncRemoteConnection Connection,
    string ArchivePassword,
    string? WebDavUsername,
    string? WebDavPassword,
    string? S3AccessKeyId,
    string? S3SecretAccessKey,
    string? S3SessionToken);
