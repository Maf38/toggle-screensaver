using System.IO;
using System.Text.Json;

namespace ToggleScreensaver;

/// <summary>
/// Paramètres de l'application, persistés en JSON dans %APPDATA%\ToggleScreensaver\settings.json.
/// </summary>
public sealed class AppSettings
{
    // Modificateurs Win32 (RegisterHotKey)
    public const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ToggleScreensaver" + AppEnvironment.Suffix, "settings.json");

    /// <summary>État au lancement : true = veille désactivée (écran maintenu allumé).</summary>
    public bool BlockSleepOnStart { get; set; } = true;

    /// <summary>Plage horaire pendant laquelle la veille est réactivée automatiquement.</summary>
    public bool ScheduleEnabled { get; set; } = true;
    public TimeOnly ScheduleStart { get; set; } = new(21, 30);
    public TimeOnly ScheduleEnd { get; set; } = new(5, 30);

    /// <summary>Extinction automatique des écrans (sans veille du PC) à une heure donnée, chaque jour.</summary>
    public bool ScreenOffEnabled { get; set; }
    public TimeOnly ScreenOffTime { get; set; } = new(22, 0);

    /// <summary>
    /// Contournement : quand les écrans ont été éteints par l'application, Windows ne met parfois plus le PC en veille de
    /// lui-même. Si la veille est autorisée et que le PC est resté inactif plus longtemps que son délai de veille, l'application
    /// déclenche alors la veille (sauf flux audio actif). Décoché : Windows applique seul ses règles.
    /// </summary>
    public bool ForceSleepAfterScreenOff { get; set; } = true;

    /// <summary>Compte à rebours affiché (et annulable d'un clic) avant d'éteindre les écrans.</summary>
    public bool CountdownEnabled { get; set; } = true;
    public const int CountdownMinSeconds = 1, CountdownMaxSeconds = 30;
    public int CountdownSeconds { get; set; } = 5;
    public const string DefaultCountdownColor = "#1F51FF"; // bleu électrique
    public string CountdownColor { get; set; } = DefaultCountdownColor;

    /// <summary>Écrans à NE PAS éteindre (identifiants). Liste d'exclusion : un nouvel écran est coché par défaut.</summary>
    public HashSet<string> ExcludedMonitorIds { get; set; } = new();

    public bool StartWithWindows { get; set; }
    public bool ShowInTray { get; set; }

    public bool HotkeyEnabled { get; set; } = true;
    public uint HotkeyModifiers { get; set; } = ModControl | ModAlt;
    public uint HotkeyKey { get; set; } = 0x53; // touche S

    public bool ScreenOffHotkeyEnabled { get; set; } = true;
    public uint ScreenOffHotkeyModifiers { get; set; } = ModShift;
    public uint ScreenOffHotkeyKey { get; set; } = 0x77; // touche F8

    /// <summary>La plage peut passer minuit (ex. 21:30 → 05:30). Début = fin : plage vide.</summary>
    public bool IsInScheduleWindow(TimeOnly now)
    {
        if (!ScheduleEnabled || ScheduleStart == ScheduleEnd) return false;
        return ScheduleStart < ScheduleEnd
            ? now >= ScheduleStart && now < ScheduleEnd
            : now >= ScheduleStart || now < ScheduleEnd;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // Fichier illisible ou corrompu : on repart des valeurs par défaut.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // Écriture impossible (droits, disque) : les réglages restent valables pour la session.
        }
    }
}
