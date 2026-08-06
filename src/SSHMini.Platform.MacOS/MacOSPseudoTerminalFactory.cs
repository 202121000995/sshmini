using SSHMini.Platform.Abstractions;

namespace SSHMini.Platform.MacOS;

/// <summary>Creates Unix PTY instances backed by macOS system APIs.</summary>
public sealed class MacOSPseudoTerminalFactory : IPseudoTerminalFactory
{
    public IPseudoTerminal Create() => new MacOSPseudoTerminal();
}
