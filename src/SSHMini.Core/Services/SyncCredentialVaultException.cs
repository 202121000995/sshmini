namespace SSHMini.Core.Services;

/// <summary>Indicates that an encrypted sync credential vault could not be safely opened.</summary>
public sealed class SyncCredentialVaultException : Exception
{
    public SyncCredentialVaultException(string message)
        : base(message)
    {
    }
}
