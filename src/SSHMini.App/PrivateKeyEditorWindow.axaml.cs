using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SSHMini.Core.Models;

namespace SSHMini.App;

public partial class PrivateKeyEditorWindow : Window
{
    private readonly Control _fileSourcePanel;
    private readonly Control _textSourcePanel;
    private readonly TextBox _keyTextInput;

    public PrivateKeyEditorWindow(PrivateKeyIdentity? identity)
    {
        InitializeComponent();
        _fileSourcePanel = this.FindControl<Control>("FileSourcePanel")
            ?? throw new InvalidOperationException("私钥文件控件未加载。");
        _textSourcePanel = this.FindControl<Control>("TextSourcePanel")
            ?? throw new InvalidOperationException("私钥文本控件未加载。");
        _keyTextInput = this.FindControl<TextBox>("KeyTextInput")
            ?? throw new InvalidOperationException("私钥文本输入控件未加载。");
        EditableIdentity = identity?.Clone() ?? new PrivateKeyIdentity();
        DataContext = this;
        Title = identity is null ? "添加私钥" : "编辑私钥";
        UpdateSourcePanels();
        Opened += OnOpened;
    }

    public PrivateKeyIdentity EditableIdentity { get; }

    public IReadOnlyList<PrivateKeySourceOption> SourceTypes { get; } =
    [
        new(PrivateKeySourceType.File, "文件"),
        new(PrivateKeySourceType.Text, "文本")
    ];

    private async void OnOpened(object? sender, EventArgs eventArgs)
    {
        Opened -= OnOpened;
        if (EditableIdentity.SourceType == PrivateKeySourceType.Text)
        {
            await LoadKeyTextAsync();
        }
    }

    private async void OnSourceTypeChanged(object? sender, SelectionChangedEventArgs eventArgs)
    {
        if (sender is ComboBox { SelectedValue: PrivateKeySourceType sourceType })
        {
            EditableIdentity.SourceType = sourceType;
        }

        UpdateSourcePanels();
        if (EditableIdentity.SourceType == PrivateKeySourceType.Text)
        {
            await LoadKeyTextAsync();
        }
    }

    private async void OnChooseFileClick(object? sender, RoutedEventArgs eventArgs)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择 OpenSSH 私钥文件",
            AllowMultiple = false
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        EditableIdentity.PrivateKeyPath = path;
        if (string.IsNullOrWhiteSpace(EditableIdentity.Name))
        {
            EditableIdentity.Name = Path.GetFileName(path);
        }

        DataContext = null;
        DataContext = this;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArgs)
    {
        EditableIdentity.Name = EditableIdentity.Name.Trim();
        if (string.IsNullOrWhiteSpace(EditableIdentity.Name))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查私钥", "名称不能为空。");
            return;
        }

        if (EditableIdentity.SourceType == PrivateKeySourceType.File)
        {
            EditableIdentity.PrivateKeyPath = EditableIdentity.PrivateKeyPath.Trim();
            if (string.IsNullOrWhiteSpace(EditableIdentity.PrivateKeyPath))
            {
                await ConfirmationDialog.ShowInformationAsync(this, "检查私钥", "请选择私钥文件。");
                return;
            }

            if (!File.Exists(EditableIdentity.PrivateKeyPath))
            {
                var confirmed = await ConfirmationDialog.ShowConfirmationAsync(this, "检查私钥", "所选私钥文件当前不存在，仍然保存该引用吗？", "仍然保存");
                if (confirmed != true)
                {
                    return;
                }
            }

            Close(new PrivateKeyEditorResult(EditableIdentity.Clone(), null));
            return;
        }

        var keyText = _keyTextInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(keyText))
        {
            await ConfirmationDialog.ShowInformationAsync(this, "检查私钥", "请输入私钥文本。");
            return;
        }

        Close(new PrivateKeyEditorResult(EditableIdentity.Clone(), keyText));
    }

    private async Task LoadKeyTextAsync()
    {
        if (!string.IsNullOrEmpty(_keyTextInput.Text) || string.IsNullOrWhiteSpace(EditableIdentity.PrivateKeyPath))
        {
            return;
        }

        try
        {
            if (File.Exists(EditableIdentity.PrivateKeyPath))
            {
                _keyTextInput.Text = await File.ReadAllTextAsync(EditableIdentity.PrivateKeyPath, CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Private key text could not be read: {exception.GetType().Name}.");
        }
    }

    private void UpdateSourcePanels()
    {
        _fileSourcePanel.IsVisible = EditableIdentity.SourceType == PrivateKeySourceType.File;
        _textSourcePanel.IsVisible = EditableIdentity.SourceType == PrivateKeySourceType.Text;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs eventArgs) => Close(null);
}

public sealed record PrivateKeySourceOption(PrivateKeySourceType Value, string DisplayName);

public sealed record PrivateKeyEditorResult(PrivateKeyIdentity Identity, string? KeyText);
