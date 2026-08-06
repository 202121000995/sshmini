using SSHMini.Core.Models;

namespace SSHMini.App.ViewModels;

public sealed class SettingsWindowViewModel
{
    public SettingsWindowViewModel(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = CloneSettings(settings);
    }

    public AppSettings Settings { get; }

    public IReadOnlyList<SettingsOption<ApplicationTheme>> Themes { get; } =
    [
        new(ApplicationTheme.System, "跟随系统"),
        new(ApplicationTheme.Light, "浅色"),
        new(ApplicationTheme.Dark, "深色")
    ];

    public IReadOnlyList<SettingsOption<int>> ScrollbackOptions { get; } =
    [
        new(1000, "1,000 行"),
        new(5000, "5,000 行"),
        new(20000, "20,000 行")
    ];

    public IReadOnlyList<SettingsOption<CursorStyle>> CursorStyles { get; } =
    [
        new(CursorStyle.Block, "方块"),
        new(CursorStyle.Beam, "竖线"),
        new(CursorStyle.Underline, "下划线")
    ];

    public string? Validate()
    {
        if (!Enum.IsDefined(Settings.Theme) || !Enum.IsDefined(Settings.CursorStyle))
        {
            return "请选择有效的外观和光标样式。";
        }

        if (!double.IsFinite(Settings.TerminalFontSize) || Settings.TerminalFontSize is < 8 or > 32)
        {
            return "终端字号必须在 8 到 32 之间。";
        }

        if (!double.IsFinite(Settings.TerminalLineHeight) || Settings.TerminalLineHeight is < 0.9 or > 2)
        {
            return "终端行高必须在 0.9 到 2 之间。";
        }

        if (!ScrollbackOptions.Any(option => option.Value == Settings.ScrollbackLines))
        {
            return "请选择有效的回滚行数。";
        }

        if (Settings.ServerAliveIntervalSeconds is < 1 or > 3600)
        {
            return "保活间隔必须在 1 到 3600 秒之间。";
        }

        if (Settings.ServerAliveCountMax is < 1 or > 100)
        {
            return "保活失败次数必须在 1 到 100 之间。";
        }

        Settings.TerminalFont = string.IsNullOrWhiteSpace(Settings.TerminalFont) ? null : Settings.TerminalFont.Trim();
        return null;
    }

    public AppSettings BuildResult() => CloneSettings(Settings);

    private static AppSettings CloneSettings(AppSettings settings) => new()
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
}

public sealed record SettingsOption<T>(T Value, string DisplayName);
