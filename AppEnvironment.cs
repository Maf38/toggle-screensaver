namespace ToggleScreensaver;

/// <summary>
/// Les builds Debug (<c>dotnet run</c>, F5) sont isolés de l'application installée : ils peuvent
/// tourner en même temps qu'elle sans la perturber (ni ses réglages, ni son lancement avec Windows).
/// </summary>
public static class AppEnvironment
{
    // static readonly (pas const) : une constante false rendrait le code dev « inaccessible » (CS0162, bloquant en CI).
#if DEBUG
    public static readonly bool IsDev = true;
#else
    public static readonly bool IsDev = false;
#endif

    /// <summary>Suffixe ajouté aux noms partagés (mutex, dossier de réglages) en mode dev.</summary>
    public static string Suffix => IsDev ? "-Dev" : "";
}
