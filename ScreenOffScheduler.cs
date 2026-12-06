using System.Windows.Threading;

namespace ToggleScreensaver;

/// <summary>
/// Éteint les écrans une fois par jour à l'heure choisie. Se déclenche au franchissement de
/// l'heure uniquement : lancer l'application après l'heure, ou reprendre après une mise en veille
/// du PC, n'éteint pas les écrans rétroactivement.
/// </summary>
public sealed class ScreenOffScheduler
{
    private readonly AppSettings _settings;
    private readonly ScreenController _screens;
    private readonly DispatcherTimer _timer;
    private DateTime _lastTick = DateTime.Now;

    public ScreenOffScheduler(AppSettings settings, ScreenController screens)
    {
        _settings = settings;
        _screens = screens;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += (_, _) => Evaluate();
    }

    public void Start()
    {
        _lastTick = DateTime.Now;
        _timer.Start();
    }

    private void Evaluate()
    {
        var now = DateTime.Now;
        var previous = _lastTick;
        _lastTick = now;

        // Écart anormal entre deux ticks (reprise de veille, changement d'heure) : on repart de zéro.
        if (!_settings.ScreenOffEnabled || now - previous > TimeSpan.FromMinutes(1)) return;

        var time = _settings.ScreenOffTime.ToTimeSpan();
        var crossed = new[] { previous.Date + time, now.Date + time }.Any(t => t > previous && t <= now);
        if (crossed) _ = _screens.TurnOffWithCountdownAsync(_settings); // compte à rebours annulable si activé
    }
}
