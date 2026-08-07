using System.Text.Json;
using SSHMini.Core.Models;
using SSHMini.Core.Services;
using SSHMini.Core.Validation;

namespace SSHMini.Mcp;

/// <summary>Maps MCP tool calls to the Core configuration repositories.</summary>
public sealed class SshMiniMcpTools
{
    private readonly ServerProfileRepository _servers;
    private readonly ProxyDefinitionRepository _proxies;
    private readonly QuickCommandRepository _quickCommands;
    private readonly PrivateKeyRepository _privateKeys;
    private readonly AppSettingsRepository _settings;
    private readonly IRemoteSshExecutor _remoteSshExecutor;
    private readonly bool _commandExecutionEnabled;

    public SshMiniMcpTools(
        string configurationDirectory,
        IRemoteSshExecutor? remoteSshExecutor = null,
        bool commandExecutionEnabled = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationDirectory);
        var store = new JsonConfigurationStore(configurationDirectory);
        _servers = new ServerProfileRepository(store);
        _proxies = new ProxyDefinitionRepository(store);
        _quickCommands = new QuickCommandRepository(store);
        _privateKeys = new PrivateKeyRepository(store);
        _settings = new AppSettingsRepository(store);
        _remoteSshExecutor = remoteSshExecutor ?? new SystemRemoteSshExecutor();
        _commandExecutionEnabled = commandExecutionEnabled;
    }

    public async Task<McpToolResult> InvokeAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        try
        {
            return name switch
            {
                "list_servers" => await ListServersAsync(cancellationToken).ConfigureAwait(false),
                "upsert_server" => await UpsertServerAsync(arguments, cancellationToken).ConfigureAwait(false),
                "delete_server" => await DeleteServerAsync(arguments, cancellationToken).ConfigureAwait(false),
                "list_proxies" => await ListProxiesAsync(cancellationToken).ConfigureAwait(false),
                "upsert_proxy" => await UpsertProxyAsync(arguments, cancellationToken).ConfigureAwait(false),
                "delete_proxy" => await DeleteProxyAsync(arguments, cancellationToken).ConfigureAwait(false),
                "list_quick_commands" => await ListQuickCommandsAsync(cancellationToken).ConfigureAwait(false),
                "upsert_quick_command" => await UpsertQuickCommandAsync(arguments, cancellationToken).ConfigureAwait(false),
                "delete_quick_command" => await DeleteQuickCommandAsync(arguments, cancellationToken).ConfigureAwait(false),
                "list_private_keys" => await ListPrivateKeysAsync(cancellationToken).ConfigureAwait(false),
                "add_private_key_file" => await AddPrivateKeyFileAsync(arguments, cancellationToken).ConfigureAwait(false),
                "execute_ssh_command" => await ExecuteSshCommandAsync(arguments, cancellationToken).ConfigureAwait(false),
                "upload_file" => await TransferFileAsync(arguments, ScpTransferDirection.Upload, cancellationToken).ConfigureAwait(false),
                "download_file" => await TransferFileAsync(arguments, ScpTransferDirection.Download, cancellationToken).ConfigureAwait(false),
                _ => McpToolResult.Error("Unknown tool.")
            };
        }
        catch (ToolInputException exception)
        {
            return McpToolResult.Error(exception.Message);
        }
    }

    private async Task<McpToolResult> ListServersAsync(CancellationToken cancellationToken)
    {
        var result = await _servers.LoadAsync(cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new
        {
            servers = result.Value
                .OrderBy(static server => server.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToServerResult)
                .ToList(),
            warning = result.Warning
        });
    }

    private async Task<McpToolResult> UpsertServerAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var name = RequiredString(arguments, "name");
        var host = RequiredString(arguments, "host");
        var username = RequiredString(arguments, "username");
        var port = RequiredInt(arguments, "port");
        var authType = RequiredAuthType(arguments, "auth_type", "authType");
        var id = OptionalString(arguments, "id");
        var loaded = await _servers.LoadAsync(cancellationToken).ConfigureAwait(false);
        var profile = string.IsNullOrWhiteSpace(id)
            ? new ServerProfile()
            : loaded.Value.FirstOrDefault(server => string.Equals(server.Id, id, StringComparison.Ordinal))?.Clone();

        if (profile is null)
        {
            return McpToolResult.Error("No server exists with the supplied id.");
        }

        profile.Name = name;
        profile.Host = host;
        profile.Port = port;
        profile.Username = username;
        profile.AuthType = authType;
        ApplyOptionalString(arguments, profile, static (server, value) => server.PrivateKeyPath = value, "private_key_path", "privateKeyPath");
        ApplyOptionalString(arguments, profile, static (server, value) => server.Group = value, "group");
        ApplyOptionalString(arguments, profile, static (server, value) => server.Remarks = value, "remarks");
        ApplyOptionalString(arguments, profile, static (server, value) => server.Password = value, "password");
        ApplyOptionalProxyMode(arguments, profile, "proxy_mode", "proxyMode");
        ApplyOptionalString(arguments, profile, static (server, value) => server.ManagedProxyId = value, "managed_proxy_id", "managedProxyId");
        ApplyOptionalString(arguments, profile, static (server, value) => server.JumpHostServerId = value, "jump_host_server_id", "jumpHostServerId");
        ServerProfileValidator.Normalize(profile);

        var errors = ServerProfileValidator.Validate(profile)
            .Where(static issue => issue.Severity == ValidationSeverity.Error)
            .Select(static issue => issue.Message)
            .ToList();
        if (errors.Count > 0)
        {
            return McpToolResult.Error(string.Join(" ", errors));
        }

        var warnings = ServerProfileValidator.Validate(profile)
            .Where(static issue => issue.Severity == ValidationSeverity.Warning)
            .Select(static issue => issue.Message)
            .ToList();
        var updated = loaded.Value.Select(static server => server.Clone()).ToList();
        var existingIndex = updated.FindIndex(server => string.Equals(server.Id, profile.Id, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            updated[existingIndex] = profile.Clone();
        }
        else
        {
            updated.Add(profile.Clone());
        }

        await _servers.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new { server = ToServerResult(profile), warnings });
    }

    private async Task<McpToolResult> DeleteServerAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = RequiredString(arguments, "id");
        var loaded = await _servers.LoadAsync(cancellationToken).ConfigureAwait(false);
        var updated = loaded.Value.Where(server => !string.Equals(server.Id, id, StringComparison.Ordinal)).ToList();
        var deleted = updated.Count != loaded.Value.Count;
        if (deleted)
        {
            await _servers.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        }

        return McpToolResult.Success(new { id, deleted });
    }

    private async Task<McpToolResult> ListProxiesAsync(CancellationToken cancellationToken)
    {
        var result = await _proxies.LoadAsync(cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new
        {
            proxies = result.Value
                .OrderBy(static proxy => proxy.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToProxyResult)
                .ToList(),
            warning = result.Warning
        });
    }

    private async Task<McpToolResult> UpsertProxyAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var name = RequiredString(arguments, "name");
        var type = RequiredProxyType(arguments, "type");
        var host = RequiredString(arguments, "host");
        var port = RequiredInt(arguments, "port");
        var id = OptionalString(arguments, "id");
        var loaded = await _proxies.LoadAsync(cancellationToken).ConfigureAwait(false);
        var proxy = string.IsNullOrWhiteSpace(id)
            ? new ProxyDefinition()
            : loaded.Value.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal))?.Clone();

        if (proxy is null)
        {
            return McpToolResult.Error("No proxy exists with the supplied id.");
        }

        proxy.Name = name;
        proxy.Type = type;
        proxy.Host = host;
        proxy.Port = port;
        ProxyDefinitionValidator.Normalize(proxy);

        var errors = ProxyDefinitionValidator.Validate(proxy)
            .Where(static issue => issue.Severity == ValidationSeverity.Error)
            .Select(static issue => issue.Message)
            .ToList();
        if (errors.Count > 0)
        {
            return McpToolResult.Error(string.Join(" ", errors));
        }

        var updated = loaded.Value.Select(static item => item.Clone()).ToList();
        var existingIndex = updated.FindIndex(item => string.Equals(item.Id, proxy.Id, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            updated[existingIndex] = proxy.Clone();
        }
        else
        {
            updated.Add(proxy.Clone());
        }

        await _proxies.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new { proxy = ToProxyResult(proxy) });
    }

    private async Task<McpToolResult> DeleteProxyAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = RequiredString(arguments, "id");
        var loaded = await _proxies.LoadAsync(cancellationToken).ConfigureAwait(false);
        var updated = loaded.Value.Where(proxy => !string.Equals(proxy.Id, id, StringComparison.Ordinal)).ToList();
        var deleted = updated.Count != loaded.Value.Count;
        if (deleted)
        {
            await _proxies.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        }

        return McpToolResult.Success(new { id, deleted });
    }

    private async Task<McpToolResult> ListQuickCommandsAsync(CancellationToken cancellationToken)
    {
        var result = await _quickCommands.LoadAsync(cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new
        {
            quickCommands = result.Value
                .OrderBy(static command => command.SortOrder)
                .ThenBy(static command => command.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToQuickCommandResult)
                .ToList(),
            warning = result.Warning
        });
    }

    private async Task<McpToolResult> UpsertQuickCommandAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var name = RequiredString(arguments, "name").Trim();
        var command = RequiredString(arguments, "command").Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(command) || ContainsLineBreak(command))
        {
            return McpToolResult.Error("Quick-command name and command are required, and the command cannot contain line breaks.");
        }

        var id = OptionalString(arguments, "id");
        var loaded = await _quickCommands.LoadAsync(cancellationToken).ConfigureAwait(false);
        var commandToSave = string.IsNullOrWhiteSpace(id)
            ? new QuickCommand { SortOrder = loaded.Value.Count }
            : loaded.Value.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (commandToSave is null)
        {
            return McpToolResult.Error("No quick command exists with the supplied id.");
        }

        commandToSave = new QuickCommand
        {
            Id = commandToSave.Id,
            Name = name,
            Command = command,
            SortOrder = OptionalInt(arguments, "sort_order", "sortOrder") ?? commandToSave.SortOrder
        };
        var updated = loaded.Value.Select(CloneQuickCommand).ToList();
        var existingIndex = updated.FindIndex(item => string.Equals(item.Id, commandToSave.Id, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            updated[existingIndex] = commandToSave;
        }
        else
        {
            updated.Add(commandToSave);
        }

        await _quickCommands.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new { quickCommand = ToQuickCommandResult(commandToSave) });
    }

    private async Task<McpToolResult> DeleteQuickCommandAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = RequiredString(arguments, "id");
        var loaded = await _quickCommands.LoadAsync(cancellationToken).ConfigureAwait(false);
        var updated = loaded.Value.Where(command => !string.Equals(command.Id, id, StringComparison.Ordinal)).ToList();
        var deleted = updated.Count != loaded.Value.Count;
        if (deleted)
        {
            await _quickCommands.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        }

        return McpToolResult.Success(new { id, deleted });
    }

    private async Task<McpToolResult> ListPrivateKeysAsync(CancellationToken cancellationToken)
    {
        var result = await _privateKeys.LoadAsync(cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new
        {
            privateKeys = result.Value
                .OrderBy(static identity => identity.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToPrivateKeyResult)
                .ToList(),
            warning = result.Warning
        });
    }

    private async Task<McpToolResult> AddPrivateKeyFileAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var name = RequiredString(arguments, "name").Trim();
        var path = RequiredString(arguments, "private_key_path", "privateKeyPath").Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return McpToolResult.Error("Private-key name is required.");
        }

        if (!File.Exists(path))
        {
            return McpToolResult.Error("The private-key file does not exist.");
        }

        var loaded = await _privateKeys.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.Value.Any(identity => string.Equals(identity.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return McpToolResult.Error("A private key with that name already exists.");
        }

        var identity = new PrivateKeyIdentity
        {
            Name = name,
            PrivateKeyPath = path,
            SourceType = PrivateKeySourceType.File,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var updated = loaded.Value.Select(static item => item.Clone()).Append(identity).ToList();
        await _privateKeys.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return McpToolResult.Success(new { privateKey = ToPrivateKeyResult(identity) });
    }

    private async Task<McpToolResult> ExecuteSshCommandAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (!_commandExecutionEnabled)
        {
            return McpToolResult.Error("Remote command execution is disabled. Start SSHMini MCP with --enable-command-execution or SSHMINI_ENABLE_COMMAND_EXECUTION=1.");
        }

        var serverId = RequiredString(arguments, "server_id", "serverId");
        var remoteCommand = RequiredString(arguments, "command");
        if (remoteCommand.Length > 32_768)
        {
            return McpToolResult.Error("command must not exceed 32768 characters.");
        }

        var timeoutSeconds = OptionalInt(arguments, "timeout_seconds", "timeoutSeconds") ?? 30;
        if (timeoutSeconds is < 1 or > 300)
        {
            return McpToolResult.Error("timeout_seconds must be between 1 and 300.");
        }

        var connection = await ResolveMcpConnectionAsync(serverId, cancellationToken).ConfigureAwait(false);
        if (connection.Error is not null)
        {
            return connection.Error;
        }

        var profile = connection.Profile!;
        var settings = await _settings.LoadAsync(cancellationToken).ConfigureAwait(false);
        var connectionOptions = new SshConnectionOptions(
            NormalizeSetting(settings.Value.ServerAliveIntervalSeconds, 1, 3600, 30),
            NormalizeSetting(settings.Value.ServerAliveCountMax, 1, 100, 3));
        var launchCommand = new SshCommandBuilder().Build(
            profile,
            FindSystemSshExecutable(),
            connectionOptions with { Proxy = connection.Proxy },
            remoteCommand,
            nonInteractive: true);
        var result = await _remoteSshExecutor.ExecuteAsync(
            launchCommand,
            TimeSpan.FromSeconds(timeoutSeconds),
            cancellationToken).ConfigureAwait(false);
        return new McpToolResult(
            new
            {
                serverId = profile.Id,
                exitCode = result.ExitCode,
                result.TimedOut,
                stdout = result.StandardOutput,
                stderr = result.StandardError,
                result.StandardOutputTruncated,
                result.StandardErrorTruncated
            },
            result.TimedOut || result.ExitCode != 0);
    }

    private async Task<McpToolResult> TransferFileAsync(
        JsonElement arguments,
        ScpTransferDirection direction,
        CancellationToken cancellationToken)
    {
        if (!_commandExecutionEnabled)
        {
            return McpToolResult.Error("Remote command execution is disabled. Start SSHMini MCP with --enable-command-execution or SSHMINI_ENABLE_COMMAND_EXECUTION=1.");
        }

        var serverId = RequiredString(arguments, "server_id", "serverId");
        var localPath = NormalizeLocalTransferPath(RequiredString(arguments, "local_path", "localPath"), "local_path");
        var remotePath = ValidateRemoteTransferPath(RequiredString(arguments, "remote_path", "remotePath"));
        var timeoutSeconds = OptionalInt(arguments, "timeout_seconds", "timeoutSeconds") ?? 30;
        if (timeoutSeconds is < 1 or > 300)
        {
            return McpToolResult.Error("timeout_seconds must be between 1 and 300.");
        }

        if (direction == ScpTransferDirection.Upload)
        {
            if (!File.Exists(localPath))
            {
                return McpToolResult.Error("local_path must name an existing file for upload.");
            }
        }
        else
        {
            if (Directory.Exists(localPath))
            {
                return McpToolResult.Error("local_path must name a file, not a directory.");
            }

            if (File.Exists(localPath) && OptionalBoolean(arguments, "overwrite") != true)
            {
                return McpToolResult.Error("local_path already exists. Pass overwrite=true to replace it.");
            }

            var parentDirectory = Path.GetDirectoryName(localPath);
            if (string.IsNullOrWhiteSpace(parentDirectory) || !Directory.Exists(parentDirectory))
            {
                return McpToolResult.Error("The parent directory of local_path does not exist.");
            }
        }

        var connection = await ResolveMcpConnectionAsync(serverId, cancellationToken).ConfigureAwait(false);
        if (connection.Error is not null)
        {
            return connection.Error;
        }

        var profile = connection.Profile!;
        var scpCommand = new ScpCommandBuilder().Build(
            profile,
            FindSystemScpExecutable(),
            new ScpTransferRequest(direction, localPath, remotePath, connection.Proxy),
            nonInteractive: true);
        var result = await _remoteSshExecutor.ExecuteAsync(
            new SshLaunchCommand(scpCommand.Executable, scpCommand.Arguments),
            TimeSpan.FromSeconds(timeoutSeconds),
            cancellationToken).ConfigureAwait(false);
        return new McpToolResult(
            new
            {
                serverId = profile.Id,
                direction = direction == ScpTransferDirection.Upload ? "upload" : "download",
                localPath,
                remotePath,
                exitCode = result.ExitCode,
                result.TimedOut,
                stdout = result.StandardOutput,
                stderr = result.StandardError,
                result.StandardOutputTruncated,
                result.StandardErrorTruncated
            },
            result.TimedOut || result.ExitCode != 0);
    }

    private async Task<(ServerProfile? Profile, ResolvedProxy? Proxy, McpToolResult? Error)> ResolveMcpConnectionAsync(
        string serverId,
        CancellationToken cancellationToken)
    {
        var loadedServers = await _servers.LoadAsync(cancellationToken).ConfigureAwait(false);
        var profile = loadedServers.Value.FirstOrDefault(server => string.Equals(server.Id, serverId, StringComparison.Ordinal));
        if (profile is null)
        {
            return (null, null, McpToolResult.Error("No server exists with the supplied server_id."));
        }

        if (profile.AuthType == AuthType.Password)
        {
            return (null, null, McpToolResult.Error("Password-authenticated servers cannot be used through MCP remote operations. Use private_key or ssh_agent authentication."));
        }

        if (profile.AuthType == AuthType.PrivateKey && !File.Exists(profile.PrivateKeyPath))
        {
            return (null, null, McpToolResult.Error("The configured private-key file does not exist."));
        }

        try
        {
            ResolvedProxy.Network? systemProxy = null;
            if (profile.ProxyMode == ProxyMode.System)
            {
                systemProxy = await MacOSSystemProxyResolver.ResolveAsync(cancellationToken).ConfigureAwait(false);
                if (systemProxy is null)
                {
                    return (null, null, McpToolResult.Error("No active macOS HTTP or SOCKS5 system proxy is available."));
                }
            }

            var proxies = await _proxies.LoadAsync(cancellationToken).ConfigureAwait(false);
            var proxy = ProxyResolver.Resolve(profile, proxies.Value, loadedServers.Value, systemProxy);
            if (proxy is ResolvedProxy.Network network
                && (network.Type == ProxyType.Shadowsocks
                    || !string.IsNullOrWhiteSpace(network.Username)
                    || !string.IsNullOrWhiteSpace(network.Password)
                    || !string.IsNullOrWhiteSpace(network.Method)))
            {
                return (null, null, McpToolResult.Error("MCP remote operations support only unauthenticated HTTP or SOCKS5 network proxies."));
            }

            return (profile, proxy, null);
        }
        catch (ArgumentException exception)
        {
            return (null, null, McpToolResult.Error($"The configured proxy is invalid: {exception.Message}"));
        }
        catch (InvalidOperationException exception)
        {
            return (null, null, McpToolResult.Error($"The configured proxy is unavailable: {exception.Message}"));
        }
    }

    private static object ToServerResult(ServerProfile server) => new
    {
        server.Id,
        server.Name,
        server.Host,
        server.Port,
        server.Username,
        authType = ToToolAuthType(server.AuthType),
        privateKeyPath = server.PrivateKeyPath,
        password = server.Password is null ? null : "[redacted]",
        server.Group,
        server.Remarks,
        proxyMode = ToToolProxyMode(server.ProxyMode),
        server.ManagedProxyId,
        server.JumpHostServerId,
        server.LastConnectedAt
    };

    private static object ToProxyResult(ProxyDefinition proxy) => new
    {
        proxy.Id,
        proxy.Name,
        type = ToToolProxyType(proxy.Type),
        proxy.Host,
        proxy.Port
    };

    private static object ToQuickCommandResult(QuickCommand command) => new
    {
        command.Id,
        command.Name,
        command.Command,
        command.SortOrder
    };

    private static object ToPrivateKeyResult(PrivateKeyIdentity identity) => new
    {
        identity.Id,
        identity.Name,
        identity.PrivateKeyPath,
        sourceType = identity.SourceType == PrivateKeySourceType.File ? "file" : "text",
        identity.CreatedAt
    };

    private static void ApplyOptionalString(
        JsonElement arguments,
        ServerProfile profile,
        Action<ServerProfile, string?> apply,
        params string[] names)
    {
        if (!TryGetProperty(arguments, names, out var property))
        {
            return;
        }

        if (property.ValueKind == JsonValueKind.Null)
        {
            apply(profile, null);
            return;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            throw new ToolInputException($"{names[0]} must be a string or null.");
        }

        apply(profile, property.GetString());
    }

    private static void ApplyOptionalProxyMode(JsonElement arguments, ServerProfile profile, params string[] names)
    {
        if (!TryGetProperty(arguments, names, out var property))
        {
            return;
        }

        if (property.ValueKind == JsonValueKind.Null)
        {
            profile.ProxyMode = ProxyMode.None;
            return;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            throw new ToolInputException($"{names[0]} must be a string or null.");
        }

        profile.ProxyMode = ParseProxyMode(property.GetString(), names[0]);
    }

    private static AuthType RequiredAuthType(JsonElement arguments, params string[] names)
    {
        var value = RequiredString(arguments, names).Replace("_", string.Empty, StringComparison.Ordinal).Trim();
        if (string.Equals(value, "privatekey", StringComparison.OrdinalIgnoreCase))
        {
            return AuthType.PrivateKey;
        }

        if (string.Equals(value, "sshagent", StringComparison.OrdinalIgnoreCase))
        {
            return AuthType.SshAgent;
        }

        if (string.Equals(value, "password", StringComparison.OrdinalIgnoreCase))
        {
            return AuthType.Password;
        }

        throw new ToolInputException("auth_type must be private_key, ssh_agent, or password.");
    }

    private static string ToToolAuthType(AuthType value) => value switch
    {
        AuthType.PrivateKey => "private_key",
        AuthType.SshAgent => "ssh_agent",
        AuthType.Password => "password",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static ProxyType RequiredProxyType(JsonElement arguments, params string[] names)
    {
        var value = RequiredString(arguments, names).Trim();
        if (string.Equals(value, "http", StringComparison.OrdinalIgnoreCase))
        {
            return ProxyType.Http;
        }

        if (string.Equals(value, "socks5", StringComparison.OrdinalIgnoreCase))
        {
            return ProxyType.Socks5;
        }

        throw new ToolInputException("type must be http or socks5.");
    }

    private static string ToToolProxyType(ProxyType value) => value switch
    {
        ProxyType.Http => "http",
        ProxyType.Socks5 => "socks5",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static ProxyMode ParseProxyMode(string? value, string propertyName)
    {
        var normalized = value?.Replace("_", string.Empty, StringComparison.Ordinal).Trim();
        return normalized?.ToLowerInvariant() switch
        {
            "none" => ProxyMode.None,
            "system" => ProxyMode.System,
            "managed" => ProxyMode.Managed,
            "jumphost" => ProxyMode.JumpHost,
            _ => throw new ToolInputException($"{propertyName} must be none, system, managed, or jump_host.")
        };
    }

    private static string ToToolProxyMode(ProxyMode value) => value switch
    {
        ProxyMode.None => "none",
        ProxyMode.System => "system",
        ProxyMode.Managed => "managed",
        ProxyMode.JumpHost => "jump_host",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static string FindSystemSshExecutable() =>
        OperatingSystem.IsMacOS() && File.Exists("/usr/bin/ssh") ? "/usr/bin/ssh" : "ssh";

    private static string FindSystemScpExecutable() =>
        OperatingSystem.IsMacOS() && File.Exists("/usr/bin/scp") ? "/usr/bin/scp" : "scp";

    private static int NormalizeSetting(int value, int minimum, int maximum, int fallback) =>
        value >= minimum && value <= maximum ? value : fallback;

    private static string NormalizeLocalTransferPath(string path, string propertyName)
    {
        ValidateTransferPath(path, propertyName);
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ToolInputException($"{propertyName} is not a valid local path.");
        }
    }

    private static string ValidateRemoteTransferPath(string path)
    {
        ValidateTransferPath(path, "remote_path");
        return path;
    }

    private static void ValidateTransferPath(string path, string propertyName)
    {
        if (path.Length > 32_768)
        {
            throw new ToolInputException($"{propertyName} must not exceed 32768 characters.");
        }

        if (path.IndexOfAny(['\0', '\r', '\n']) >= 0)
        {
            throw new ToolInputException($"{propertyName} cannot contain a null character or line break.");
        }
    }

    private static string RequiredString(JsonElement arguments, params string[] names)
    {
        var value = OptionalString(arguments, names);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ToolInputException($"{names[0]} is required.");
        }

        return value;
    }

    private static string? OptionalString(JsonElement arguments, params string[] names)
    {
        if (!TryGetProperty(arguments, names, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            throw new ToolInputException($"{names[0]} must be a string.");
        }

        return property.GetString();
    }

    private static int RequiredInt(JsonElement arguments, params string[] names) =>
        OptionalInt(arguments, names) ?? throw new ToolInputException($"{names[0]} is required.");

    private static int? OptionalInt(JsonElement arguments, params string[] names)
    {
        if (!TryGetProperty(arguments, names, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out var value))
        {
            throw new ToolInputException($"{names[0]} must be an integer.");
        }

        return value;
    }

    private static bool? OptionalBoolean(JsonElement arguments, params string[] names)
    {
        if (!TryGetProperty(arguments, names, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
        {
            throw new ToolInputException($"{names[0]} must be a boolean.");
        }

        return property.GetBoolean();
    }

    private static bool TryGetProperty(JsonElement arguments, IEnumerable<string> names, out JsonElement value)
    {
        foreach (var name in names)
        {
            if (arguments.TryGetProperty(name, out value))
            {
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool ContainsLineBreak(string value) => value.Contains('\r') || value.Contains('\n');

    private static QuickCommand CloneQuickCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };
}

public sealed record McpToolResult(object Value, bool IsError)
{
    public static McpToolResult Success(object value) => new(value, false);

    public static McpToolResult Error(string message) => new(new { error = message }, true);
}

internal sealed class ToolInputException(string message) : Exception(message);
