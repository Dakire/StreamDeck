using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>
/// Conflits de raccourcis. StreamDak n'enregistre aucun raccourci global : il <b>envoie</b> des combinaisons à l'application au premier plan, et un raccourci
/// global d'une autre application (Discord) l'intercepte au passage. Une même combinaison peut donc agir deux fois : dans l'application qui l'a déclarée
/// en global, et dans celle qui a le focus si elle l'utilise aussi (Ctrl+Maj+M coupe le micro de Teams). Une combinaison précédée d'une mise au premier
/// plan (étape « focus ») vise une application précise : elle n'est pas concernée.
/// </summary>
public static class HotkeyConflicts
{
    static readonly string[] ModifierOrder = { "ctrl", "alt", "shift", "win" };

    /// <summary>Raccourcis locaux connus (ils n'agissent que si l'application a le focus), en plus de ceux des applications cibles du catalogue.</summary>
    static readonly (string Combo, string Use)[] LocalShortcuts =
    {
        ("ctrl+shift+m", Loc.T("Discord : micro (raccourci local, seulement quand Discord a le focus)")),
        ("ctrl+shift+d", Loc.T("Discord : sourdine (raccourci local, seulement quand Discord a le focus)")),
    };

    static readonly Lazy<Dictionary<string, List<string>>> Known = new(BuildKnown);

    static bool Is(DeckAction action, string type) => string.Equals(action.Type, type, StringComparison.OrdinalIgnoreCase);

    static Dictionary<string, List<string>> BuildKnown()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string combo, string use)
        {
            var key = Normalize(combo);
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<string>();
            if (!list.Contains(use)) list.Add(use);
        }
        foreach (var preset in AppShortcutPresets.Entries)
        {
            // Seuls les raccourcis envoyés à une application précise sont « locaux » : ceux des raccourcis globaux (Discord) n'entrent pas dans la table
            if (!preset.Actions.Any(a => Is(a, ActionTypes.Focus))) continue;
            foreach (var step in preset.Actions.Where(a => Is(a, ActionTypes.Hotkey))) Add(step.Value, preset.Name);
        }
        foreach (var (combo, use) in LocalShortcuts) Add(combo, use);
        return map;
    }

    /// <summary>Forme canonique : minuscules, modificateurs dans l'ordre ctrl, alt, shift, win, puis les touches (« Shift + Ctrl+M » → « ctrl+shift+m »).</summary>
    public static string Normalize(string? combo)
    {
        var parts = HotkeySyntax.Split(combo).Select(p => p.Equals("control", StringComparison.OrdinalIgnoreCase) ? "ctrl" : p.ToLowerInvariant()).ToList();
        var mods = ModifierOrder.Where(parts.Contains);
        var keys = parts.Where(p => !HotkeySyntax.Modifiers.Contains(p));
        return string.Join("+", mods.Concat(keys));
    }

    /// <summary>Combinaison lisible, dans la langue de l'interface : « ctrl+shift+esc » → « Ctrl + Maj + Échap ». Pour l'affichage seulement : la valeur enregistrée ne change pas.</summary>
    public static string Display(string? combo) =>
        string.Join(" + ", Normalize(combo).Split('+', StringSplitOptions.RemoveEmptyEntries).Select(KeyLabel));

    /// <summary>Comme <see cref="Display"/>, ou une chaîne vide si la combinaison n'est pas valide : la saisie s'affiche alors telle quelle.</summary>
    public static string DisplayIfValid(string? combo) => HotkeySyntax.TryValidate(combo, out _) ? Display(combo) : "";

    static string KeyLabel(string key) => key switch
    {
        "ctrl" => Loc.T("Ctrl"), "alt" => Loc.T("Alt"), "shift" => Loc.T("Maj"), "win" => Loc.T("Win"),
        "esc" or "escape" => Loc.T("Échap"), "enter" or "return" => Loc.T("Entrée"), "space" => Loc.T("Espace"),
        "backspace" => Loc.T("Retour arrière"), "delete" or "del" => Loc.T("Suppr"), "insert" => Loc.T("Inser"),
        "home" => Loc.T("Début"), "end" => Loc.T("Fin"), "pageup" => Loc.T("Page préc."), "pagedown" => Loc.T("Page suiv."),
        "left" => Loc.T("Flèche gauche"), "up" => Loc.T("Flèche haut"), "right" => Loc.T("Flèche droite"), "down" => Loc.T("Flèche bas"),
        "printscreen" => Loc.T("Impr. écran"),
        "playpause" => Loc.T("Lecture / Pause"), "next" => Loc.T("Piste suivante"), "prev" => Loc.T("Piste précédente"), "stop" => Loc.T("Stop"),
        "mute" => Loc.T("Muet"), "voldown" => Loc.T("Volume -"), "volup" => Loc.T("Volume +"),
        _ => key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key[1..],
    };

    /// <summary>Combinaisons que le bouton envoie à l'application au premier plan (étapes « hotkey » qui ne suivent aucune mise au premier plan).</summary>
    public static IEnumerable<string> UntargetedHotkeys(DeckButton button)
    {
        foreach (var step in button.Actions)
        {
            if (Is(step, ActionTypes.Focus)) yield break;
            if (Is(step, ActionTypes.Hotkey) && HotkeySyntax.Split(step.Value).Length > 0) yield return step.Value;
        }
    }

    /// <summary>Autres usages connus d'une combinaison (raccourcis des applications cibles, raccourcis locaux de Discord).</summary>
    public static IReadOnlyList<string> KnownUses(string combo) =>
        Known.Value.TryGetValue(Normalize(combo), out var uses) ? uses : Array.Empty<string>();

    /// <summary>
    /// Avertissements d'un bouton : combinaison déjà utilisée par une application connue, ou envoyée telle quelle par un autre bouton du deck (titre différent).
    /// <paramref name="self"/> : le bouton tel qu'il est dans la configuration (exclu de la recherche ; le bouton examiné peut être un brouillon).
    /// </summary>
    public static List<string> Warnings(DeckButton button, DeckConfig config, DeckButton? self = null)
    {
        var warnings = new List<string>();
        foreach (var combo in UntargetedHotkeys(button).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var key = Normalize(combo);
            var uses = KnownUses(combo);
            if (uses.Count > 0)
                warnings.Add(Loc.F($"{Display(combo)} part vers l'application au premier plan, et c'est aussi : {string.Join(" · ", uses)}. Choisis une combinaison libre ") +
                             Loc.T("(par exemple Ctrl+Alt+Maj+une lettre) et déclare-la dans l'application visée."));
            var others = config.Profiles.SelectMany(p => p.Pages.SelectMany(page => DeckDocument.AllButtons(page.Buttons).Select(b => (Profile: p.Name, Page: page.Name, Button: b))))
                .Where(x => !ReferenceEquals(x.Button, self) && !ReferenceEquals(x.Button, button)
                            && !string.Equals(x.Button.Label, button.Label, StringComparison.Ordinal)
                            && UntargetedHotkeys(x.Button).Any(c => Normalize(c) == key))
                .Take(3).ToList();
            if (others.Count > 0)
                warnings.Add(Loc.F($"{Display(combo)} est aussi envoyé par {string.Join(", ", others.Select(o => Loc.F($"« {o.Button.Label} » (page {o.Page})")))} : les deux boutons feront la même chose."));
        }
        return warnings;
    }
}
