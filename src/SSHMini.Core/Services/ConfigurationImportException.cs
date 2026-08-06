namespace SSHMini.Core.Services;

public sealed class ConfigurationImportException : Exception
{
    public ConfigurationImportException(string message)
        : base(message)
    {
    }

    public ConfigurationImportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
