namespace SSHMini.Core.Validation;

public enum ValidationSeverity
{
    Warning,
    Error
}

/// <summary>Represents a human-readable validation result for editable configuration.</summary>
public sealed record ValidationIssue(ValidationSeverity Severity, string Message);
