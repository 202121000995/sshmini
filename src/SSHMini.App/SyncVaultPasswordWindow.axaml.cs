using Avalonia.Controls;
using Avalonia.Interactivity;

namespace SSHMini.App;

public partial class SyncVaultPasswordWindow : Window
{
    private readonly bool _isNewVault;

    public SyncVaultPasswordWindow(bool isNewVault)
    {
        _isNewVault = isNewVault;
        InitializeComponent();
        Title = isNewVault ? "设置同步主密码" : "解锁同步凭据";
        DescriptionTextBlock.Text = isNewVault
            ? "主密码用于加密保存同步凭据和同步密码。"
            : "输入主密码以解锁已保存的同步凭据。";
        ConfirmLabel.IsVisible = isNewVault;
        ConfirmInput.IsVisible = isNewVault;
    }

    private async void OnContinueClick(object? sender, RoutedEventArgs eventArgs)
    {
        var password = PasswordInput.Text;
        if (string.IsNullOrWhiteSpace(password))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查主密码", "请输入主密码。");
            return;
        }

        if (_isNewVault && !string.Equals(password, ConfirmInput.Text, StringComparison.Ordinal))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查主密码", "两次输入的主密码不一致。");
            return;
        }

        PasswordInput.Text = string.Empty;
        ConfirmInput.Text = string.Empty;
        Close(password);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}
