using System.Globalization;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Builds safe scp argument lists without shell command concatenation.</summary>
public sealed class ScpCommandBuilder
{
    public ScpLaunchCommand Build(
        ServerProfile profile,
        string scpExecutable,
        ScpTransferRequest transfer,
        bool nonInteractive = false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(scpExecutable);
        ArgumentNullException.ThrowIfNull(transfer);

        ValidateProfile(profile);
        if (!Enum.IsDefined(transfer.Direction))
        {
            throw new ArgumentOutOfRangeException(nameof(transfer), "Transfer direction is invalid.");
        }

        ValidatePath(transfer.LocalPath, nameof(transfer));
        ValidatePath(transfer.RemotePath, nameof(transfer));

        var arguments = new List<string>
        {
            "-P", profile.Port.ToString(CultureInfo.InvariantCulture)
        };

        OpenSshProxyArguments.AddTo(arguments, transfer.Proxy, profile.Host);

        if (nonInteractive)
        {
            arguments.Add("-o");
            arguments.Add("BatchMode=yes");
            arguments.Add("-o");
            arguments.Add("PasswordAuthentication=no");
            arguments.Add("-o");
            arguments.Add("KbdInteractiveAuthentication=no");
            arguments.Add("-o");
            arguments.Add("NumberOfPasswordPrompts=0");
            arguments.Add("-o");
            arguments.Add("StrictHostKeyChecking=yes");
        }

        if (profile.AuthType == AuthType.PrivateKey)
        {
            if (string.IsNullOrWhiteSpace(profile.PrivateKeyPath))
            {
                throw new ArgumentException("A private key path is required for private key authentication.", nameof(profile));
            }

            if (nonInteractive)
            {
                arguments.Add("-o");
                arguments.Add("IdentitiesOnly=yes");
            }

            arguments.Add("-i");
            arguments.Add(profile.PrivateKeyPath);
        }

        var remoteTarget = $"{SshCommandBuilder.FormatRemoteTarget(profile.Username, profile.Host)}:{transfer.RemotePath}";
        if (transfer.Direction == ScpTransferDirection.Upload)
        {
            arguments.Add(transfer.LocalPath);
            arguments.Add(remoteTarget);
        }
        else
        {
            arguments.Add(remoteTarget);
            arguments.Add(transfer.LocalPath);
        }

        return new ScpLaunchCommand(scpExecutable, arguments);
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

    private static void ValidatePath(string path, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);
        if (path.IndexOf('\0') >= 0)
        {
            throw new ArgumentException("Paths cannot contain a null character.", parameterName);
        }
    }
}
