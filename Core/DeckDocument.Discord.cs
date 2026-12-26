using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>Touches Discord : l'intégration connectée ne sert à rien tant qu'aucune touche du deck ne l'utilise.</summary>
public sealed partial class DeckDocument
{
    /// <summary>Libellé de la modification (annulable) faite par <see cref="InstallDiscordButtons"/>.</summary>
    public const string DiscordButtonsLabel = "Touches Discord";

    const string DiscordType = "discord";

    /// <summary>Raccourcis du catalogue (« Discord : micro (raccourci) ») et la commande de l'intégration qui les remplace, sans clavier.</summary>
    static readonly (string Hotkey, string OldLabel, string Command, string Label, string Icon)[] DiscordKeys =
    {
        ("ctrl+alt+shift+m", "Discord : micro (raccourci)", "togglemute", Loc.T("Micro Discord"), "MicOff24"),
        ("ctrl+alt+shift+d", "Discord : sourdine (raccourci)", "toggledeafen", Loc.T("Sourdine Discord"), "Headphones24"),
    };

    static IEnumerable<DeckButton> EveryButton(DeckConfig config) => config.Profiles.SelectMany(p => p.Pages).SelectMany(p => AllButtons(p.Buttons));

    /// <summary>Touche dont la seule action est le raccourci Discord du catalogue, avec son titre d'origine : un raccourci choisi par l'utilisateur n'est jamais touché.</summary>
    static bool IsDiscordHotkey(DeckButton b, string hotkey, string label) =>
        b.States == null && b.Actions.Count == 1 && b.Actions[0].Type == ActionTypes.Hotkey
        && string.Equals(b.Actions[0].Value, hotkey, StringComparison.OrdinalIgnoreCase) && (b.Label == label || b.Label == Loc.T(label));

    /// <summary>true s'il reste un raccourci Discord à convertir, ou si aucune touche du deck n'utilise l'intégration.</summary>
    public bool CanInstallDiscordButtons
    {
        get
        {
            var all = EveryButton(Config).ToList();
            return all.Any(b => DiscordKeys.Any(k => IsDiscordHotkey(b, k.Hotkey, k.OldLabel))) || !AllActions(all).Any(a => a.Type == DiscordType);
        }
    }

    /// <summary>
    /// Fait agir le deck sur Discord : les raccourcis du catalogue deviennent des commandes de l'intégration (même case, même couleur) ; s'il n'y en a aucun et
    /// qu'aucune touche n'utilise l'intégration, micro et sourdine sont ajoutés dans les premières cases libres. Une seule modification annulable.
    /// </summary>
    /// <returns>Résultat, avec le message à afficher.</returns>
    public OpResult InstallDiscordButtons()
    {
        string message = "";
        var result = Edit(DiscordButtonsLabel, config =>
        {
            int converted = 0;
            foreach (var b in EveryButton(config))
                foreach (var k in DiscordKeys)
                {
                    if (!IsDiscordHotkey(b, k.Hotkey, k.OldLabel)) continue;
                    b.Actions = new List<DeckAction> { new() { Type = DiscordType, Value = k.Command } };
                    b.Label = k.Label;
                    converted++;
                    break;
                }
            if (converted > 0)
            {
                message = converted == 1 ? Loc.T("1 touche du deck agit maintenant directement sur Discord.") : Loc.F($"{converted} touches du deck agissent maintenant directement sur Discord.");
                return OpResult.Success();
            }
            if (AllActions(EveryButton(config)).Any(a => a.Type == DiscordType)) return OpResult.Fail(Loc.T("Le deck a déjà ses touches Discord"));
            var profile = ActiveProfile;
            int page = profile.Pages.FindIndex(p => !p.Hidden && !p.IsWeb);
            if (page < 0) return OpResult.Fail(Loc.T("Aucune page visible où ajouter les touches"));
            var place = new Place(profile.Name, page);
            foreach (var k in DiscordKeys)
                Put(profile.Pages[page].Buttons, FirstEmptyIndex(place), new DeckButton
                {
                    Label = k.Label, Icon = k.Icon, Color = "#4752C4", Actions = new List<DeckAction> { new() { Type = DiscordType, Value = k.Command } },
                });
            message = Loc.F($"Micro et sourdine ajoutés sur la page « {profile.Pages[page].Name} ».");
            return OpResult.Success();
        });
        return result.Ok ? result with { Message = message } : result;
    }
}
