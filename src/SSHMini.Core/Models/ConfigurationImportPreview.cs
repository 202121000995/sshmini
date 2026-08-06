namespace SSHMini.Core.Models;

public sealed record ConfigurationImportPreview(int DuplicateServerCount);

public sealed record ConfigurationImportResult(
    int AddedServerCount,
    int OverwrittenServerCount,
    int SkippedServerCount,
    int ImportedCommandCount);
