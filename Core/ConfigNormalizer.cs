using System;
using System.Collections.Generic;
using System.Linq;
using StreamDak.Actions;

namespace StreamDak;

/// <summary>Résultat d'une normalisation : la configuration a-t-elle été migrée, et ce qui a été corrigé. </summary>
public sealed record NormalizeResult(bool Migrated, IReadOnlyList<string> Warnings)
{
    /// <summary>Requêtes web indéchiffrables sur ce compte (<see cref="ConfigSecrets"/>).</summary>
    public int LockedActions { get; init; }
    /// <summary>true si le texte lu contenait un secret de requête web en clair.</summary>
    public bool PlainSecrets { get; init; }
}

/// <summary>
/// Migre l'ancien format (version 1, <c>Pages</c> à la racine) vers les profils, puis répare ce qui pourrait corrompre
/// l'application : listes nulles, noms vides ou en double, bornes. Ne supprime jamais de bouton.
/// </summary>
public static class ConfigNormalizer
{
    /// <summary>Fond par défaut du deck : cette valeur affiche le fond nuancé du thème (voir <c>Theme</c>).</summary>
    public const string DefaultBackground = "#0E1015";
    /// <summary>Version du format écrite par cette version de StreamDak.</summary>
    public const int CurrentVersion = 2;
    /// <summary>Profondeur maximale des dossiers imbriqués : au-delà, le contenu est remonté dans le dernier dossier autorisé (avec un avertissement).</summary>
    public const int MaxFolderDepth = 8;
    /// <summary>Nombre d'actions récentes conservées dans le catalogue.</summary>
    public const int MaxRecents = 12;
    /// <summary>Valeurs acceptées pour <see cref="DeckConfig.Theme"/>.</summary>
    public static readonly string[] Themes = { "system", "dark", "light", "amoled", "tixia" };

    /// <summary>Migre l'ancien format et répare une configuration lue sur disque, sans rien supprimer de valide ; décrit ce qui a changé.</summary>
    public static NormalizeResult Normalize(DeckConfig cfg)
    {
        var warnings = new List<string>();
        bool migrated = false;

        cfg.Profiles ??= new List<DeckProfile>();
        cfg.Favorites ??= new List<string>();
        cfg.Recents ??= new List<string>();

        if (cfg.Version < CurrentVersion)
        {
            if (cfg.Profiles.Count == 0)
                cfg.Profiles.Add(new DeckProfile { Name = Loc.T("Principal"), Pages = cfg.Pages ?? new List<DeckPage>() });
            else if (cfg.Pages is { Count: > 0 })
                warnings.Add(Loc.T("La clé « Pages » est ignorée parce que « Profiles » est présente."));
            cfg.Pages = null;
            cfg.Version = CurrentVersion;
            migrated = true;
        }
        else if (cfg.Pages != null)
        {
            if (cfg.Pages.Count > 0 && cfg.Profiles.Count == 0)
                cfg.Profiles.Add(new DeckProfile { Name = Loc.T("Principal"), Pages = cfg.Pages });
            else if (cfg.Pages.Count > 0)
                warnings.Add(Loc.T("La clé « Pages » est ignorée parce que « Profiles » est présente."));
            cfg.Pages = null;
        }

        if (cfg.Profiles.Count == 0) cfg.Profiles.Add(new DeckProfile { Name = Loc.T("Principal") });

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var profile in cfg.Profiles)
        {
            n++;
            if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = Loc.F($"Profil {n}");
            profile.Name = Unique(profile.Name.Trim(), names, warnings, Loc.T("profil"));
            profile.Columns = Math.Clamp(profile.Columns, 0, 20);
            profile.Rows = Math.Clamp(profile.Rows, 0, 20);
            if (string.IsNullOrWhiteSpace(profile.AppMatch)) profile.AppMatch = null;
            NormalizePages(profile, warnings);
        }

        // Bascules : un identifiant par bascule (deux boutons copiés l'un de l'autre ne partagent pas leur état)
        var toggleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in cfg.Profiles.SelectMany(p => p.Pages).SelectMany(p => DeckDocument.AllButtons(p.Buttons)))
            if (b.States is { } s && !toggleIds.Add(s.Id)) { s.Id = ToggleStates.NewId(); toggleIds.Add(s.Id); }

        if (cfg.Monitor < -1) cfg.Monitor = -1;
        if (string.IsNullOrWhiteSpace(cfg.MonitorDevice)) cfg.MonitorDevice = null;
        cfg.LogLevel = LogLevels.Normalize(cfg.LogLevel);
        cfg.Language = Loc.Normalize(cfg.Language);
        if (cfg.RemotePort is < 1024 or > 65535) cfg.RemotePort = 0;   // port par défaut
        cfg.Columns = Math.Clamp(cfg.Columns, 0, 20);
        cfg.Rows = Math.Clamp(cfg.Rows, 0, 20);
        cfg.Spacing = double.IsFinite(cfg.Spacing) ? Math.Clamp(cfg.Spacing, 0, 80) : 14;
        // Tailles mémorisées : une valeur absurde (fichier édité à la main) redevient « absent » plutôt que de produire une fenêtre inutilisable
        cfg.CatalogWidth = SaneSize(cfg.CatalogWidth, 200, 1000);
        cfg.InspectorHeight = SaneSize(cfg.InspectorHeight, 160, 900);
        cfg.SettingsWidth = SaneSize(cfg.SettingsWidth, 560, 4000);
        cfg.SettingsHeight = SaneSize(cfg.SettingsHeight, 520, 4000);
        var theme = (cfg.Theme ?? "").ToLowerInvariant();
        cfg.Theme = Themes.Contains(theme) ? theme : "system";
        cfg.ThemeOverrides = ThemeOverrideKeys.Sanitize(cfg.ThemeOverrides);
        cfg.WebIdleExitSeconds = cfg.WebIdleExitSeconds == 0 ? 0 : Math.Clamp(cfg.WebIdleExitSeconds, ThemeOverrideKeys.MinWebIdleSeconds, ThemeOverrideKeys.MaxWebIdleSeconds);
        cfg.LiftDelayMs = cfg.LiftDelayMs == 0 ? 0 : Math.Clamp(cfg.LiftDelayMs, ThemeOverrideKeys.MinLiftDelayMs, ThemeOverrideKeys.MaxLiftDelayMs);
        cfg.Background = string.IsNullOrWhiteSpace(cfg.Background) ? DefaultBackground : cfg.Background;
        cfg.IconStyle = string.Equals(cfg.IconStyle, "emoji", StringComparison.OrdinalIgnoreCase) ? "emoji" : "fluent";

        if (string.IsNullOrEmpty(cfg.ActiveProfile) || FindProfile(cfg, cfg.ActiveProfile) == null)
            cfg.ActiveProfile = cfg.Profiles[0].Name;
        else
            cfg.ActiveProfile = FindProfile(cfg, cfg.ActiveProfile)!.Name;

        if (cfg.Integrations != null)
        {
            cfg.Integrations = cfg.Integrations.Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value != null)
                .ToDictionary(p => p.Key.Trim().ToLowerInvariant(), p => p.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var integration in cfg.Integrations.Values)
                if (integration.Values != null)
                    integration.Values = integration.Values.Where(v => v.Value != null).ToDictionary(v => v.Key, v => v.Value.Trim(), StringComparer.OrdinalIgnoreCase);
            if (cfg.Integrations.Count == 0) cfg.Integrations = null;
        }

        cfg.Favorites = cfg.Favorites.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
        if (cfg.IntegrationOrder != null)
        {
            cfg.IntegrationOrder = cfg.IntegrationOrder.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList();
            if (cfg.IntegrationOrder.Count == 0) cfg.IntegrationOrder = null;
        }
        cfg.Recents = cfg.Recents.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(MaxRecents).ToList();
        return new NormalizeResult(migrated, warnings);
    }

    /// <summary>Profil de ce nom (sans distinction de casse), ou null.</summary>
    public static DeckProfile? FindProfile(DeckConfig cfg, string? name) =>
        name == null ? null : cfg.Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    static void NormalizePages(DeckProfile profile, List<string> warnings)
    {
        profile.Pages ??= new List<DeckPage>();
        if (profile.Pages.Count == 0) profile.Pages.Add(new DeckPage { Name = Loc.T("Page 1") });
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var page in profile.Pages)
        {
            n++;
            if (string.IsNullOrWhiteSpace(page.Name)) page.Name = Loc.F($"Page {n}");
            page.Name = Unique(page.Name.Trim(), names, warnings, Loc.T("page"));
            page.Buttons = NormalizeButtons(page.Buttons, 0, warnings);
            if (page.Kind != null && PageKinds.Normalize(page.Kind) == null)
                warnings.Add(Loc.F($"Type de page inconnu « {page.Kind} » sur « {page.Name} » : affichée comme une grille de boutons."));
            page.Kind = PageKinds.Normalize(page.Kind);
            page.Url = page.Kind == null || string.IsNullOrWhiteSpace(page.Url) ? null : page.Url.Trim();   // l'adresse n'a de sens que pour une page web
            page.Zoom = page.Kind == null ? 0 : WebZoom.ForStorage(page.Zoom);
            page.BadgeEnabledStored = page.BadgeEnabledStored == false ? false : null;   // « true » est le défaut : on ne l'écrit pas
        }
    }

    /// <summary>
    /// Étape : textes nuls réparés, répétitions bornées et ramenées à « absent » quand elles ne changent rien, condition nettoyée. Une condition inconnue est gardée :
    /// la retirer ferait exécuter l'étape sans condition.
    /// </summary>
    static void NormalizeAction(DeckAction a)
    {
        a.Type ??= "";
        a.Value ??= "";
        a.Repeat = a.Repeat <= 1 ? 0 : Math.Min(a.Repeat, StepRepeat.Max);
        a.RepeatDelay = a.Repeat == 0 ? 0 : Math.Clamp(a.RepeatDelay, 0, StepRepeat.MaxDelayMs);
        if (a.Condition is not { } c) return;
        c.Type = (c.Type ?? "").Trim();
        c.Type = StepConditions.Find(c.Type)?.Type ?? c.Type;
        c.Value = string.IsNullOrWhiteSpace(c.Value) ? null : c.Value.Trim();
        c.Expected = string.IsNullOrWhiteSpace(c.Expected) ? null : c.Expected.Trim();
    }

    /// <summary>Bascule à deux états : retirée d'un dossier ou d'un widget, champs vides ramenés à « absent », identifiant créé s'il manque.</summary>
    static void NormalizeStates(DeckButton b)
    {
        if (b.States is not { } s) return;
        if (b.IsFolder || b.Widget != null) { b.States = null; return; }
        s.Alternate ??= new DeckButtonState();
        var alt = s.Alternate;
        if (string.IsNullOrWhiteSpace(alt.Icon)) alt.Icon = null;
        if (string.IsNullOrWhiteSpace(alt.Color)) alt.Color = null;
        if (string.IsNullOrWhiteSpace(alt.TextColor)) alt.TextColor = null;
        if (alt.Actions != null)
        {
            alt.Actions = alt.Actions.Where(a => a != null).ToList();
            foreach (var a in alt.Actions) NormalizeAction(a);
            if (alt.Actions.Count == 0) alt.Actions = null;
        }
        s.Source = string.IsNullOrWhiteSpace(s.Source) ? null : s.Source.Trim();
        s.OnValue = string.IsNullOrWhiteSpace(s.OnValue) ? null : s.OnValue.Trim();
        if (string.IsNullOrWhiteSpace(s.Id) || s.Id.Length > 64) s.Id = ToggleStates.NewId();
    }

    /// <summary>Répare une liste de boutons (valeurs nulles, positions de titre ou d'image inconnues, dossiers trop profonds dont le contenu est remonté) ; <paramref name="depth"/> : profondeur du dossier courant.</summary>
    public static List<DeckButton> NormalizeButtons(List<DeckButton>? buttons, int depth, List<string> warnings)
    {
        var list = (buttons ?? new List<DeckButton>()).Where(b => b != null).ToList();
        List<DeckButton>? overflow = null;
        foreach (var b in list)
        {
            b.Label ??= "";
            b.Icon ??= "";
            b.Color = string.IsNullOrWhiteSpace(b.Color) ? "#334155" : b.Color;
            b.Actions = (b.Actions ?? new List<DeckAction>()).Where(a => a != null).ToList();
            foreach (var a in b.Actions) NormalizeAction(a);
            if (b.TitlePosition is not (null or "top" or "middle" or "bottom")) b.TitlePosition = null;
            if (b.ImageFit is not (null or "cover" or "contain")) b.ImageFit = null;
            if (string.IsNullOrWhiteSpace(b.ImagePath)) b.ImagePath = null;
            if (string.IsNullOrWhiteSpace(b.TextColor)) b.TextColor = null;
            NormalizeWidget(b);
            NormalizeStates(b);

            if (b.IsFolder)
            {
                if (depth >= MaxFolderDepth)
                {
                    // Rien ne se perd : le contenu est remonté à la fin de ce dossier (les positions existantes ne bougent pas)
                    var moved = Flatten(b.Children);
                    if (moved.Count > 0) (overflow ??= new List<DeckButton>()).AddRange(moved);
                    warnings.Add(Loc.F($"Dossier « {b.Label} » trop profond : ses {moved.Count} bouton(s) ont été remontés dans le dossier qui le contient."));
                    b.Children = new List<DeckButton>();
                }
                else b.Children = NormalizeButtons(b.Children, depth + 1, warnings);
            }
            else b.Children = null;
        }
        if (overflow != null) list.AddRange(NormalizeButtons(overflow, MaxFolderDepth, warnings));
        // Les cases vides de fin ne servent à rien
        while (list.Count > 0 && list[^1].Blank) list.RemoveAt(list.Count - 1);
        return list;
    }

    /// <summary>Widget inconnu retiré (le bouton redevient ordinaire), emprise bornée, réglages nettoyés ; un widget n'a ni dossier ni action.</summary>
    static void NormalizeWidget(DeckButton b)
    {
        var info = WidgetTypes.Find(b.Widget);
        if (info == null) { b.Widget = null; b.WidgetOptions = null; b.ColSpan = 0; b.RowSpan = 0; return; }
        b.Widget = info.Id;
        b.ColSpan = Math.Clamp(b.ColSpan, 0, WidgetTypes.MaxSpan);
        b.RowSpan = Math.Clamp(b.RowSpan, 0, WidgetTypes.MaxSpan);
        if (b.WidgetOptions != null)
        {
            b.WidgetOptions = b.WidgetOptions.Where(o => !string.IsNullOrWhiteSpace(o.Key) && !string.IsNullOrWhiteSpace(o.Value) && o.Value.Length <= 2000)
                .ToDictionary(o => o.Key, o => o.Value);
            if (b.WidgetOptions.Count == 0) b.WidgetOptions = null;
        }
        b.IsFolder = false;
    }

    /// <summary>Tous les boutons descendants d'un dossier, à plat ; les sous-dossiers sont gardés, vidés de leur contenu.</summary>
    static double? SaneSize(double? value, double min, double max) =>
        value is { } v && double.IsFinite(v) && v >= min && v <= max ? v : null;

    static List<DeckButton> Flatten(List<DeckButton>? children)
    {
        var result = new List<DeckButton>();
        foreach (var c in children ?? new List<DeckButton>())
        {
            if (c == null || c.Blank) continue;
            var inner = c.IsFolder ? c.Children : null;
            if (c.IsFolder) c.Children = new List<DeckButton>();
            result.Add(c);
            if (inner != null) result.AddRange(Flatten(inner));
        }
        return result;
    }

    /// <summary>Rend un nom unique (insensible à la casse) en ajoutant « (2) », « (3 ) »…</summary>
    public static string Unique(string name, ISet<string> taken, List<string>? warnings = null, string kind = "élément")
    {
        string result = name;
        int i = 2;
        while (!taken.Add(result))
        {
            result = $"{name} ({i++})";
        }
        if (result != name) warnings?.Add(Loc.F($"Nom de {Loc.T(kind)} en double : « {name} » renommé en « {result} »."));
        return result;
    }
}
