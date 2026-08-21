namespace SSHMini.Core.Models;

public sealed class AppSettings
{
    public ApplicationTheme Theme { get; set; } = ApplicationTheme.System;

    public string TerminalThemePreset { get; set; } = "One Dark";

    public string? TerminalFont { get; set; }

    public double TerminalFontSize { get; set; } = 14;

    public double TerminalLineHeight { get; set; } = 1.1;

    public int ScrollbackLines { get; set; } = 5000;

    public CursorStyle CursorStyle { get; set; } = CursorStyle.Block;

    public bool CursorBlink { get; set; } = true;

    public bool ConfirmMultilinePaste { get; set; } = true;

    public int ServerAliveIntervalSeconds { get; set; } = 30;

    public int ServerAliveCountMax { get; set; } = 3;

    public bool ShowRecentServersOnStartup { get; set; } = true;

    public bool ConnectOnDoubleClick { get; set; } = true;

    public bool CloseWindowExits { get; set; } = true;

    public bool ExecuteQuickCommandsImmediately { get; set; }
}

public enum ApplicationTheme
{
    System,
    Light,
    Dark
}

public enum CursorStyle
{
    Block,
    Beam,
    Underline
}
