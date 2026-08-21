using Avalonia.Media;

namespace SSHMini.App.Models;

public sealed record TerminalThemePreset(
    string Name,
    Color BackgroundColor,
    Color ForegroundColor,
    Color HeaderBgColor,
    Color CommandBarBgColor,
    Color BorderColor,
    Color PrimaryTextColor,
    Color MutedTextColor,
    Color OnlineTextColor,
    Color CommandBgColor,
    Color CommandBorderColor,
    Color CommandTextColor)
{
    public static readonly IReadOnlyList<TerminalThemePreset> AllPresets =
    [
        new(
            "One Dark",
            Color.Parse("#1E222B"),
            Color.Parse("#ABB2BF"),
            Color.Parse("#181B22"),
            Color.Parse("#14171D"),
            Color.Parse("#2C313C"),
            Color.Parse("#ECEFF4"),
            Color.Parse("#828997"),
            Color.Parse("#98C379"),
            Color.Parse("#282C34"),
            Color.Parse("#3E4451"),
            Color.Parse("#DCDFE4")
        ),
        new(
            "Dracula",
            Color.Parse("#282A36"),
            Color.Parse("#F8F8F2"),
            Color.Parse("#21222C"),
            Color.Parse("#191A21"),
            Color.Parse("#44475A"),
            Color.Parse("#F8F8F2"),
            Color.Parse("#6272A4"),
            Color.Parse("#50FA7B"),
            Color.Parse("#343746"),
            Color.Parse("#6272A4"),
            Color.Parse("#F8F8F2")
        ),
        new(
            "Nord",
            Color.Parse("#2E3440"),
            Color.Parse("#D8DEE9"),
            Color.Parse("#272C36"),
            Color.Parse("#20242D"),
            Color.Parse("#3B4252"),
            Color.Parse("#ECEFF4"),
            Color.Parse("#7E8E9E"),
            Color.Parse("#A3BE8C"),
            Color.Parse("#3B4252"),
            Color.Parse("#4C566A"),
            Color.Parse("#ECEFF4")
        ),
        new(
            "Tokyo Night",
            Color.Parse("#1A1B26"),
            Color.Parse("#C0CAF5"),
            Color.Parse("#16161E"),
            Color.Parse("#13141B"),
            Color.Parse("#292E42"),
            Color.Parse("#C0CAF5"),
            Color.Parse("#7AA2F7"),
            Color.Parse("#9ECE6A"),
            Color.Parse("#24283B"),
            Color.Parse("#414868"),
            Color.Parse("#A9B1D6")
        ),
        new(
            "Monokai",
            Color.Parse("#272822"),
            Color.Parse("#F8F8F2"),
            Color.Parse("#1E1F1C"),
            Color.Parse("#171815"),
            Color.Parse("#3E3D32"),
            Color.Parse("#F8F8F2"),
            Color.Parse("#75715E"),
            Color.Parse("#A6E22E"),
            Color.Parse("#3E3D32"),
            Color.Parse("#49483E"),
            Color.Parse("#F8F8F2")
        ),
        new(
            "GitHub Dark",
            Color.Parse("#0D1117"),
            Color.Parse("#C9D1D9"),
            Color.Parse("#161B22"),
            Color.Parse("#090D13"),
            Color.Parse("#30363D"),
            Color.Parse("#F0F6FC"),
            Color.Parse("#8B949E"),
            Color.Parse("#3FB950"),
            Color.Parse("#21262D"),
            Color.Parse("#30363D"),
            Color.Parse("#C9D1D9")
        ),
        new(
            "Clean Light",
            Color.Parse("#FFFFFF"),
            Color.Parse("#24292E"),
            Color.Parse("#F6F8FA"),
            Color.Parse("#F1F3F5"),
            Color.Parse("#D0D7DE"),
            Color.Parse("#24292E"),
            Color.Parse("#57606A"),
            Color.Parse("#1A7F37"),
            Color.Parse("#FFFFFF"),
            Color.Parse("#D0D7DE"),
            Color.Parse("#24292E")
        )
    ];

    public static TerminalThemePreset Default => AllPresets[0];
}
