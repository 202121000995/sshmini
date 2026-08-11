using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using SSHMini.App.ViewModels;
using SSHMini.Core.Services;
using SSHMini.Platform.Abstractions;
using SSHMini.Platform.MacOS;
using SSHMini.Platform.Windows;

namespace SSHMini.App;

public partial class App : Application
{
    private TrayIcon? _trayIcon;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            Environment.SetEnvironmentVariable("SSHMINI_PROXY_HELPER", Environment.ProcessPath);
        }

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
            var mainWindow = new MainWindow(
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
            desktop.MainWindow = mainWindow;
            ConfigureTrayIcon(desktop, mainWindow);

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
        OperatingSystem.IsWindows() ? new WindowsPseudoTerminalFactory()
        : OperatingSystem.IsMacOS() ? new MacOSPseudoTerminalFactory()
        : null;

    private static ISystemSshLocator? CreateSystemSshLocator() =>
        OperatingSystem.IsWindows() ? new WindowsSystemSshLocator()
        : OperatingSystem.IsMacOS() ? new MacOSSystemSshLocator()
        : null;

    private void ConfigureTrayIcon(IClassicDesktopStyleApplicationLifetime desktop, Window mainWindow)
    {
        mainWindow.Icon = LoadApplicationIcon();

        var showItem = new NativeMenuItem("显示 SSHMini");
        showItem.Click += (_, _) => RestoreMainWindow(mainWindow);
        var exitItem = new NativeMenuItem("退出");
        exitItem.Click += (_, _) =>
        {
            _trayIcon?.Dispose();
            desktop.Shutdown();
        };

        _trayIcon = new TrayIcon
        {
            Icon = LoadApplicationIcon(),
            ToolTipText = "SSHMini",
            Menu = new NativeMenu
            {
                Items =
                {
                    showItem,
                    new NativeMenuItemSeparator(),
                    exitItem
                }
            }
        };
        _trayIcon.Clicked += (_, _) => RestoreMainWindow(mainWindow);
        TrayIcon.SetIcons(this, new TrayIcons { _trayIcon });
        mainWindow.Closed += (_, _) => _trayIcon?.Dispose();
    }

    private static WindowIcon LoadApplicationIcon()
    {
        using var iconStream = AssetLoader.Open(new Uri("avares://SSHMini.App/Assets/SSHMini.png"));
        return new WindowIcon(iconStream);
    }

    private static void RestoreMainWindow(Window mainWindow)
    {
        if (!mainWindow.IsVisible)
        {
            mainWindow.Show();
        }

        mainWindow.WindowState = WindowState.Normal;
        mainWindow.Activate();
    }

}
