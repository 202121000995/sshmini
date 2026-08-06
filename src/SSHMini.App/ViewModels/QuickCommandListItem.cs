using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class QuickCommandListItem
{
    public QuickCommandListItem(QuickCommand command)
    {
        Command = command ?? throw new ArgumentNullException(nameof(command));
    }

    public QuickCommand Command { get; }

    public string Name => Command.Name;

    public string CommandText => Command.Command;
}
