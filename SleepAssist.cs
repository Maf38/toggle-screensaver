using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace ToggleScreensaver;

/// <summary>
/// Contournement d'un défaut observé : quand les écrans ont été éteints par l'application (SC_MONITORPOWER), Windows ne
/// met parfois plus le PC en veille de lui-même, alors qu'aucune demande de non-veille n'est active (7 nuits sur 7 sans veille
/// dans ce cas ; la veille revenait après un redémarrage ou une action de l'utilisateur).
/// <para>
/// Ici, on fait ce que Windows aurait dû faire : si la veille est autorisée, que les écrans sont éteints par nos soins sans
/// que personne n'y ait touché, et que le PC est resté inactif plus longtemps que son délai de veille (+ <see cref="Margin"/>),
/// on déclenche la veille. Sauf flux audio actif, que Windows compte aussi comme une demande de non-veille.
/// </para>
/// <para>
/// Limite connue : les autres demandes de non-veille (téléchargement, analyse de disque…) ne sont pas visibles sans droits
/// d'administrateur ; elles sont ignorées. L'option est désactivable dans les paramètres.
/// </para>
/// </summary>
public sealed class SleepAssist
{
    /// <summary>Marge au-delà du délai de veille de Windows : on lui laisse sa chance de dormir seul d'abord.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    private readonly AppSettings _settings;
    private readonly ScreenController _screens;
    private readonly SleepController _sleep;
    private readonly DispatcherTimer _timer;
    private DateTime _lastTick = DateTime.Now;
    private DateTime? _allowedSince;
    private bool _audioSkipLogged;

    public SleepAssist(AppSettings settings, ScreenController screens, SleepController sleep)
    {
        _settings = settings;
        _screens = screens;
        _sleep = sleep;
        _timer = new DispatcherTimer { Interval = Interval };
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
        var gap = now - _lastTick;
        _lastTick = now;
        if (gap > Interval * 3) _allowedSince = null; // reprise de veille ou changement d'heure : on repart de zéro

        if (_sleep.IsBlocked)
        {
            _allowedSince = null;
            return;
        }
        _allowedSince ??= now;

        if (!_settings.ForceSleepAfterScreenOff || !_screens.ForcedOffActive)
        {
            _audioSkipLogged = false;
            return;
        }

        var timeout = SleepTimeout();
        if (timeout <= TimeSpan.Zero) return; // veille réglée sur « jamais » dans Windows : rien à contourner

        // Windows compte depuis la dernière saisie ou depuis la levée du blocage, selon la plus récente.
        var lastInput = now - IdleTime();
        var reference = lastInput > _allowedSince.Value ? lastInput : _allowedSince.Value;
        if (now - reference < timeout + Margin) return;

        var audio = AudioActivity.ActiveStreams();
        if (audio.Count > 0)
        {
            if (!_audioSkipLogged)
                Log($"Veille non forcée : flux audio actif ({string.Join(", ", audio)}).");
            _audioSkipLogged = true;
            return;
        }

        Log($"Veille forcée : écrans éteints par l'application, PC inactif depuis {(now - reference).TotalMinutes:N0} min (délai de veille Windows : {timeout.TotalMinutes:N0} min).");
        _screens.ClearForcedOff();
        _audioSkipLogged = false;
        // SetSuspendState ne rend la main qu'à la reprise : hors du thread d'interface.
        _ = Task.Run(() => SetSuspendState(false, false, false));
    }

    private static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    /// <summary>Délai de veille de Windows (secteur ou batterie selon la source actuelle) ; zéro = jamais.</summary>
    private static TimeSpan SleepTimeout()
    {
        var scheme = IntPtr.Zero;
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0 || scheme == IntPtr.Zero) return TimeSpan.Zero;
            var schemeGuid = Marshal.PtrToStructure<Guid>(scheme);
            var subgroup = new Guid("238C9FA8-0AAD-41ED-83F4-97BE242C8F20"); // GUID_SLEEP_SUBGROUP
            var setting = new Guid("29F6C1DB-86DA-48C5-9FDB-F2B67B1F44DA"); // GUID_STANDBY_TIMEOUT

            var onBattery = GetSystemPowerStatus(out var status) && status.ACLineStatus == 0;
            var rc = onBattery
                ? PowerReadDCValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out var seconds)
                : PowerReadACValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out seconds);
            return rc == 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        }
        finally
        {
            if (scheme != IntPtr.Zero) LocalFree(scheme);
        }
    }

    private static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ToggleScreensaver" + AppEnvironment.Suffix, "sleep-assist.log");

    /// <summary>Trace des décisions (une ligne par événement) : permet de savoir pourquoi le PC a dormi, ou non.</summary>
    private static void Log(string message)
    {
        try
        {
            var path = LogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 200_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Journal impossible (droits, disque) : sans conséquence sur le fonctionnement.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRoot, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
}
