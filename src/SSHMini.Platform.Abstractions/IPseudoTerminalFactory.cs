namespace SSHMini.Platform.Abstractions;

/// <summary>Creates a pseudo terminal for the current operating system.</summary>
public interface IPseudoTerminalFactory
{
    IPseudoTerminal Create();
}
