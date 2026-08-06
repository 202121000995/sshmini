using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.App.ViewModels;
using SSHMini.Core.Models;
using SSHMini.Core.Validation;

namespace SSHMini.App;

public partial class ServerEditorWindow : Window
{
    private readonly ServerEditorViewModel _viewModel;
    private readonly Control _privateKeyAuthenticationPanel;
    private readonly Control _passwordAuthenticationPanel;
    private readonly TextBox _passwordInput;
    private readonly Control _managedProxyPanel;
    private readonly Control _jumpHostPanel;

    public ServerEditorWindow(
        ServerProfile? profile,
        IEnumerable<string> groupNames,
        IEnumerable<PrivateKeyIdentity> privateKeys,
        IEnumerable<ProxyDefinition> proxies,
        IEnumerable<ServerProfile> jumpHosts)
    {
        InitializeComponent();
        _privateKeyAuthenticationPanel = this.FindControl<Control>("PrivateKeyAuthenticationPanel")
            ?? throw new InvalidOperationException("私钥认证控件未加载。");
        _passwordAuthenticationPanel = this.FindControl<Control>("PasswordAuthenticationPanel")
            ?? throw new InvalidOperationException("密码认证控件未加载。");
        _passwordInput = this.FindControl<TextBox>("PasswordInput")
            ?? throw new InvalidOperationException("密码输入控件未加载。");
        _managedProxyPanel = this.FindControl<Control>("ManagedProxyPanel")
            ?? throw new InvalidOperationException("已保存代理控件未加载。");
        _jumpHostPanel = this.FindControl<Control>("JumpHostPanel")
            ?? throw new InvalidOperationException("跳板服务器控件未加载。");
        _viewModel = new ServerEditorViewModel(profile?.Clone() ?? new ServerProfile(), groupNames, privateKeys, proxies, jumpHosts);
        _passwordInput.Text = _viewModel.Profile.Password;
        DataContext = _viewModel;
        Title = profile is null ? "添加服务器" : "编辑服务器";
        UpdateAuthenticationPanels();
        UpdateProxyPanels();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs)
    {
        var issues = ServerProfileValidator.Validate(_viewModel.Profile);
        var errors = issues
            .Where(static issue => issue.Severity == ValidationSeverity.Error)
            .Select(static issue => issue.Message)
            .ToList();

        if (errors.Count > 0)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查服务器信息", string.Join(Environment.NewLine, errors));
            return;
        }

        var warnings = issues
            .Where(static issue => issue.Severity == ValidationSeverity.Warning)
            .Select(static issue => issue.Message)
            .ToList();

        if (warnings.Count > 0)
        {
            var confirmed = await ConfirmationDialog.ShowConfirmationAsync(
                this,
                "检查服务器信息",
                string.Join(Environment.NewLine, warnings),
                "仍然保存");

            if (confirmed != true)
            {
                return;
            }
        }

        var password = _viewModel.Profile.AuthType == AuthType.Password && !string.IsNullOrEmpty(_passwordInput.Text)
            ? _passwordInput.Text
            : null;
        _viewModel.Profile.Password = password;
        Close(new ServerEditorResult(_viewModel.Profile.Clone(), password));
    }

    private void OnAuthenticationTypeChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is ComboBox { SelectedValue: AuthType authType })
        {
            _viewModel.Profile.AuthType = authType;
            if (authType != AuthType.Password)
            {
                _passwordInput.Text = string.Empty;
                _viewModel.Profile.Password = null;
            }
        }

        UpdateAuthenticationPanels();
    }

    private void UpdateAuthenticationPanels()
    {
        _privateKeyAuthenticationPanel.IsVisible = _viewModel.Profile.AuthType == AuthType.PrivateKey;
        _passwordAuthenticationPanel.IsVisible = _viewModel.Profile.AuthType == AuthType.Password;
    }

    private void OnProxyModeChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is ComboBox { SelectedValue: ProxyMode mode })
        {
            _viewModel.Profile.ProxyMode = mode;
            if (mode != ProxyMode.Managed)
            {
                _viewModel.Profile.ManagedProxyId = null;
            }

            if (mode != ProxyMode.JumpHost)
            {
                _viewModel.Profile.JumpHostServerId = null;
            }
        }

        UpdateProxyPanels();
    }

    private void UpdateProxyPanels()
    {
        _managedProxyPanel.IsVisible = _viewModel.Profile.ProxyMode == ProxyMode.Managed;
        _jumpHostPanel.IsVisible = _viewModel.Profile.ProxyMode == ProxyMode.JumpHost;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}
