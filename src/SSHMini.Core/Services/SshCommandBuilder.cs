using System.Globalization;
using System.Net;
using System.Net.Sockets;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Builds safe system-SSH argument lists without shell command concatenation.</summary>
public sealed class SshCommandBuilder
{
    public SshLaunchCommand Build(
        ServerProfile profile,
        string sshExecutable,
        SshConnectionOptions? options = null,
        string? remoteCommand = null,
        bool nonInteractive = false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(sshExecutable);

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

        options ??= new SshConnectionOptions();
        options.Validate();

        var arguments = new List<string>
        {
            "-p", profile.Port.ToString(CultureInfo.InvariantCulture),
            "-o", $"ServerAliveInterval={options.ServerAliveIntervalSeconds.ToString(CultureInfo.InvariantCulture)}",
            "-o", $"ServerAliveCountMax={options.ServerAliveCountMax.ToString(CultureInfo.InvariantCulture)}"
        };

        OpenSshProxyArguments.AddTo(arguments, options.Proxy, profile.Host);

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

        arguments.Add(FormatRemoteTarget(profile.Username, profile.Host));
        if (!string.IsNullOrWhiteSpace(remoteCommand))
        {
            arguments.Add(remoteCommand);
        }

        return new SshLaunchCommand(sshExecutable, arguments);
    }

    public static string FormatRemoteTarget(string username, string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var normalizedHost = host.Trim();
        var addressCandidate = normalizedHost.Trim('[', ']');
        if (IPAddress.TryParse(addressCandidate, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            normalizedHost = $"[{addressCandidate}]";
        }

        return $"{username}@{normalizedHost}";
    }
}
