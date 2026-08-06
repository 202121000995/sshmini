namespace SSHMini.Core.Services;

/// <summary>Contains configuration data and non-fatal recovery information.</summary>
public sealed record ConfigurationReadResult<T>(T Value, bool RecoveredFromBackup, string? Warning);
