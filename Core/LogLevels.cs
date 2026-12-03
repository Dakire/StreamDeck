namespace StreamDak;

/// <summary>Valeurs de la clé <c>LogLevel</c> de <c>config.json</c> et de la variable <c>STREAMDAK_LOG_LEVEL</c>.</summary>
public static class LogLevels
{
    /// <summary>Journal détaillé.</summary>
    public const string Debug = "debug";
    /// <summary>Journal plus court : avertissements et erreurs.</summary>
    public const string Warning = "warning";

    /// <summary>
    /// Valeur rangée dans la configuration : <c>debug</c>, <c>warning</c>, ou null pour le niveau normal (information, et toute valeur inconnue :
    /// une faute de frappe ne rend pas le journal muet).
    /// </summary>
    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "debug" or "verbose" => Debug,
        "warning" or "warn" => Warning,
        _ => null,
    };

    /// <summary>Niveau effectif : la variable d'environnement si elle est définie, sinon la configuration.</summary>
    public static string? Effective(string? environment, string? configured) =>
        string.IsNullOrWhiteSpace(environment) ? Normalize(configured) : environment.Trim().ToLowerInvariant() is "error" ? "error" : Normalize(environment);
}
