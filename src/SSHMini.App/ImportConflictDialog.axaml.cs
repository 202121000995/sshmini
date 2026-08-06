using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.Core.Models;

namespace SSHMini.App;

public partial class ImportConflictDialog : Window
{
    private ImportConflictDialog(int duplicateCount)
    {
        InitializeComponent();
        MessageText.Text = $"发现 {duplicateCount} 个服务器与本机已有服务器的主机、端口和用户名相同。请选择处理方式。";
    }

    public static Task<ImportDuplicateResolution?> ShowAsync(Window owner, int duplicateCount) =>
        new ImportConflictDialog(duplicateCount).ShowDialog<ImportDuplicateResolution?>(owner);

    private void OnSkipClick(object? sender, RoutedEventArgs eventArgs) => Close(ImportDuplicateResolution.Skip);

    private void OnOverwriteClick(object? sender, RoutedEventArgs eventArgs) => Close(ImportDuplicateResolution.Overwrite);

    private void OnKeepBothClick(object? sender, RoutedEventArgs eventArgs) => Close(ImportDuplicateResolution.KeepBoth);

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}
