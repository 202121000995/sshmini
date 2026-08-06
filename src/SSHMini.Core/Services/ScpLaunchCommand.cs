namespace SSHMini.Core.Services;

/// <summary>Contains an scp executable and separate arguments ready for a pseudo terminal process.</summary>
public sealed record ScpLaunchCommand(string Executable, IReadOnlyList<string> Arguments);
