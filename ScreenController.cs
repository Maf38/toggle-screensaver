using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace ToggleScreensaver;

/// <summary>Un écran branché, tel que Windows le décrit à l'instant de l'énumération.</summary>
public sealed record MonitorInfo(string Id, string Name, bool IsPrimary, int Left, int Top, int Width, int Height, IntPtr Handle)
{
    public string Label => $"{Name} — {Width}×{Height}{(IsPrimary ? " (principal)" : "")}";
}

/// <summary>
/// Éteint les écrans (sans mettre le PC en veille : les tâches de fond continuent).
/// <list type="bullet">
/// <item>Tous les écrans : <c>SC_MONITORPOWER</c> — la commande standard de Windows, qui rallume
/// les écrans au moindre mouvement de souris ou touche.</item>
/// <item>Une partie seulement : DDC/CI (code VCP 0xD6, « power mode ») écran par écran. Windows
/// ignore alors que l'écran est éteint : on le rallume nous-mêmes à la prochaine activité de
/// l'utilisateur (ou à la fermeture de l'application).</item>
/// </list>
/// </summary>
public sealed class ScreenController
{
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
    private const int MONITOR_OFF = 2;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    private const byte VCP_POWER_MODE = 0xD6;
    private const uint POWER_ON = 1;
    private const uint POWER_STANDBY = 4;

    /// <summary>Délai laissé à l'utilisateur pour relâcher la souris : sans lui, le relâchement du clic rallumerait l'écran aussitôt.</summary>
    public static readonly TimeSpan ClickDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>Après l'extinction : activité ignorée pendant ce délai (tremblement de la souris).</summary>
    private static readonly TimeSpan WakeGrace = TimeSpan.FromSeconds(1);

    private readonly DispatcherTimer _wakeTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<string> _ddcOff = new();
    private CancellationTokenSource? _countdownCts;
    private DateTime _graceUntil;
    private uint _inputBaseline;

    private bool _forcedOff;
    private uint _inputAtOff;

    /// <summary>
    /// Vrai tant que les écrans sont éteints par <c>SC_MONITORPOWER</c> (tous les écrans) et que personne n'a touché
    /// au PC depuis. Dans cet état, Windows ne met parfois plus le PC en veille de lui-même (voir <see cref="SleepAssist"/>).
    /// </summary>
    public bool ForcedOffActive
    {
        get
        {
            if (_forcedOff && LastInputTick() != _inputAtOff) _forcedOff = false; // activité : Windows a rallumé les écrans
            return _forcedOff;
        }
    }

    public void ClearForcedOff() => _forcedOff = false;

    public ScreenController() => _wakeTimer.Tick += (_, _) => CheckWake();

    /// <summary>Message sur le dernier échec (vide si tout s'est bien passé). Déclenche <see cref="Changed"/>.</summary>
    public string Status { get; private set; } = "";

    public event Action? Changed;

    /// <summary>
    /// Attend que touches et boutons de souris soient relâchés (3 s au plus : une touche coincée ne
    /// bloque rien), puis <see cref="ClickDelay"/>, puis éteint. Sans cela, relâcher le raccourci ou
    /// le clic compterait comme une activité et rallumerait aussitôt les écrans.
    /// </summary>
    public async Task TurnOffAfterDelayAsync(AppSettings settings)
    {
        // Relancer l'extinction (même raccourci, même menu) pendant le compte à rebours l'annule.
        if (_countdownCts is not null)
        {
            _countdownCts.Cancel();
            return;
        }

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (AnyInputDown() && DateTime.UtcNow < deadline)
            await Task.Delay(30);

        await Task.Delay(ClickDelay);
        await TurnOffWithCountdownAsync(settings);
    }

    /// <summary>
    /// Affiche le compte à rebours sur les écrans visés (s'il est activé dans les réglages), puis éteint ;
    /// un clic sur le compte à rebours annule. Sans compte à rebours : extinction immédiate.
    /// </summary>
    public async Task TurnOffWithCountdownAsync(AppSettings settings)
    {
        if (_countdownCts is not null) return; // déjà en cours

        if (settings.CountdownEnabled)
        {
            var targets = GetTargets(GetMonitors(), settings);
            if (targets.Count > 0 && !await RunCountdownAsync(settings, targets))
                return; // annulé
        }
        TurnOff(settings);
    }

    /// <summary>Un voile par écran visé ; renvoie false si l'utilisateur a annulé.</summary>
    private async Task<bool> RunCountdownAsync(AppSettings settings, List<MonitorInfo> targets)
    {
        var seconds = Math.Clamp(settings.CountdownSeconds, AppSettings.CountdownMinSeconds, AppSettings.CountdownMaxSeconds);
        var cts = new CancellationTokenSource();
        _countdownCts = cts;
        var windows = new List<CountdownWindow>();
        try
        {
            foreach (var m in targets)
                windows.Add(new CountdownWindow(m, settings.CountdownColor, cts.Cancel));

            for (var n = seconds; n >= 0; n--)
            {
                foreach (var w in windows)
                {
                    w.SetNumber(n);
                    if (!w.IsVisible) w.Show();
                }
                // Le 0 reste affiché un court instant seulement : les écrans s'éteignent juste après.
                await Task.Delay(n == 0 ? 400 : 1000, cts.Token);
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            foreach (var w in windows) w.Close();
            _countdownCts = null;
            cts.Dispose();
        }
    }

    /// <summary>Écrans à éteindre : tous, sauf ceux exclus dans les réglages.</summary>
    private static List<MonitorInfo> GetTargets(List<MonitorInfo> all, AppSettings settings) =>
        all.Where(m => !settings.ExcludedMonitorIds.Contains(m.Id)).ToList();

    /// <summary>Une touche ou un bouton de souris est-il enfoncé en ce moment ?</summary>
    private static bool AnyInputDown()
    {
        for (var vk = 0x01; vk <= 0xFE; vk++)
        {
            // Bascules (Verr. Maj, Verr. Num, Arrêt défil.) : l'état « enfoncé » est sans rapport avec l'appui physique.
            if (vk is 0x14 or 0x90 or 0x91) continue;
            if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
        }
        return false;
    }

    /// <summary>Éteint immédiatement les écrans sélectionnés (tous, sauf ceux exclus dans les réglages).</summary>
    public void TurnOff(AppSettings settings)
    {
        var all = GetMonitors();
        var targets = GetTargets(all, settings);

        if (targets.Count == 0)
        {
            SetStatus("Aucun écran sélectionné.");
            return;
        }

        if (targets.Count == all.Count)
        {
            // PostMessage : ne bloque pas l'interface si une fenêtre ne répond pas.
            PostMessage(HWND_BROADCAST, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)MONITOR_OFF);
            _forcedOff = true;
            _inputAtOff = LastInputTick();
            SetStatus("");
            return;
        }

        var failed = new List<string>();
        foreach (var m in targets)
        {
            if (SetPower(m.Handle, POWER_STANDBY))
            {
                if (!_ddcOff.Contains(m.Id)) _ddcOff.Add(m.Id);
            }
            else
                failed.Add(m.Name);
        }

        if (_ddcOff.Count > 0) ArmWake();
        SetStatus(failed.Count == 0
            ? ""
            : $"Extinction impossible (DDC/CI non pris en charge ?) : {string.Join(", ", failed)}.");
    }

    /// <summary>Rallume les écrans éteints individuellement (à appeler à la fermeture).</summary>
    public void Release() => WakeDdcMonitors();

    private void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    // ───────── Rallumage des écrans éteints en DDC/CI ─────────

    private void ArmWake()
    {
        _graceUntil = DateTime.UtcNow + WakeGrace;
        _inputBaseline = 0; // fixé à la fin du délai de grâce
        _wakeTimer.Start();
    }

    private void CheckWake()
    {
        if (DateTime.UtcNow < _graceUntil) return;

        var last = LastInputTick();
        if (_inputBaseline == 0) { _inputBaseline = last; return; }
        if (last != _inputBaseline) WakeDdcMonitors();
    }

    private void WakeDdcMonitors()
    {
        _wakeTimer.Stop();
        if (_ddcOff.Count == 0) return;

        foreach (var m in GetMonitors().Where(m => _ddcOff.Contains(m.Id)))
            SetPower(m.Handle, POWER_ON);
        _ddcOff.Clear();
    }

    private static bool SetPower(IntPtr hMonitor, uint value)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var count) || count == 0) return false;

        var physical = new PHYSICAL_MONITOR[count];
        if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physical)) return false;

        var ok = false;
        try
        {
            foreach (var p in physical)
                ok |= SetVCPFeature(p.hPhysicalMonitor, VCP_POWER_MODE, value);
        }
        finally
        {
            DestroyPhysicalMonitors(count, physical);
        }
        return ok;
    }

    private static uint LastInputTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }

    // ───────── Énumération des écrans ─────────

    public static List<MonitorInfo> GetMonitors()
    {
        var result = new List<MonitorInfo>();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT rc, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfoW(hMonitor, ref mi)) return true;

            // Niveau 2 : l'écran lui-même (niveau 1 = la carte graphique). Son DeviceID est stable d'une session à l'autre.
            var dd = new DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<DISPLAY_DEVICE>() };
            var hasDevice = EnumDisplayDevicesW(mi.szDevice, 0, ref dd, 0);

            var id = hasDevice && dd.DeviceID.Length > 0 ? dd.DeviceID : mi.szDevice;
            // « \\.\DISPLAY4 » → numéro d'écran affiché dans les paramètres Windows (« Identifier »).
            var number = new string(mi.szDevice.SkipWhile(c => !char.IsDigit(c)).ToArray());
            var model = hasDevice && dd.DeviceString.Length > 0 ? dd.DeviceString : "Écran";
            var name = number.Length > 0 ? $"{number} · {model}" : model;
            result.Add(new MonitorInfo(id, name, (mi.dwFlags & 1) != 0,
                mi.rcMonitor.left, mi.rcMonitor.top, mi.rcMonitor.right - mi.rcMonitor.left, mi.rcMonitor.bottom - mi.rcMonitor.top, hMonitor));
            return true;
        }, IntPtr.Zero);

        // Principal d'abord, puis par position (gauche → droite) pour correspondre à la disposition réelle.
        return result.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Left).ToList();
    }

    // ───────── P/Invoke ─────────

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rc, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public uint cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public uint cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DISPLAY_DEVICE dd, uint flags);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [DllImport("dxva2.dll")]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll")]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count,
        [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll")]
    private static extern bool SetVCPFeature(IntPtr hPhysicalMonitor, byte code, uint value);

    [DllImport("dxva2.dll")]
    private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
}
