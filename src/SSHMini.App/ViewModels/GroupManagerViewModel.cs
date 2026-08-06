using System.Collections.ObjectModel;
using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class GroupManagerViewModel : ViewModelBase
{
    private ServerGroup? _selectedGroup;
    private string _groupName = string.Empty;

    public GroupManagerViewModel(IEnumerable<ServerGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        Groups = new ObservableCollection<ServerGroup>(groups.Select(static group => group.Clone()));
    }

    public ObservableCollection<ServerGroup> Groups { get; }

    public ServerGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (SetProperty(ref _selectedGroup, value))
            {
                GroupName = value?.Name ?? string.Empty;
            }
        }
    }

    public string GroupName
    {
        get => _groupName;
        set => SetProperty(ref _groupName, value);
    }

    public string? Add()
    {
        var name = GroupName.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return "请输入分组名称。";
        }

        if (Groups.Any(group => string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return "分组名称已存在。";
        }

        var group = new ServerGroup { Name = name, SortOrder = Groups.Count };
        Groups.Add(group);
        SelectedGroup = group;
        return null;
    }

    public string? Rename()
    {
        if (SelectedGroup is null)
        {
            return "请先选择分组。";
        }

        var name = GroupName.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return "请输入分组名称。";
        }

        if (Groups.Any(group => !ReferenceEquals(group, SelectedGroup) && string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return "分组名称已存在。";
        }

        var index = Groups.IndexOf(SelectedGroup);
        var renamed = SelectedGroup.Clone();
        renamed.Name = name;
        Groups[index] = renamed;
        SelectedGroup = renamed;
        return null;
    }

    public string? Remove()
    {
        if (SelectedGroup is null)
        {
            return "请先选择分组。";
        }

        Groups.Remove(SelectedGroup);
        SelectedGroup = null;
        return null;
    }

    public List<ServerGroup> BuildResult() => Groups
        .Select(static group => group.Clone())
        .OrderBy(static group => group.SortOrder)
        .ToList();
}
