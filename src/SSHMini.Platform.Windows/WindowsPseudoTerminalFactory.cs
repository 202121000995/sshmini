using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.Windows;

/// <summary>Creates ConPTY-backed pseudo terminals.</summary>
public sealed class WindowsPseudoTerminalFactory : IPseudoTerminalFactory
{
    public IPseudoTerminal Create() => new WindowsPseudoTerminal();
}
