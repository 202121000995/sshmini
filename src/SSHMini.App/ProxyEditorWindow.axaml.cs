using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Core.Validation;

namespace SSHMini.App;

public partial class ProxyEditorWindow : Window
{
    private readonly Control _socks5Panel;
    private readonly Control _shadowsocksPanel;
    private readonly TextBox _usernameInput;
    private readonly TextBox _socks5PasswordInput;
    private readonly ComboBox _methodSelector;
    private readonly TextBox _shadowsocksPasswordInput;
    private readonly TextBox _ssLinkInput;

    public ProxyEditorWindow(ProxyDefinition? proxy)
    {
        InitializeComponent();
        _socks5Panel = this.FindControl<Control>("Socks5CredentialsPanel") ?? throw new InvalidOperationException("SOCKS5 凭据控件未加载。");
        _shadowsocksPanel = this.FindControl<Control>("ShadowsocksPanel") ?? throw new InvalidOperationException("Shadowsocks 控件未加载。");
        _usernameInput = this.FindControl<TextBox>("UsernameInput") ?? throw new InvalidOperationException("用户名控件未加载。");
        _socks5PasswordInput = this.FindControl<TextBox>("Socks5PasswordInput") ?? throw new InvalidOperationException("SOCKS5 密码控件未加载。");
        _methodSelector = this.FindControl<ComboBox>("MethodSelector") ?? throw new InvalidOperationException("加密方式控件未加载。");
        _shadowsocksPasswordInput = this.FindControl<TextBox>("ShadowsocksPasswordInput") ?? throw new InvalidOperationException("Shadowsocks 密码控件未加载。");
        _ssLinkInput = this.FindControl<TextBox>("SsLinkInput") ?? throw new InvalidOperationException("ss:// 链接控件未加载。");
        EditableProxy = proxy?.Clone() ?? new ProxyDefinition { Port = 1080, Type = ProxyType.Socks5 };
        SelectedMethod = string.IsNullOrWhiteSpace(EditableProxy.Method) ? "aes-128-gcm" : EditableProxy.Method;
        _usernameInput.Text = EditableProxy.Username;
        _socks5PasswordInput.Text = EditableProxy.Password;
        _shadowsocksPasswordInput.Text = EditableProxy.Password;
        DataContext = this;
        Title = proxy is null ? "添加代理" : "编辑代理";
        UpdatePanels();
    }

    public ProxyDefinition EditableProxy { get; }

    public string SelectedMethod
    {
        get => _selectedMethod;
        set => _selectedMethod = value;
    }

    private string _selectedMethod = "aes-128-gcm";

    public IReadOnlyList<ProxyTypeOption> Types { get; } =
    [
        new(ProxyType.Http, "HTTP CONNECT"),
        new(ProxyType.Socks5, "SOCKS5"),
        new(ProxyType.Shadowsocks, "Shadowsocks")
    ];

    public IReadOnlyList<string> Methods { get; } =
    [
        "aes-128-gcm",
        "aes-256-gcm",
        "chacha20-ietf-poly1305",
        "2022-blake3-aes-128-gcm",
        "2022-blake3-aes-256-gcm",
        "2022-blake3-chacha20-poly1305"
    ];

    private void OnSsLinkChanged(object? sender, TextChangedEventArgs eventArgs)
    {
        if (sender is TextBox { Text: { } text } && ShadowsocksUriCodec.Parse(text) is { } link)
        {
            ApplyLink(link);
        }
    }

    private void OnParseSsLinkClick(object? sender, RoutedEventArgs eventArgs)
    {
        var link = ShadowsocksUriCodec.Parse(SsLinkInput.Text ?? string.Empty);
        if (link is null)
        {
            _ = ConfirmationDialog.ShowInformationAsync(this, "解析失败", "无法解析该 ss:// 链接。");
            return;
        }

        ApplyLink(link);
    }

    private void ApplyLink(ShadowsocksLink link)
    {
        EditableProxy.Type = ProxyType.Shadowsocks;
        EditableProxy.Host = link.Host;
        EditableProxy.Port = link.Port;
        EditableProxy.Method = link.Method;
        EditableProxy.Password = link.Password;
        if (string.IsNullOrWhiteSpace(EditableProxy.Name))
        {
            EditableProxy.Name = string.IsNullOrWhiteSpace(link.Tag)
                ? $"{link.Host}:{link.Port}"
                : link.Tag;
        }

        SelectedMethod = link.Method;
        _shadowsocksPasswordInput.Text = link.Password;
        _methodSelector.SelectedItem = link.Method;
        DataContext = null;
        DataContext = this;
        UpdatePanels();
    }

    private void OnTypeChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is ComboBox { SelectedValue: ProxyType type })
        {
            EditableProxy.Type = type;
        }

        UpdatePanels();
    }

    private void UpdatePanels()
    {
        _socks5Panel.IsVisible = EditableProxy.Type == ProxyType.Socks5;
        _shadowsocksPanel.IsVisible = EditableProxy.Type == ProxyType.Shadowsocks;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs)
    {
        EditableProxy.Name = EditableProxy.Name.Trim();
        EditableProxy.Host = EditableProxy.Host.Trim();
        EditableProxy.Username = string.IsNullOrWhiteSpace(_usernameInput.Text) ? null : _usernameInput.Text.Trim();
        EditableProxy.Password = null;
        if (EditableProxy.Type == ProxyType.Socks5)
        {
            EditableProxy.Password = string.IsNullOrWhiteSpace(_socks5PasswordInput.Text) ? null : _socks5PasswordInput.Text;
        }
        else if (EditableProxy.Type == ProxyType.Shadowsocks)
        {
            EditableProxy.Password = string.IsNullOrWhiteSpace(_shadowsocksPasswordInput.Text) ? null : _shadowsocksPasswordInput.Text;
            EditableProxy.Method = string.IsNullOrWhiteSpace(_selectedMethod) ? "aes-128-gcm" : _selectedMethod;
        }

        var errors = ProxyDefinitionValidator.Validate(EditableProxy)
            .Where(static issue => issue.Severity == ValidationSeverity.Error)
            .Select(static issue => issue.Message)
            .ToList();
        if (errors.Count > 0)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查代理", string.Join(Environment.NewLine, errors));
            return;
        }

        Close(EditableProxy.Clone());
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}

public sealed record ProxyTypeOption(ProxyType Value, string DisplayName);