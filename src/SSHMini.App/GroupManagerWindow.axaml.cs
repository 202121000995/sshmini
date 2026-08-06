using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.App.ViewModels;
using SSHMini.Core.Models;

namespace SSHMini.App;

public partial class GroupManagerWindow : Window
{
    private readonly GroupManagerViewModel _viewModel;

    public GroupManagerWindow(IEnumerable<ServerGroup> groups)
    {
        _viewModel = new GroupManagerViewModel(groups);
        InitializeComponent();
        DataContext = _viewModel;
    }

    private async void OnAddClick(object? sender, RoutedEventArgs eventArgs) => await ShowValidationAsync(_viewModel.Add());

    private async void OnRenameClick(object? sender, RoutedEventArgs eventArgs) => await ShowValidationAsync(_viewModel.Rename());

    private async void OnDeleteClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (_viewModel.SelectedGroup is null)
        {
            await ShowValidationAsync("请先选择分组。");
            return;
        }

        var confirmed = await ConfirmationDialog.ShowConfirmationAsync(
            this,
            "删除分组",
            $"要删除分组“{_viewModel.SelectedGroup.Name}”吗？关联服务器不会被删除。",
            "删除");
        if (confirmed == true)
        {
            await ShowValidationAsync(_viewModel.Remove());
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs eventArgs) => Close(_viewModel.BuildResult());

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);

    private Task ShowValidationAsync(string? message) => string.IsNullOrEmpty(message)
        ? Task.CompletedTask
        : ConfirmationDialog.ShowInformationAsync(this, "无法保存分组", message);
}
