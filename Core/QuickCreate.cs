using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>
/// Création rapide d'un bouton depuis le deck : suggestions en un clic, recherche assistée dans le catalogue d'actions (natives,
/// applications cibles, intégrations) et contrôle de ce qui reste à compléter. Aucune écriture : le document reçoit le bouton fini.
/// </summary>
public static class QuickCreate
{
    /// <summary>Nombre de suggestions affichées sous la zone de recherche.</summary>
    public const int MaxSuggestions = 8;

    /// <summary>Actions les plus courantes (identifiants du catalogue), proposées tant qu'il n'y a pas assez d'actions récentes.</summary>
    public static readonly IReadOnlyList<string> Suggestions =
        ["key.hotkey", "app.launch", "web.url", "audio.mute", "media.playpause", "media.next", "auto.script", "nav.folder", "nav.page"];

    /// <summary>Suggestions avant toute saisie : récentes, favorites, puis les plus courantes ; sans doublon, au plus <paramref name="max"/>.</summary>
    public static IReadOnlyList<CatalogAction> Initial(DeckConfig config, int max = MaxSuggestions)
    {
        var result = new List<CatalogAction>();
        void Add(string id)
        {
            if (result.Count < max && ActionCatalog.Find(id) is { } action && !result.Contains(action)) result.Add(action);
        }
        foreach (var id in config.Recents.Concat(config.Favorites).Concat(Suggestions)) Add(id);
        return result;
    }

    /// <summary>Bouton neuf d'après un identifiant du catalogue, ou null s'il n'existe plus (extension retirée).</summary>
    public static DeckButton? CreateFromCatalog(string? catalogId) => ActionCatalog.Find(catalogId)?.CreateButton();

    /// <summary>
    /// Actions du catalogue qui répondent à une saisie, la plus proche d'abord : nom exact, début du nom, début d'un mot du nom,
    /// puis simple présence (nom, description, catégorie, mots-clés). « chrome » propose Chrome, « vol » propose Volume.
    /// Une saisie vide ne propose rien (l'appelant affiche alors favoris et récents).
    /// </summary>
    public static IReadOnlyList<CatalogAction> Rank(string? query, int max = MaxSuggestions, IEnumerable<CatalogAction>? source = null)
    {
        var folded = ActionCatalog.Fold(query ?? "").Trim();
        if (folded.Length == 0) return Array.Empty<CatalogAction>();
        return ActionCatalog.Search(query, source)
            .Select((a, order) => (Action: a, Score: Score(ActionCatalog.Fold(a.Name), folded), order))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Action.Name.Length)
            .ThenBy(x => x.order)
            .Take(Math.Max(1, max))
            .Select(x => x.Action)
            .ToList();
    }

    static int Score(string name, string query)
    {
        if (name == query) return 100;
        if (name.StartsWith(query, StringComparison.Ordinal)) return 80;
        if (name.Split(' ', ':', '-', '/').Any(w => w.StartsWith(query, StringComparison.Ordinal))) return 60;
        return name.Contains(query, StringComparison.Ordinal) ? 40 : 20;
    }

    /// <summary>true si le bouton créé doit encore être complété (raccourci, chemin, adresse…) : l'appelant ouvre alors l'éditeur sur sa case.</summary>
    public static bool NeedsSetup(DeckButton button, DeckConfig config, DeckProfile? profile) =>
        !button.IsFolder && ActionValidator.Validate(button, config, profile).Any(i => i.Severity == Severity.Error);
}
