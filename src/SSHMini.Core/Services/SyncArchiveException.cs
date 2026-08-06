namespace SSHMini.Core.Services;

/// <summary>Indicates that an encrypted sync archive could not be created or safely opened.</summary>
public sealed class SyncArchiveException : Exception
{
    public SyncArchiveException(string message)
        : base(message)
    {
    }
}
