using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class AppSettingsRepositoryTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsAllV1Settings()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new AppSettingsRepository(new JsonConfigurationStore(directory));
            var expected = new AppSettings
            {
                Theme = ApplicationTheme.Dark,
                TerminalThemePreset = "Dracula",
                TerminalFont = "JetBrains Mono",
                TerminalFontSize = 16,
                TerminalLineHeight = 1.4,
                ScrollbackLines = 20000,
                CursorStyle = CursorStyle.Underline,
                CursorBlink = false,
                ConfirmMultilinePaste = false,
                ServerAliveIntervalSeconds = 90,
                ServerAliveCountMax = 5,
                ShowRecentServersOnStartup = false,
                ConnectOnDoubleClick = false,
                CloseWindowExits = false,
                ExecuteQuickCommandsImmediately = true
            };

            await repository.SaveAsync(expected, CancellationToken.None);
            var result = await repository.LoadAsync(CancellationToken.None);

            var actual = result.Value;
            Assert.Equal(expected.Theme, actual.Theme);
            Assert.Equal(expected.TerminalThemePreset, actual.TerminalThemePreset);
            Assert.Equal(expected.TerminalFont, actual.TerminalFont);
            Assert.Equal(expected.TerminalFontSize, actual.TerminalFontSize);
            Assert.Equal(expected.TerminalLineHeight, actual.TerminalLineHeight);
            Assert.Equal(expected.ScrollbackLines, actual.ScrollbackLines);
            Assert.Equal(expected.CursorStyle, actual.CursorStyle);
            Assert.Equal(expected.CursorBlink, actual.CursorBlink);
            Assert.Equal(expected.ConfirmMultilinePaste, actual.ConfirmMultilinePaste);
            Assert.Equal(expected.ServerAliveIntervalSeconds, actual.ServerAliveIntervalSeconds);
            Assert.Equal(expected.ServerAliveCountMax, actual.ServerAliveCountMax);
            Assert.Equal(expected.ShowRecentServersOnStartup, actual.ShowRecentServersOnStartup);
            Assert.Equal(expected.ConnectOnDoubleClick, actual.ConnectOnDoubleClick);
            Assert.Equal(expected.CloseWindowExits, actual.CloseWindowExits);
            Assert.Equal(expected.ExecuteQuickCommandsImmediately, actual.ExecuteQuickCommandsImmediately);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
