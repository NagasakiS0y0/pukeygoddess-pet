using FxePet.Core;
using FxePet.Native;
using FxePet.UI;
using System.Windows;

namespace FxePet;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private AppSettings? _settings;
    private AudioActivityDetector? _audioDetector;
    private BeatSyncEngine? _beatSyncEngine;
    private ClipLibrary? _clipLibrary;
    private PetController? _controller;
    private PetWindow? _petWindow;
    private TrayManager? _trayManager;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\pukeygoddess_pet_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "pukeygoddess-pet 已经在运行了，可以在右下角系统托盘图标里找到她哦~",
                "pukeygoddess-pet",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();
        var scanner = new DesktopWindowScanner();
        _audioDetector = new AudioActivityDetector();
        _beatSyncEngine = new BeatSyncEngine();
        _clipLibrary = new ClipLibrary();
        _controller = new PetController(scanner, _audioDetector, _beatSyncEngine, _clipLibrary, _settings);
        _controller.StateChanged += () => Dispatcher.BeginInvoke(ApplyLiveSettings);

        _trayManager = new TrayManager(
            _settings,
            _controller,
            onSettingsChanged: ApplyLiveSettings,
            onOpenSettings: OpenSettingsWindow,
            onExit: RequestGracefulExit);

        _petWindow = new PetWindow(
            _controller,
            _clipLibrary,
            _settings,
            showContextMenu: (x, y) => _trayManager.ShowContextMenuAt(x, y));

        _petWindow.Show();
    }

    private void RequestGracefulExit()
    {
        _settingsWindow?.Close();

        if (_controller != null)
        {
            _controller.RequestShutdown(() => Dispatcher.BeginInvoke(() => Shutdown()));
        }
        else
        {
            Shutdown();
        }
    }

    private void ApplyLiveSettings()
    {
        _petWindow?.ApplyWindowStyles();
        _trayManager?.SyncMenuStates();
        _settingsWindow?.SyncControlsFromSettings();
    }

    private void OpenSettingsWindow()
    {
        if (_settings == null || _controller == null) return;

        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.SyncControlsFromSettings();
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            () => _controller.LatestBeatSnapshot,
            ApplyLiveSettings,
            () => _controller.ScheduleNextThirsty());
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _settingsWindow?.Close();
        _petWindow?.Close();
        _trayManager?.Dispose();
        _beatSyncEngine?.Dispose();
        _audioDetector?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
