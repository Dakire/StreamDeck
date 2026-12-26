using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StreamDak.Actions;

namespace StreamDak;

/// <summary>Gravité d'un problème de configuration.</summary>
public enum Severity
{
    /// <summary>Le bouton fonctionne probablement, mais quelque chose est à vérifier.</summary>
    Warning,
    /// <summary>Le bouton échouera à l'exécution.</summary>
    Error,
}

/// <summary>Problème de configuration d'une étape ou d'un bouton.</summary>
/// <param name="Severity">Gravité : une erreur empêche l'exécution, un avertissement non.</param>
/// <param name="Message">Explication affichée dans l'éditeur.</param>
public sealed record Issue(Severity Severity, string Message);

/// <summary>Détecte les boutons mal configurés avant qu'ils échouent à l'exécution. Ne lance jamais rien.</summary>
public static class ActionValidator
{
    /// <summary>
    /// Clavier de la plateforme, pour valider les raccourcis exactement comme ils seront envoyés (caractères présents sur la
    /// disposition courante). Renseigné par la racine de composition ; sans lui, la syntaxe commune seule est vérifiée.
    /// </summary>
    public static IKeyboardService? Keyboard { get; set; }

    /// <summary>Types d'action reconnus (voir <see cref="ActionTypes"/>) : tout autre type est refusé à l'import.</summary>
    public static IReadOnlyList<string> KnownTypes => ActionTypes.All.Concat(External.Keys).ToList();

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<DeckAction, IEnumerable<Issue>>> External = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Déclare un type d'action fourni par une intégration : il devient valide (import, éditeur) et sa validation est déléguée
    /// à <paramref name="validate"/>. Appelé au démarrage par la racine de composition.
    /// </summary>
    public static void RegisterExternalType(string type, Func<DeckAction, IEnumerable<Issue>> validate) => External[type] = validate;
    /// <summary>Valeurs acceptées par l'action « media ».</summary>
    public static readonly string[] MediaKeys = { "playpause", "prev", "next", "stop", "mute", "voldown", "volup" };
    /// <summary>Commandes de l'action « audio » ; « volume » prend le niveau (0 à 100) dans Args.</summary>
    public static readonly string[] AudioCommands = StreamDak.AudioCommands.All.ToArray();
    /// <summary>Commandes de l'action « audiodevice » ; le périphérique (et le niveau) est dans Args.</summary>
    public static readonly string[] AudioDeviceCommands = StreamDak.AudioDeviceCommands.All.ToArray();
    /// <summary>Protocoles jamais ouverts par l'action « url » : ils permettent d'exécuter du code ou de lire des fichiers par détour.</summary>
    public static readonly string[] BlockedSchemes = { "javascript", "vbscript", "data", "file" };

    /// <summary>Types qui exécutent du code ou lancent des programmes : à signaler avant d'importer un profil.</summary>
    public static bool IsRisky(DeckAction a)
    {
        switch (a.Type.ToLowerInvariant())
        {
            case ActionTypes.Launch or ActionTypes.Script:
                return true;
            case ActionTypes.Text:   // injection de frappes (Win+R puis une commande)
                return true;
            case ActionTypes.Hotkey:   // la touche Windows ouvre « Exécuter »
                return a.Value.Split('+', ' ').Any(t => t.Trim().ToLowerInvariant() is "win" or "windows" or "meta" or "lwin" or "rwin");
            case ActionTypes.Url:   // un nom de programme ou un protocole hors web passe par ShellExecute : c'est un lanceur
                var v = a.Value.Trim();
                return !(Uri.TryCreate(v, UriKind.Absolute, out var uri) && uri.Scheme.ToLowerInvariant() is "http" or "https" or "mailto");
            default:
                return false;
        }
    }

    /// <summary>Problèmes d'une étape, sans rien exécuter ; <paramref name="profile"/> sert à vérifier les noms de page (null : non vérifiés).</summary>
    public static List<Issue> Validate(DeckAction a, DeckConfig cfg, DeckProfile? profile)
    {
        var issues = new List<Issue>();
        void Err(string m) => issues.Add(new Issue(Severity.Error, m));
        void Warn(string m) => issues.Add(new Issue(Severity.Warning, m));

        var type = (a.Type ?? "").ToLowerInvariant();
        var value = a.Value ?? "";
        switch (type)
        {
            case ActionTypes.Hotkey:
                if (!(Keyboard?.TryValidateHotkey(value, out var why) ?? HotkeySyntax.TryValidate(value, out why))) Err(why);
                break;
            case ActionTypes.Text:
                if (value.Length == 0) Warn(Loc.T("Le texte à saisir est vide"));
                break;
            case ActionTypes.Media:
                if (!MediaKeys.Contains(value.ToLowerInvariant())) Err(Loc.T("Choisis une touche média dans la liste"));
                break;
            case ActionTypes.Launch:
                if (string.IsNullOrWhiteSpace(value)) Err(Loc.T("Indique un programme ou un dossier à ouvrir"));
                else if (LooksLikePath(value) && !PathProbe.Exists(value, orDirectory: true))
                    Warn(Loc.T("Ce chemin est introuvable sur cet ordinateur"));
                break;
            case ActionTypes.Script:
                if (string.IsNullOrWhiteSpace(value)) Err(Loc.T("Indique une commande PowerShell ou un fichier de script"));
                else if (IsScriptFile(value) && LooksLikePath(value) && !PathProbe.Exists(value))
                    Warn(Loc.T("Ce fichier de script est introuvable"));
                break;
            case ActionTypes.Url:
                if (string.IsNullOrWhiteSpace(value) || value.Trim() is "https://" or "http://") Err(Loc.T("Indique une adresse"));
                else if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || uri.Scheme.Length < 2)
                    Warn(Loc.T("L'adresse devrait commencer par https:// (ou un autre protocole)"));
                else if (BlockedSchemes.Contains(uri.Scheme.ToLowerInvariant()))
                    Err(Loc.F($"Le protocole « {uri.Scheme}: » n'est pas autorisé : utilise « Ouvrir un programme » pour un fichier"));
                break;
            case ActionTypes.Page:
                if (string.IsNullOrWhiteSpace(value)) Err(Loc.T("Choisis une page"));
                else if (profile != null && !value.Equals(PageTargets.Home, StringComparison.OrdinalIgnoreCase) && !value.Equals(PageTargets.Back, StringComparison.OrdinalIgnoreCase)
                         && !profile.Pages.Any(p => p.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
                    Err(Loc.F($"La page « {value} » n'existe pas dans ce profil"));
                break;
            case ActionTypes.Profile:
                if (string.IsNullOrWhiteSpace(value)) Err(Loc.T("Choisis un profil"));
                else if (ConfigNormalizer.FindProfile(cfg, value) == null) Err(Loc.F($"Le profil « {value} » n'existe pas"));
                break;
            case ActionTypes.Delay:
                if (!int.TryParse(value, out var ms) || ms < 0) Err(Loc.T("La durée doit être un nombre de millisecondes"));
                else if (ms > 600_000) Warn(Loc.T("Pause de plus de 10 minutes"));
                break;
            case ActionTypes.Focus:
                if (string.IsNullOrWhiteSpace(value)) Err(Loc.T("Indique le programme ou le titre de la fenêtre"));
                break;
            case ActionTypes.Http:
                if (ConfigSecrets.IsLocked(a)) { Err(ConfigSecrets.LockedMessage); break; }
                if (ExportRedactor.HasMarker(a)) Err(Loc.T("Adresse ou jeton masqué à l'export : ressaisis-le (A_RESSAISIR)"));
                else if (string.IsNullOrWhiteSpace(value) || value.Trim() is "https://" or "http://") Err(Loc.T("Indique l'adresse à appeler"));
                else if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https"))
                    Err(Loc.T("L'adresse doit commencer par http:// ou https://"));
                else if (target.Scheme == "http" && !target.IsLoopback)
                    Warn(Loc.T("Adresse non chiffrée (http://) : le contenu circule en clair sur le réseau"));
                if (!HttpHeaderSpec.IsValidMethod(a.Method)) Err(Loc.T("Méthode : GET, POST, PUT, PATCH ou DELETE"));
                if (!HttpHeaderSpec.TryParse(a.Headers, out _, out var headerError)) Err(headerError);
                break;
            case ActionTypes.Audio:
                if (!AudioCommands.Contains(value.ToLowerInvariant())) Err(Loc.T("Choisis une commande audio dans la liste"));
                else if (value.Equals(StreamDak.AudioCommands.Volume, StringComparison.OrdinalIgnoreCase)
                         && (!int.TryParse(a.Args, out var level) || level is < 0 or > 100))
                    Err(Loc.T("Indique un volume entre 0 et 100"));
                break;
            case ActionTypes.AudioDevice:
                if (!AudioDeviceCommands.Contains(value.ToLowerInvariant())) Err(Loc.T("Choisis une commande audio dans la liste"));
                else if (value.Equals(StreamDak.AudioDeviceCommands.List, StringComparison.OrdinalIgnoreCase)) break;
                else if (string.IsNullOrWhiteSpace(a.Args)) Err(Loc.T("Indique le nom du périphérique audio (par exemple Focusrite)"));
                else if (value.Equals(StreamDak.AudioDeviceCommands.Volume, StringComparison.OrdinalIgnoreCase))
                {
                    try { AudioDeviceSyntax.SplitLevel(a.Args); }
                    catch (ArgumentException e) { Err(e.Message); }
                }
                break;
            case ActionTypes.Timer:
                if (!int.TryParse(value, out var seconds) || seconds < 0) Err(Loc.T("La durée doit être un nombre de secondes (0 : chronomètre)"));
                else if (seconds > 86_400) Warn(Loc.T("Minuteur de plus de 24 heures"));
                break;
            default:
                if (External.TryGetValue(type, out var validateExternal)) issues.AddRange(validateExternal(a));
                else Err(Loc.F($"Type d'action inconnu : « {a.Type} »"));
                break;
        }
        if (a.Repeat is < 0 or > StepRepeat.Max) Warn(Loc.F($"Répétitions : entre 1 et {StepRepeat.Max}"));
        if (a.Repeat > 1 && !StepRepeat.IsAllowed(type)) Warn(Loc.T("Cette action ne se répète pas : elle est exécutée une seule fois"));
        if (a.RepeatDelay is < 0 or > StepRepeat.MaxDelayMs) Warn(Loc.F($"Pause entre deux répétitions : au plus {StepRepeat.MaxDelayMs} ms"));
        if (a.Condition is { } condition && StepConditions.Problem(condition, cfg) is { } problem) Err(problem);
        return issues;
    }

    /// <summary>Problèmes d'un bouton : ses étapes, une image manquante, l'absence d'action (sauf horloge).</summary>
    public static List<Issue> Validate(DeckButton b, DeckConfig cfg, DeckProfile? profile)
    {
        var issues = new List<Issue>();
        if (b.Blank) return issues;
        if (b.IsFolder) return issues;
        if (b.Widget != null)
        {
            if (b.Widget == WidgetTypes.Web && !WidgetTypes.IsWebAddress(b.Option(WidgetOptionKeys.Url), out _))
                issues.Add(new Issue(Severity.Warning, Loc.T("Renseigne l'adresse de la page (https://…)")));
            return issues;
        }
        // Une horloge ({time}, {date}) n'a pas besoin d'action : elle sert d'affichage
        if (b.Actions.Count == 0 && !LabelTemplate.IsDynamic(b.Label)) issues.Add(new Issue(Severity.Warning, Loc.T("Ce bouton n'a aucune action")));
        foreach (var a in DeckDocument.ActionsOf(b)) issues.AddRange(Validate(a, cfg, profile));
        if (b.States == null && b.Actions.Any(a => a.Condition is { } c && string.IsNullOrWhiteSpace(c.Value) && StepConditions.Find(c.Type)?.Type == ConditionTypes.Toggle))
            issues.Add(new Issue(Severity.Error, Loc.T("Condition : cette touche n'est pas une bascule, choisis-en une autre")));
        foreach (var w in HotkeyConflicts.Warnings(b, cfg)) issues.Add(new Issue(Severity.Warning, w));
        if (!string.IsNullOrEmpty(b.ImagePath) && IconNames.Resolve(b.ImagePath) is { } path && !PathProbe.Exists(path))
            issues.Add(new Issue(Severity.Warning, Loc.T("L'image du bouton est introuvable")));
        return issues;
    }

    /// <summary>Le pire niveau d'un bouton, ou null s'il est correct.</summary>
    public static Severity? Worst(IEnumerable<Issue> issues) =>
        issues.Any() ? issues.Max(i => i.Severity) : null;

    static bool IsScriptFile(string v)
    {
        var ext = Path.GetExtension(v.Trim()).ToLowerInvariant();
        return ext is ".ps1" or ".bat" or ".cmd";
    }

    // « notepad.exe » n'est pas un chemin : Windows le trouve via le PATH, on ne peut pas le vérifier
    static bool LooksLikePath(string v)
    {
        v = v.Trim();
        return v.Contains('\\') || v.Contains('/') || (v.Length > 1 && v[1] == ':');
    }
}
