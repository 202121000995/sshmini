using System.Text.Json;
using System.Text.Json.Serialization;
using SSHMini.Core.Models;
using SSHMini.Core.Validation;

namespace SSHMini.Core.Services;

/// <summary>Exports portable configuration data and imports it through the configuration repositories.</summary>
public sealed class ConfigurationImportExportService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ServerProfileRepository _serverRepository;
    private readonly ServerGroupRepository _groupRepository;
    private readonly QuickCommandRepository _commandRepository;
    private readonly AppSettingsRepository _settingsRepository;
    private readonly JsonConfigurationStore _configurationStore;

    public ConfigurationImportExportService(
        ServerProfileRepository serverRepository,
        ServerGroupRepository groupRepository,
        QuickCommandRepository commandRepository,
        AppSettingsRepository settingsRepository,
        JsonConfigurationStore configurationStore)
    {
        _serverRepository = serverRepository ?? throw new ArgumentNullException(nameof(serverRepository));
        _groupRepository = groupRepository ?? throw new ArgumentNullException(nameof(groupRepository));
        _commandRepository = commandRepository ?? throw new ArgumentNullException(nameof(commandRepository));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _configurationStore = configurationStore ?? throw new ArgumentNullException(nameof(configurationStore));
    }

    public async Task ExportAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var export = await CreateExportAsync(cancellationToken).ConfigureAwait(false);
        await _configurationStore.SaveToPathAsync(path, export, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SSHMiniExport> CreateExportAsync(CancellationToken cancellationToken)
    {
        var serverResult = await _serverRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var groupResult = await _groupRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var commandResult = await _commandRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var settingsResult = await _settingsRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var groups = MergeGroups(groupResult.Value, serverResult.Value);

        return new SSHMiniExport
        {
            ExportedAt = DateTimeOffset.UtcNow,
            Servers = serverResult.Value.Select(ToExportServer).ToList(),
            Groups = groups.Select(ToExportGroup).ToList(),
            Commands = commandResult.Value.Select(ToExportCommand).ToList(),
            Settings = ToExportSettings(settingsResult.Value)
        };
    }

    public async Task<SSHMiniExport> ReadImportAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var export = await JsonSerializer.DeserializeAsync<SSHMiniExport>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
            ValidateExport(export);
            return export!;
        }
        catch (JsonException exception)
        {
            throw new ConfigurationImportException("导入文件不是有效的 SSHMini JSON 配置。", exception);
        }
    }

    public async Task<ConfigurationImportPreview> PreviewImportAsync(
        SSHMiniExport export,
        CancellationToken cancellationToken)
    {
        ValidateExport(export);
        var existing = await _serverRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        return BuildImportPlan(export, existing.Value).Preview;
    }

    public async Task<ConfigurationImportResult> ImportAsync(
        SSHMiniExport export,
        ImportDuplicateResolution duplicateResolution,
        CancellationToken cancellationToken)
    {
        ValidateExport(export);

        var serverResult = await _serverRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var groupResult = await _groupRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var commandResult = await _commandRepository.LoadAsync(cancellationToken).ConfigureAwait(false);
        var plan = BuildImportPlan(export, serverResult.Value);
        var result = plan.Apply(duplicateResolution);
        var nextCommands = commandResult.Value.Select(CloneCommand).ToList();
        var nextGroups = MergeGroups(groupResult.Value, result.Profiles, export.Groups);

        foreach (var command in export.Commands)
        {
            nextCommands.Add(new QuickCommand
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = command.Name.Trim(),
                Command = command.Command.Trim(),
                SortOrder = command.SortOrder
            });
        }

        await _configurationStore.SaveManyAsync(
        [
            new ConfigurationFileWrite("servers.json", result.Profiles),
            new ConfigurationFileWrite("groups.json", nextGroups),
            new ConfigurationFileWrite("commands.json", nextCommands),
            new ConfigurationFileWrite("settings.json", ToAppSettings(export.Settings))
        ],
        cancellationToken).ConfigureAwait(false);

        return new ConfigurationImportResult(
            result.AddedServerCount,
            result.OverwrittenServerCount,
            result.SkippedServerCount,
            export.Commands.Count);
    }

    private static ImportPlan BuildImportPlan(SSHMiniExport export, IEnumerable<ServerProfile> existingProfiles)
    {
        var profiles = existingProfiles.Select(static profile => profile.Clone()).ToList();
        var sourceServers = export.Servers.Select(ToServerProfile).ToList();
        var sourceIds = sourceServers.Select(static profile => profile.Id).ToHashSet(StringComparer.Ordinal);
        if (sourceIds.Count != sourceServers.Count)
        {
            throw new ConfigurationImportException("导入文件包含重复的服务器标识。");
        }

        var entries = new List<ImportPlanEntry>();
        foreach (var source in sourceServers)
        {
            var duplicate = profiles.FirstOrDefault(existing => ServerProfileDuplicateDetector.IsDuplicate(existing, source));
            if (duplicate is null)
            {
                var added = source.Clone();
                added.Id = Guid.NewGuid().ToString("N");
                profiles.Add(added);
                entries.Add(new ImportPlanEntry(added, null));
                continue;
            }

            entries.Add(new ImportPlanEntry(source, duplicate));
        }

        return new ImportPlan(profiles, entries);
    }

    private static void ValidateExport(SSHMiniExport? export)
    {
        if (export is null)
        {
            throw new ConfigurationImportException("导入文件为空。");
        }

        if (!string.Equals(export.Format, SSHMiniExport.FormatName, StringComparison.Ordinal))
        {
            throw new ConfigurationImportException("此文件不是 SSHMini 导出文件。");
        }

        if (export.Version != SSHMiniExport.CurrentVersion)
        {
            throw new ConfigurationImportException($"不支持导入文件版本 {export.Version}。");
        }

        export.Groups ??= [];

        if (export.ExportedAt == default || export.Servers is null || export.Commands is null || export.Settings is null)
        {
            throw new ConfigurationImportException("导入文件缺少必要的数据。");
        }

        foreach (var group in export.Groups)
        {
            if (group is null || string.IsNullOrWhiteSpace(group.Name))
            {
                throw new ConfigurationImportException("导入文件包含无效的服务器分组。");
            }
        }

        if (!Enum.IsDefined(export.Settings.Theme)
            || !Enum.IsDefined(export.Settings.CursorStyle)
            || export.Settings.TerminalFontSize <= 0
            || export.Settings.TerminalLineHeight <= 0
            || export.Settings.ScrollbackLines < 0
            || export.Settings.ServerAliveIntervalSeconds < 0
            || export.Settings.ServerAliveCountMax < 0)
        {
            throw new ConfigurationImportException("导入文件包含无效的应用设置。");
        }

        foreach (var server in export.Servers)
        {
            if (server is null || string.IsNullOrWhiteSpace(server.Id))
            {
                throw new ConfigurationImportException("导入文件包含无效的服务器。");
            }

            if (!Enum.IsDefined(server.AuthType))
            {
                throw new ConfigurationImportException($"服务器“{server.Name}”使用了不支持的认证类型。");
            }

            var profile = ToServerProfile(server);
            var errors = ServerProfileValidator.Validate(profile)
                .Where(static issue => issue.Severity == ValidationSeverity.Error)
                .Select(static issue => issue.Message)
                .ToList();
            if (errors.Count > 0)
            {
                throw new ConfigurationImportException($"服务器“{server.Name}”无效：{string.Join(" ", errors)}");
            }
        }

        foreach (var command in export.Commands)
        {
            if (command is null
                || string.IsNullOrWhiteSpace(command.Id)
                || string.IsNullOrWhiteSpace(command.Name)
                || string.IsNullOrWhiteSpace(command.Command))
            {
                throw new ConfigurationImportException("导入文件包含无效的快捷命令。");
            }
        }
    }

    private static SSHMiniExportServer ToExportServer(ServerProfile profile) => new()
    {
        Id = profile.Id,
        Name = profile.Name,
        Host = profile.Host,
        Port = profile.Port,
        Username = profile.Username,
        AuthType = profile.AuthType,
        PrivateKeyPath = profile.PrivateKeyPath,
        Group = profile.Group,
        Remarks = profile.Remarks,
        LastConnectedAt = profile.LastConnectedAt
    };

    private static ServerProfile ToServerProfile(SSHMiniExportServer server)
    {
        var profile = new ServerProfile
        {
            Id = server.Id,
            Name = server.Name,
            Host = server.Host,
            Port = server.Port,
            Username = server.Username,
            AuthType = server.AuthType,
            PrivateKeyPath = server.PrivateKeyPath,
            Group = server.Group,
            Remarks = server.Remarks,
            LastConnectedAt = server.LastConnectedAt
        };
        ServerProfileValidator.Normalize(profile);
        return profile;
    }

    private static SSHMiniExportCommand ToExportCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };

    private static SSHMiniExportGroup ToExportGroup(ServerGroup group) => new()
    {
        Id = group.Id,
        Name = group.Name,
        SortOrder = group.SortOrder
    };

    private static List<ServerGroup> MergeGroups(
        IEnumerable<ServerGroup> existingGroups,
        IEnumerable<ServerProfile> profiles,
        IEnumerable<SSHMiniExportGroup>? importedGroups = null)
    {
        var groups = existingGroups.Select(static group => group.Clone()).ToList();
        var knownNames = groups.Select(static group => group.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (importedGroups is not null)
        {
            foreach (var imported in importedGroups.OrderBy(static group => group.SortOrder))
            {
                var name = imported.Name.Trim();
                if (string.IsNullOrEmpty(name) || !knownNames.Add(name))
                {
                    continue;
                }

                groups.Add(new ServerGroup
                {
                    Id = string.IsNullOrWhiteSpace(imported.Id) ? Guid.NewGuid().ToString("N") : imported.Id.Trim(),
                    Name = name,
                    SortOrder = groups.Count
                });
            }
        }

        foreach (var profileGroup in profiles.Select(static profile => profile.Group).Where(static group => !string.IsNullOrWhiteSpace(group)))
        {
            var name = profileGroup!.Trim();
            if (!knownNames.Add(name))
            {
                continue;
            }

            groups.Add(new ServerGroup
            {
                Name = name,
                SortOrder = groups.Count
            });
        }

        for (var index = 0; index < groups.Count; index++)
        {
            groups[index].SortOrder = index;
        }

        return groups;
    }

    private static QuickCommand CloneCommand(QuickCommand command) => new()
    {
        Id = command.Id,
        Name = command.Name,
        Command = command.Command,
        SortOrder = command.SortOrder
    };

    private static SSHMiniExportSettings ToExportSettings(AppSettings settings) => new()
    {
        Theme = settings.Theme,
        TerminalFont = settings.TerminalFont,
        TerminalFontSize = settings.TerminalFontSize,
        TerminalLineHeight = settings.TerminalLineHeight,
        ScrollbackLines = settings.ScrollbackLines,
        CursorStyle = settings.CursorStyle,
        CursorBlink = settings.CursorBlink,
        ConfirmMultilinePaste = settings.ConfirmMultilinePaste,
        ServerAliveIntervalSeconds = settings.ServerAliveIntervalSeconds,
        ServerAliveCountMax = settings.ServerAliveCountMax,
        ShowRecentServersOnStartup = settings.ShowRecentServersOnStartup,
        ConnectOnDoubleClick = settings.ConnectOnDoubleClick,
        CloseWindowExits = settings.CloseWindowExits,
        ExecuteQuickCommandsImmediately = settings.ExecuteQuickCommandsImmediately
    };

    private static AppSettings ToAppSettings(SSHMiniExportSettings settings) => new()
    {
        Theme = settings.Theme,
        TerminalFont = settings.TerminalFont,
        TerminalFontSize = settings.TerminalFontSize,
        TerminalLineHeight = settings.TerminalLineHeight,
        ScrollbackLines = settings.ScrollbackLines,
        CursorStyle = settings.CursorStyle,
        CursorBlink = settings.CursorBlink,
        ConfirmMultilinePaste = settings.ConfirmMultilinePaste,
        ServerAliveIntervalSeconds = settings.ServerAliveIntervalSeconds,
        ServerAliveCountMax = settings.ServerAliveCountMax,
        ShowRecentServersOnStartup = settings.ShowRecentServersOnStartup,
        ConnectOnDoubleClick = settings.ConnectOnDoubleClick,
        CloseWindowExits = settings.CloseWindowExits,
        ExecuteQuickCommandsImmediately = settings.ExecuteQuickCommandsImmediately
    };

    private sealed class ImportPlan
    {
        private readonly List<ServerProfile> _profiles;
        private readonly List<ImportPlanEntry> _entries;

        public ImportPlan(
            List<ServerProfile> profiles,
            List<ImportPlanEntry> entries)
        {
            _profiles = profiles;
            _entries = entries;
        }

        public ConfigurationImportPreview Preview => new(_entries.Count(static entry => entry.Existing is not null));

        public ImportApplyResult Apply(ImportDuplicateResolution resolution)
        {
            var added = 0;
            var overwritten = 0;
            var skipped = 0;
            foreach (var entry in _entries)
            {
                if (entry.Existing is null)
                {
                    added++;
                    continue;
                }

                switch (resolution)
                {
                    case ImportDuplicateResolution.Skip:
                        skipped++;
                        break;
                    case ImportDuplicateResolution.Overwrite:
                    {
                        var index = _profiles.FindIndex(profile => string.Equals(profile.Id, entry.Existing.Id, StringComparison.Ordinal));
                        var replacement = entry.Source.Clone();
                        replacement.Id = entry.Existing.Id;
                        replacement.Password = entry.Existing.Password;
                        _profiles[index] = replacement;
                        overwritten++;
                        break;
                    }
                    case ImportDuplicateResolution.KeepBoth:
                    {
                        var copy = entry.Source.Clone();
                        copy.Id = Guid.NewGuid().ToString("N");
                        _profiles.Add(copy);
                        added++;
                        break;
                    }
                    default:
                        throw new ArgumentOutOfRangeException(nameof(resolution), resolution, null);
                }
            }

            return new ImportApplyResult(_profiles, added, overwritten, skipped);
        }
    }

    private sealed record ImportPlanEntry(ServerProfile Source, ServerProfile? Existing);

    private sealed record ImportApplyResult(
        List<ServerProfile> Profiles,
        int AddedServerCount,
        int OverwrittenServerCount,
        int SkippedServerCount);
}
