using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SSHMini.App.ViewModels;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Platform.MacOS;
using SSHMini.Platform.Windows;

namespace SSHMini.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var directoryService = new ConfigurationDirectoryService(CreatePlatformDirectories());
            directoryService.EnsureExists();

            var configurationStore = new JsonConfigurationStore(directoryService.ConfigurationDirectory);
            var serverRepository = new ServerProfileRepository(configurationStore);
            var groupRepository = new ServerGroupRepository(configurationStore);
            var privateKeyRepository = new PrivateKeyRepository(configurationStore);
            var proxyRepository = new ProxyDefinitionRepository(configurationStore);
            var syncRemoteRepository = new SyncRemoteRepository(configurationStore);
            var quickCommandRepository = new QuickCommandRepository(configurationStore);
            var settingsRepository = new AppSettingsRepository(configurationStore);
            desktop.MainWindow = new MainWindow(
                new MainWindowViewModel(
                    serverRepository,
                    groupRepository,
                    privateKeyRepository,
                    proxyRepository,
                    syncRemoteRepository,
                    quickCommandRepository,
                    settingsRepository,
                    new ConfigurationImportExportService(
                        serverRepository,
                        groupRepository,
                        quickCommandRepository,
                        settingsRepository,
                        configurationStore)),
                CreatePseudoTerminalFactory(),
                CreateSystemSshLocator(),
                new PrivateKeyMaterialStore(directoryService.ConfigurationDirectory),
                new SyncCredentialVault(directoryService.ConfigurationDirectory));

            if (desktop is IActivatableLifetime activatableLifetime)
            {
                activatableLifetime.Activated += (_, eventArgs) =>
                {
                    if (eventArgs.Kind != ActivationKind.Reopen || desktop.MainWindow is not Window mainWindow || mainWindow.IsVisible)
                    {
                        return;
                    }

                    mainWindow.Show();
                    mainWindow.WindowState = WindowState.Normal;
                    mainWindow.Activate();
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static IPlatformDirectories CreatePlatformDirectories()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsPlatformDirectories(AppContext.BaseDirectory);
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacOSPlatformDirectories();
        }

        throw new PlatformNotSupportedException("SSHMini V1 supports Windows and macOS only.");
    }

    private static IPseudoTerminalFactory? CreatePseudoTerminalFactory() =>
        OperatingSystem.IsMacOS() ? new MacOSPseudoTerminalFactory() : null;

    private static ISystemSshLocator? CreateSystemSshLocator() =>
        OperatingSystem.IsMacOS() ? new MacOSSystemSshLocator() : null;

}
