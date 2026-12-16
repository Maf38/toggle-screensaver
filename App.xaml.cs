using System.Threading;
using System.Windows;
using System.Windows.Shell;
using Velopack;

namespace ToggleScreensaver;

public partial class App : Application
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Doit s'exécuter avant tout le reste : gère les hooks d'installation, de mise à jour
        // et de désinstallation (l'entrée de démarrage Windows est retirée à la désinstallation).
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => StartupRegistration.Apply(false))
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private static readonly string MutexName = @"Local\ToggleScreensaver.SingleInstance" + AppEnvironment.Suffix;
    private static readonly string ShowEventName = @"Local\ToggleScreensaver.Show" + AppEnvironment.Suffix;
    private static readonly string ScreenOffEventName = @"Local\ToggleScreensaver.ScreenOff" + AppEnvironment.Suffix;

    /// <summary>Argument de ligne de commande : éteindre les écrans (utilisé par la jump list).</summary>
    public const string ScreenOffArg = "--screen-off";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _screenOffEvent;
    private TrayService? _tray;
    private HotkeyManager? _hotkey;
    private HotkeyManager? _screenOffHotkey;
    private SleepScheduler? _scheduler;
    private ScreenOffScheduler? _screenOffScheduler;
    private SleepAssist? _sleepAssist;
    private MainWindow? _window;

    public AppSettings Settings { get; private set; } = new();
    public SleepController Sleep { get; } = new();
    public ScreenController Screens { get; } = new();
    public UpdateService Updates { get; } = new();

    /// <summary>Le raccourci demandé est déjà utilisé par une autre application.</summary>
    public bool HotkeyFailed { get; private set; }

    /// <summary>Idem pour le raccourci d'extinction des écrans.</summary>
    public bool ScreenOffHotkeyFailed { get; private set; }

    public bool IsQuitting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Instance unique : le raccourci global et l'icône de notification ne se partagent pas.
        _mutex = new Mutex(true, MutexName, out var createdNew);
        var screenOffRequested = e.Args.Contains(ScreenOffArg);
        if (!createdNew)
        {
            // Relance (raccourci, jump list de la barre des tâches) : on transmet la demande à l'instance en cours.
            try { EventWaitHandle.OpenExisting(screenOffRequested ? ScreenOffEventName : ShowEventName).Set(); }
            catch (Exception) { /* l'instance en cours est en train de se fermer : rien à transmettre */ }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _screenOffEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ScreenOffEventName);
        ListenFor(_showEvent, ShowMainWindow);
        ListenFor(_screenOffEvent, () => _ = Screens.TurnOffAfterDelayAsync(Settings));

        Settings = AppSettings.Load();
        _scheduler = new SleepScheduler(Settings, Sleep);
        _screenOffScheduler = new ScreenOffScheduler(Settings, Screens);
        _sleepAssist = new SleepAssist(Settings, Screens, Sleep);
        _tray = new TrayService(this);
        _hotkey = new HotkeyManager();
        _hotkey.Pressed += Sleep.Toggle;
        _screenOffHotkey = new HotkeyManager();
        // Même chemin que le bouton : on attend que les touches soient relâchées avant d'éteindre.
        _screenOffHotkey.Pressed += async () => await Screens.TurnOffAfterDelayAsync(Settings);
        _window = new MainWindow();
        MainWindow = _window;

        ApplySettings(); // évalue aussi la plage horaire → état initial de la veille
        _scheduler.Start();
        _screenOffScheduler.Start();
        _sleepAssist.Start();
        Updates.Start();

        BuildJumpList();

        // Lancé pour éteindre les écrans (appli pas encore ouverte) : elle démarre discrètement, comme au logon.
        if (screenOffRequested) _ = Screens.TurnOffAfterDelayAsync(Settings);

        var quietLaunch = screenOffRequested || e.Args.Contains(StartupRegistration.StartupArg);
        if (quietLaunch && Settings.ShowInTray) return; // démarre caché dans la zone de notification

        if (quietLaunch) _window.WindowState = WindowState.Minimized;
        _window.Show();
    }

    /// <summary>Appelle <paramref name="action"/> sur le thread UI à chaque signal de <paramref name="handle"/>.</summary>
    private void ListenFor(EventWaitHandle handle, Action action) =>
        new Thread(() =>
        {
            while (handle.WaitOne())
                Dispatcher.BeginInvoke(action);
        }) { IsBackground = true }.Start();

    /// <summary>Menu du clic droit sur le bouton de la barre des tâches : tâche « Éteindre les écrans ».</summary>
    private void BuildJumpList()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;

        var jumpList = new JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
        jumpList.JumpItems.Add(new JumpTask
        {
            Title = "Éteindre les écrans",
            Description = "Éteint les écrans sans mettre le PC en veille",
            ApplicationPath = exe,
            Arguments = ScreenOffArg,
            IconResourcePath = exe,
            IconResourceIndex = 0,
        });
        JumpList.SetJumpList(this, jumpList);
    }

    /// <summary>Répercute les réglages courants sur le système (à appeler après chaque modification).</summary>
    public void ApplySettings()
    {
        if (_tray is null || _hotkey is null || _screenOffHotkey is null || _scheduler is null || _window is null) return;

        _tray.Visible = Settings.ShowInTray;
        if (_window.ShowInTaskbar == Settings.ShowInTray)
            _window.ShowInTaskbar = !Settings.ShowInTray;

        StartupRegistration.Apply(Settings.StartWithWindows);

        // En dev, les raccourcis restent à l'appli installée (sinon conflit permanent) : voir AppEnvironment.
        if (Settings.HotkeyEnabled && AppEnvironment.HotkeysEnabled)
            HotkeyFailed = !_hotkey.Register(Settings.HotkeyModifiers, Settings.HotkeyKey);
        else
        {
            _hotkey.Unregister();
            HotkeyFailed = false;
        }

        if (Settings.ScreenOffHotkeyEnabled && AppEnvironment.HotkeysEnabled)
            ScreenOffHotkeyFailed = !_screenOffHotkey.Register(Settings.ScreenOffHotkeyModifiers, Settings.ScreenOffHotkeyKey);
        else
        {
            _screenOffHotkey.Unregister();
            ScreenOffHotkeyFailed = false;
        }

        _scheduler.Evaluate();
    }

    public void ShowMainWindow()
    {
        if (_window is null) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Quit()
    {
        if (IsQuitting) return;
        IsQuitting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Sleep.Release(); // toujours rétablir l'état normal à la fermeture
        Screens.Release(); // et rallumer les écrans éteints individuellement
        _hotkey?.Dispose();
        _screenOffHotkey?.Dispose();
        _tray?.Dispose();
        _mutex?.Dispose();
        Updates.ApplyOnExit();
        base.OnExit(e);
    }
}
