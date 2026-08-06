using System.Globalization;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Builds safe system-sftp argument lists without shell command concatenation.</summary>
public sealed class SftpCommandBuilder
{
    public SftpLaunchCommand Build(ServerProfile profile, string sftpExecutable, ResolvedProxy? proxy = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(sftpExecutable);
        ValidateProfile(profile);

        var arguments = new List<string>
        {
            "-P", profile.Port.ToString(CultureInfo.InvariantCulture)
        };

        OpenSshProxyArguments.AddTo(arguments, proxy, profile.Host);
        if (profile.AuthType == AuthType.PrivateKey)
        {
            if (string.IsNullOrWhiteSpace(profile.PrivateKeyPath))
            {
                throw new ArgumentException("A private key path is required for private key authentication.", nameof(profile));
            }

            arguments.Add("-i");
            arguments.Add(profile.PrivateKeyPath);
        }

        arguments.Add(SshCommandBuilder.FormatRemoteTarget(profile.Username, profile.Host));
        return new SftpLaunchCommand(sftpExecutable, arguments);
    }

    private static void ValidateProfile(ServerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Host))
        {
            throw new ArgumentException("Host is required.", nameof(profile));
        }

        if (string.IsNullOrWhiteSpace(profile.Username))
        {
            throw new ArgumentException("Username is required.", nameof(profile));
        }

        if (profile.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(profile), "Port must be between 1 and 65535.");
        }
    }
}
