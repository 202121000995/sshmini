using Avalonia.Controls;
using Avalonia.Interactivity;
using SSHMini.Core.Models;

namespace SSHMini.App;

public partial class QuickCommandEditorWindow : Window
{
    public QuickCommandEditorWindow(QuickCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        InitializeComponent();
        EditableCommand = CloneCommand(command);
        DataContext = this;
        Title = string.IsNullOrWhiteSpace(command.Name) ? "新增快捷命令" : "编辑快捷命令";
    }

    public QuickCommand EditableCommand { get; }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs)
    {
        EditableCommand.Name = EditableCommand.Name.Trim();
        if (string.IsNullOrWhiteSpace(EditableCommand.Name)
            || string.IsNullOrWhiteSpace(EditableCommand.Command))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查快捷命令", "名称和命令不能为空。");
            return;
        }

        if (EditableCommand.Command.Contains('\r') || EditableCommand.Command.Contains('\n'))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查快捷命令", "命令不能包含换行。");
            return;
        }

        Close(CloneCommand(EditableCommand));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);

    private static QuickCommand CloneCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };
}
