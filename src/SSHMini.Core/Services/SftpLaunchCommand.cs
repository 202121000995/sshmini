namespace SSHMini.Core.Services;

/// <summary>Contains an sftp executable and separate arguments ready for a pseudo terminal process.</summary>
public sealed record SftpLaunchCommand(string Executable, IReadOnlyList<string> Arguments);
