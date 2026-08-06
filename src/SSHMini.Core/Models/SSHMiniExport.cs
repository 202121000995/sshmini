using System.Text.Json.Serialization;

namespace SSHMini.Core.Models;

/// <summary>Versioned, portable representation of SSHMini configuration data.</summary>
public sealed class SSHMiniExport
{
    public const string FormatName = "SSHMiniExport";
    public const int CurrentVersion = 1;

    [JsonRequired]
    public string Format { get; set; } = FormatName;

    [JsonRequired]
    public int Version { get; set; } = CurrentVersion;

    [JsonRequired]
    public DateTimeOffset ExportedAt { get; set; }

    [JsonRequired]
    public List<SSHMiniExportServer> Servers { get; set; } = [];

    public List<SSHMiniExportGroup> Groups { get; set; } = [];

    [JsonRequired]
    public List<SSHMiniExportCommand> Commands { get; set; } = [];

    [JsonRequired]
    public SSHMiniExportSettings Settings { get; set; } = new();
}

public sealed class SSHMiniExportGroup
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}

/// <summary>Contains portable server fields only. Secure credential references are intentionally excluded.</summary>
public sealed class SSHMiniExportServer
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 22;

    public string Username { get; set; } = string.Empty;

    public AuthType AuthType { get; set; }

    public string? PrivateKeyPath { get; set; }

    public string? Group { get; set; }

    public string? Remarks { get; set; }

    public DateTimeOffset? LastConnectedAt { get; set; }
}

public sealed class SSHMiniExportCommand
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Command { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}

/// <summary>Explicit allow-list of settings that are safe to transfer between machines.</summary>
public sealed class SSHMiniExportSettings
{
    public ApplicationTheme Theme { get; set; }

    public string? TerminalFont { get; set; }

    public double TerminalFontSize { get; set; }

    public double TerminalLineHeight { get; set; }

    public int ScrollbackLines { get; set; }

    public CursorStyle CursorStyle { get; set; }

    public bool CursorBlink { get; set; }

    public bool ConfirmMultilinePaste { get; set; }

    public int ServerAliveIntervalSeconds { get; set; }

    public int ServerAliveCountMax { get; set; }

    public bool ShowRecentServersOnStartup { get; set; }

    public bool ConnectOnDoubleClick { get; set; }

    public bool CloseWindowExits { get; set; }

    public bool ExecuteQuickCommandsImmediately { get; set; }
}
