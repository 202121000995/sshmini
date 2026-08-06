namespace SSHMini.Core.Services;

/// <summary>Contains an executable and separate arguments ready for a pseudo terminal process.</summary>
public sealed record SshLaunchCommand(string Executable, IReadOnlyList<string> Arguments);
