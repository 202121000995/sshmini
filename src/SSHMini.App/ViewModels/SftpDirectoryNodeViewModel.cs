using System.Collections.ObjectModel;

namespace SSHMini.App.ViewModels;

public sealed class SftpDirectoryNodeViewModel(string name, string path) : ViewModelBase
{
    private bool _isLoaded;

    public string Name { get; } = name;

    public string Path { get; } = path;

    public bool IsLoaded
    {
        get => _isLoaded;
        set => SetProperty(ref _isLoaded, value);
    }

    public ObservableCollection<SftpDirectoryNodeViewModel> Children { get; } = [];
}
