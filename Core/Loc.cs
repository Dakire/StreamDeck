using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StreamDak;

/// <summary>Langue proposée : code (« en ») et nom écrit dans cette langue (« English »).</summary>
/// <param name="Code">Code à deux lettres, valeur de la clé <c>Language</c> de config.json.</param>
/// <param name="Name">Nom affiché dans les paramètres, dans la langue elle-même.</param>
public sealed record AppLanguage(string Code, string Name);

/// <summary>
/// Textes de l'interface dans la langue choisie (ADR 0047). Le texte français du code est la clé ; chaque autre langue est un fichier
/// <c>Core/Languages/&lt;code&gt;.json</c> incorporé. Un texte absent du fichier (plugin compris) reste en français.
/// La langue se fixe une fois, au démarrage : beaucoup de textes sont lus une seule fois.
/// </summary>
public static class Loc
{
    /// <summary>Variable d'environnement qui impose la langue (essais, captures), prioritaire sur la configuration.</summary>
    public const string Variable = "STREAMDAK_LANGUAGE";

    /// <summary>Langue des textes du code.</summary>
    public const string Source = "fr";

    /// <summary>Langues proposées, français compris.</summary>
    public static IReadOnlyList<AppLanguage> Languages { get; } =
    [
        new(Source, "Français"),
        new("en", "English"),
        new("de", "Deutsch"),
        new("es", "Español"),
        new("it", "Italiano"),
    ];

    static Dictionary<string, string>? _texts;

    static Loc() => Use(Normalize(Environment.GetEnvironmentVariable(Variable)) ?? Source);

    /// <summary>Code de la langue en cours.</summary>
    public static string Current { get; private set; } = Source;

    /// <summary>Culture des dates et des nombres affichés : celle de Windows si elle est dans la langue de l'interface, sinon celle de la langue.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Code reconnu (« EN », « en-US » → « en »), ou null si la langue n'est pas proposée.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var two = code.Trim().Split('-', '_')[0].ToLowerInvariant();
        return Languages.Any(l => l.Code == two) ? two : null;
    }

    /// <summary>Langue à utiliser : variable d'environnement, puis réglage, puis langue de Windows ; anglais pour une langue non proposée.</summary>
    /// <param name="variable">Valeur de <see cref="Variable"/>.</param>
    /// <param name="configured">Clé <c>Language</c> de la configuration (null : suivre Windows).</param>
    /// <param name="system">Langue d'affichage de Windows.</param>
    public static string Choose(string? variable, string? configured, CultureInfo system) =>
        Normalize(variable) ?? Normalize(configured) ?? Normalize(system.Name) ?? "en";

    /// <summary>Change de langue. À appeler avant la création des fenêtres et des catalogues.</summary>
    public static void Use(string code)
    {
        var language = Normalize(code) ?? Source;
        _texts = language == Source ? null : Load(language);
        Current = language;
        Culture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName == language
            ? CultureInfo.CurrentCulture
            : CultureInfo.GetCultureInfo(language switch { "fr" => "fr-FR", "en" => "en-GB", _ => $"{language}-{language.ToUpperInvariant()}" });
    }

    /// <summary>Textes d'une langue : français → traduction.</summary>
    internal static Dictionary<string, string> Load(string code)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"StreamDak.Languages.{code}.json")
            ?? throw new FileNotFoundException($"Langue non incorporée : {code}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    /// <summary>Sépare un texte d'une précision jamais affichée, pour un mot français à deux sens : « Annuler##fermer » (Cancel) et « Annuler » (Undo).</summary>
    const string Sense = "##";

    /// <summary>Texte dans la langue en cours (le texte français lui-même s'il n'est pas traduit).</summary>
    public static string T(string text)
    {
        if (_texts != null && _texts.TryGetValue(text, out var translated)) return translated;
        var sense = text.IndexOf(Sense, StringComparison.Ordinal);
        return sense < 0 ? text : text[..sense];
    }

    /// <summary>Texte à trous : <c>Loc.F($"Page {n}")</c>, avec la clé « Page {0} ». La traduction peut changer l'ordre des trous ou en omettre.</summary>
    public static string F(FormattableString text) => string.Format(CultureInfo.CurrentCulture, T(text.Format), text.GetArguments());
}
