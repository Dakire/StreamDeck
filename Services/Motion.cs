using System.Windows;

namespace StreamDak;

/// <summary>
/// Animations : désactivées si l'utilisateur les a coupées dans StreamDak (ReduceMotion) ou dans Windows (Effets d'animation).
/// Les styles consomment la ressource « DeckTileStyle » ; le code d'animation consulte <see cref="Enabled"/>. Le réglage de Windows est suivi
/// pendant l'exécution : le changer s'applique sans redémarrer (AUDIT-3 1.8).
/// </summary>
public static class Motion
{
    static bool _reduceMotion;
    static bool _watching;

    /// <summary>false si les animations sont coupées (réglage StreamDak ou Windows).</summary>
    public static bool Enabled { get; private set; } = true;

    /// <summary>Applique le réglage « Réduire les animations » en tenant compte de celui de Windows.</summary>
    public static void Apply(bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        Update(SystemParameters.ClientAreaAnimation);
        if (_watching) return;
        _watching = true;
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or null)
                Application.Current?.Dispatcher.BeginInvoke(() => Update(SystemParameters.ClientAreaAnimation));
        };
    }

    /// <summary>Recalcule l'état d'après le réglage de Windows donné (séparé pour les tests).</summary>
    internal static void Update(bool windowsAnimations)
    {
        Enabled = !_reduceMotion && windowsAnimations;
        if (Application.Current is not { } app) return;
        var res = app.Resources;
        res["DeckTileStyle"] = res[Enabled ? "DeckButton" : "DeckButtonStatic"];
    }
}
