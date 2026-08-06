using Avalonia.Controls;
using Avalonia.Interactivity;

namespace SSHMini.App;

public partial class ConfirmationDialog : Window
{
    private ConfirmationDialog(string title, string message, string confirmText, bool showCancel)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.IsVisible = showCancel;
    }

    public static Task<bool?> ShowConfirmationAsync(Window owner, string title, string message, string confirmText) =>
        new ConfirmationDialog(title, message, confirmText, showCancel: true).ShowDialog<bool?>(owner);

    public static Task<bool?> ShowInformationAsync(Window owner, string title, string message) =>
        new ConfirmationDialog(title, message, "确定", showCancel: false).ShowDialog<bool?>(owner);

    private void OnConfirmClick(object? sender, RoutedEventArgs eventArgs) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(false);
}
