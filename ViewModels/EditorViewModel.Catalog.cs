using System.Linq;

namespace StreamDak.ViewModels;

// Ajout d'actions du catalogue dans la grille.
public sealed partial class EditorViewModel
{
    /// <summary>true pour la catégorie d'une intégration (ou de plusieurs) dont aucune n'est activée.</summary>
    bool IsInactiveCategory(string category)
    {
        var owners = _integrations.Integrations.Where(i => i.Category == category).ToList();
        return owners.Count > 0 && !owners.Any(i => _integrations.IsEnabled(i.Id));
    }

    /// <summary>Ajoute une action du catalogue dans la case visée, sinon sélectionnée, sinon la première libre.</summary>
    public void AddCatalogAction(CatalogAction action, int? targetIndex = null)
    {
        if (Profile.Pages[_page].IsWeb) { Notifier.Info(Loc.T("Cette page affiche une page web : remets-la en grille (Page › Afficher une grille de boutons) pour y ajouter des boutons")); return; }
        Properties.Flush();
        int target = targetIndex ?? (_selectedIndex >= 0 && _doc.Get(Place, _selectedIndex) == null ? _selectedIndex : FirstFree());
        bool replacing = _doc.Get(Place, target) != null;
        var button = action.CreateButton();
        var r = _doc.PutButton(Place, target, button, Loc.F($"Ajouter « {action.Name} »"));
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Ajout impossible")); return; }
        _doc.AddRecent(action.Id);
        SelectIndex(target);
        var errors = ActionValidator.Validate(button, _doc.Config, Profile).Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0)
        {
            // L'action doit être complétée (raccourci, chemin…) : on amène l'utilisateur sur le champ à remplir
            Notifier.Info(Loc.F($"« {action.Name} » ajouté : complète ses réglages sous la grille"));
            _shell.FocusProperties();
        }
        else if (_integrations.CatalogStatus(action.Actions) is { } status)
            // Intégration pas prête : le bouton est posé, et le bandeau mène à son réglage en un geste (AUDIT-3 2.5)
            Notifier.Info(Loc.F($"« {action.Name} » ajouté. Son intégration est {status.ToLowerInvariant()} : il marchera une fois réglée"), Loc.T("Paramètres"), () => _windows.OpenSettings("integrations"));
        else Notifier.Success(Loc.F($"« {action.Name} » ajouté"), replacing ? Loc.T("Annuler") : null, replacing ? () => _doc.Undo() : null);
    }

    /// <summary>Entrée dans la recherche du catalogue : ajoute la première action trouvée à la case visée et vide la recherche.</summary>
    public void AddFirstCatalogResult()
    {
        var first = Catalog.Sections.SelectMany(s => s.Items).FirstOrDefault();
        if (first == null || !Catalog.IsSearching) return;
        AddCatalogAction(first.Action);
        Catalog.Search = "";
    }

    /// <summary>Comme <see cref="AddCatalogAction"/>, d'après l'identifiant du catalogue.</summary>
    public void AddCatalogActionById(string id, int? targetIndex = null)
    {
        if (ActionCatalog.Find(id) is { } a) AddCatalogAction(a, targetIndex);
    }
}
