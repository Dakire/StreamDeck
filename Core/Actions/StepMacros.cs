using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StreamDak.Actions;

/// <summary>Répétition d'une étape (ADR 0049) : bornes, pause entre deux passages, types concernés. Logique pure, partagée par le moteur, la validation et l'interface.</summary>
public static class StepRepeat
{
    /// <summary>Nombre maximal d'exécutions d'une étape.</summary>
    public const int Max = 100;
    /// <summary>Pause entre deux exécutions quand <see cref="DeckAction.RepeatDelay"/> est absent (ms).</summary>
    public const int DefaultDelayMs = 50;
    /// <summary>Plus longue pause entre deux exécutions (ms).</summary>
    public const int MaxDelayMs = 10_000;

    /// <summary>
    /// Types exécutés une seule fois quoi que dise <see cref="DeckAction.Repeat"/> : ouvrir cent programmes serait un accident, naviguer deux fois ne change rien,
    /// un minuteur s'arrêterait au second passage.
    /// </summary>
    static readonly string[] Once =
        { ActionTypes.Launch, ActionTypes.Script, ActionTypes.Url, ActionTypes.Focus, ActionTypes.Page, ActionTypes.Profile, ActionTypes.Timer };

    /// <summary>true si une étape de ce type peut être répétée.</summary>
    public static bool IsAllowed(string? type) => !Once.Contains(type, StringComparer.OrdinalIgnoreCase);

    /// <summary>Nombre d'exécutions de l'étape, de 1 à <see cref="Max"/>.</summary>
    public static int CountOf(DeckAction action) => IsAllowed(action.Type) ? Math.Clamp(action.Repeat, 1, Max) : 1;

    /// <summary>true si le bouton enchaîne plusieurs étapes ou en répète une : son exécution peut durer, un second appui sur la touche l'arrête.</summary>
    public static bool IsMacro(DeckButton button) => button.Actions.Count > 1 || button.Actions.Any(a => CountOf(a) > 1);

    /// <summary>Pause entre deux exécutions.</summary>
    public static TimeSpan DelayOf(DeckAction action) =>
        TimeSpan.FromMilliseconds(action.RepeatDelay <= 0 ? DefaultDelayMs : Math.Min(action.RepeatDelay, MaxDelayMs));
}

/// <summary>Identifiants stables des conditions (<see cref="DeckCondition.Type"/>), écrits dans config.json.</summary>
public static class ConditionTypes
{
    /// <summary>Le programme <see cref="DeckCondition.Value"/> est au premier plan.</summary>
    public const string Foreground = "foreground";
    /// <summary>Le programme <see cref="DeckCondition.Value"/> est lancé, avec ou sans fenêtre.</summary>
    public const string Running = "running";
    /// <summary>La donnée d'intégration <see cref="DeckCondition.Value"/> (« discord.mute ») vaut <see cref="DeckCondition.Expected"/>.</summary>
    public const string Data = "data";
    /// <summary>La bascule d'identifiant <see cref="DeckCondition.Value"/> (vide : la touche elle-même) est dans son état B.</summary>
    public const string Toggle = "toggle";
}

/// <summary>Une condition proposée à l'utilisateur.</summary>
/// <param name="Type">Identifiant de <see cref="ConditionTypes"/>.</param>
/// <param name="Label">Nom affiché.</param>
/// <param name="ValueCaption">Libellé du champ <see cref="DeckCondition.Value"/>.</param>
/// <param name="ValueHint">Aide de ce champ.</param>
/// <param name="ValueRequired">false si le champ peut rester vide.</param>
/// <param name="HasExpected">true si <see cref="DeckCondition.Expected"/> sert à cette condition.</param>
public sealed record ConditionInfo(string Type, string Label, string ValueCaption, string ValueHint, bool ValueRequired, bool HasExpected);

/// <summary>Conditions d'une étape (ADR 0049) : liste fermée, sans langage d'expression. Description, validation et évaluation.</summary>
public static class StepConditions
{
    /// <summary>Conditions proposées, dans l'ordre d'affichage, dans la langue de l'interface.</summary>
    public static IReadOnlyList<ConditionInfo> All { get; } = new ConditionInfo[]
    {
        new(ConditionTypes.Foreground, Loc.T("Application au premier plan"), Loc.T("Nom du programme"), Loc.T("Sans .exe, par exemple chrome"), true, false),
        new(ConditionTypes.Running, Loc.T("Programme lancé"), Loc.T("Nom du programme"), Loc.T("Sans .exe, par exemple chrome"), true, false),
        new(ConditionTypes.Data, Loc.T("Donnée d'une intégration"), Loc.T("Donnée suivie"), Loc.T("Comme dans un titre, par exemple discord.mute. Sans valeur attendue : true, 1 ou on."), true, true),
        new(ConditionTypes.Toggle, Loc.T("État d'une bascule"), Loc.T("Bascule"), Loc.T("Vide : la bascule de cette touche. La condition est vraie dans l'état B."), false, false),
    };

    /// <summary>Condition de ce type, ou null si elle est inconnue (fichier modifié à la main ou écrit par une version plus récente).</summary>
    public static ConditionInfo? Find(string? type) => All.FirstOrDefault(c => c.Type.Equals(type?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Bascules de la configuration, à proposer pour <see cref="ConditionTypes.Toggle"/> : identifiant et titre de la touche.</summary>
    public static IReadOnlyList<(string Id, string Label)> Toggles(DeckConfig cfg) =>
        Buttons(cfg).Where(b => b.States != null).Select(b => (b.States!.Id, string.IsNullOrWhiteSpace(b.Label) ? b.Icon : b.Label)).ToList();

    /// <summary>État d'une bascule de la configuration (true : état B), ou null si aucune touche ne porte cet identifiant.</summary>
    public static bool? ToggleState(DeckConfig cfg, string id, Func<string, string?> values, ToggleStateStore store) =>
        Buttons(cfg).FirstOrDefault(b => b.States?.Id == id) is { } b ? ToggleStates.IsAlternate(b, values, store) : null;

    static IEnumerable<DeckButton> Buttons(DeckConfig cfg) => cfg.Profiles.SelectMany(p => p.Pages).SelectMany(p => DeckDocument.AllButtons(p.Buttons));

    /// <summary>La condition en une phrase (« Si chrome est au premier plan »), pour l'éditeur.</summary>
    public static string Describe(DeckCondition c, DeckConfig cfg)
    {
        var v = c.Value ?? "";
        switch (Find(c.Type)?.Type)
        {
            case ConditionTypes.Foreground: return c.Not ? Loc.F($"Si {v} n'est pas au premier plan") : Loc.F($"Si {v} est au premier plan");
            case ConditionTypes.Running: return c.Not ? Loc.F($"Si {v} n'est pas lancé") : Loc.F($"Si {v} est lancé");
            case ConditionTypes.Data:
                var expected = string.IsNullOrWhiteSpace(c.Expected) ? "true" : c.Expected;
                return c.Not ? Loc.F($"Si {v} ne vaut pas {expected}") : Loc.F($"Si {v} vaut {expected}");
            case ConditionTypes.Toggle:
                if (v.Length == 0) return c.Not ? Loc.T("Si cette bascule est dans l'état A") : Loc.T("Si cette bascule est dans l'état B");
                var label = Toggles(cfg).FirstOrDefault(t => t.Id == v).Label ?? v;
                return c.Not ? Loc.F($"Si la bascule « {label} » est dans l'état A") : Loc.F($"Si la bascule « {label} » est dans l'état B");
            default: return Unknown(c);
        }
    }

    static string Unknown(DeckCondition c) => Loc.F($"Condition inconnue : « {c.Type} »");

    /// <summary>Problème de réglage de la condition, ou null. <paramref name="cfg"/> null : l'existence de la bascule n'est pas vérifiée.</summary>
    public static string? Problem(DeckCondition c, DeckConfig? cfg)
    {
        if (Find(c.Type) is not { } info) return Unknown(c);
        if (info.ValueRequired && string.IsNullOrWhiteSpace(c.Value))
            return info.Type == ConditionTypes.Data ? Loc.T("Condition : choisis la donnée à suivre") : Loc.T("Condition : indique le nom du programme");
        if (info.Type == ConditionTypes.Data && c.Value!.Trim().IndexOf('.', StringComparison.Ordinal) <= 0) return Loc.T("Condition : écris la donnée comme « discord.mute »");
        if (info.Type == ConditionTypes.Toggle && cfg != null && !string.IsNullOrWhiteSpace(c.Value) && Toggles(cfg).All(t => t.Id != c.Value.Trim()))
            return Loc.T("Condition : cette bascule n'existe plus");
        return null;
    }

    /// <summary>
    /// true si l'étape doit s'exécuter. Une condition mal réglée ou inconnue lève <see cref="InvalidOperationException"/> : l'étape échoue, elle ne part jamais par défaut.
    /// Une donnée inconnue (intégration déconnectée, bascule supprimée) donne false, même avec <see cref="DeckCondition.Not"/>.
    /// </summary>
    public static bool IsMet(DeckCondition c, StepContext context)
    {
        if (Problem(c, null) is { } problem) throw new InvalidOperationException(problem);
        var services = context.Services;
        var value = c.Value?.Trim() ?? "";
        bool? state = Find(c.Type)!.Type switch
        {
            ConditionTypes.Foreground => ProgramName(value).Equals(services.Platform.Windows.ForegroundProcessName(), StringComparison.OrdinalIgnoreCase),
            ConditionTypes.Running => services.Platform.Windows.IsRunning(ProgramName(value)),
            ConditionTypes.Data => services.ReadData(value) is { } data ? ToggleStates.IsOn(data, c.Expected) : null,
            _ => (value.Length > 0 ? value : context.Button.States?.Id) is { Length: > 0 } id ? services.ReadToggle(id) : null,
        };
        return state is { } known && known != c.Not;
    }

    /// <summary>« C:\…\Chrome.exe », « chrome.exe » et « chrome » désignent le même programme.</summary>
    static string ProgramName(string value)
    {
        var name = Path.GetFileName(value.Trim('"').Replace('\\', '/'));
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
