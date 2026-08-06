using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.App.ViewModels;
using SSHMini.Core.Models;

namespace SSHMini.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsWindowViewModel _viewModel;

    public SettingsWindow(AppSettings settings)
    {
        _viewModel = new SettingsWindowViewModel(settings);
        InitializeComponent();
        DataContext = _viewModel;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs)
    {
        var validationMessage = _viewModel.Validate();
        if (validationMessage is not null)
        {
            await ConfirmationDialog.ShowInformationAsync(this, "无法保存设置", validationMessage);
            return;
        }

        Close(_viewModel.BuildResult());
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}
