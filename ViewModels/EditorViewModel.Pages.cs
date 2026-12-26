using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

// Pages du profil affiché : ajout, nom, page web, badge, ordre, suppression.
public sealed partial class EditorViewModel
{
    [RelayCommand]
    async System.Threading.Tasks.Task AddPage()
    {
        var name = await _shell.PromptAsync(Loc.T("Nouvelle page"), Loc.T("Nom de la page"), Loc.F($"Page {Profile.Pages.Count + 1}"), Loc.T("Créer"));
        if (name == null) return;
        var r = _doc.AddPage(_profile, name);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Création impossible")); return; }
        SwitchPage(r.Index);
        Notifier.Success(Loc.T("Page ajoutée"));
    }

    /// <summary>Demande un nouveau nom de page.</summary>
    public async System.Threading.Tasks.Task RenamePageAsync(PageTabViewModel page)
    {
        var name = await _shell.PromptAsync(Loc.T("Renommer la page"), Loc.T("Nouveau nom"), page.Name, Loc.T("Renommer"));
        if (name == null) return;
        var r = _doc.RenamePage(_profile, page.Index, name);
        if (!r.Ok && r.Message != Loc.T("Nom inchangé")) Notifier.Error(r.Message ?? Loc.T("Renommage impossible"));
    }

    /// <summary>
    /// Demande l'adresse d'une page web et la fait afficher en plein cadre à la place de la grille (les boutons de la page sont conservés).
    /// Une saisie vide laisse la page telle quelle.
    /// </summary>
    public async System.Threading.Tasks.Task SetPageWebAsync(PageTabViewModel page)
    {
        var text = await _shell.PromptAsync(Loc.T("Page web"), Loc.T("Adresse de la page (https://…)"), page.Url ?? "https://", Loc.T("Afficher"));
        if (string.IsNullOrWhiteSpace(text)) return;
        var r = _doc.SetPageWeb(_profile, page.Index, text);
        if (r.Ok) Notifier.Success(Loc.T("La page affiche maintenant la page web"), Loc.T("Annuler"), () => _doc.Undo());
        else if (r.Message != Loc.T("Inchangé")) Notifier.Error(r.Message ?? Loc.T("Adresse refusée"));
    }

    /// <summary>Remet la page en grille de boutons (ses boutons réapparaissent).</summary>
    public void SetPageGrid(PageTabViewModel page)
    {
        var r = _doc.SetPageWeb(_profile, page.Index, null);
        if (r.Ok) Notifier.Success(Loc.T("Page remise en grille de boutons"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Duplique la page.</summary>
    public void DuplicatePage(PageTabViewModel page)
    {
        var r = _doc.DuplicatePage(_profile, page.Index);
        if (r.Ok) { SwitchPage(r.Index); Notifier.Success(Loc.T("Page dupliquée")); }
    }

    /// <summary>Masque ou affiche la page dans les onglets du deck.</summary>
    public void TogglePageHidden(PageTabViewModel page)
    {
        var r = _doc.SetPageHidden(_profile, page.Index, !page.Hidden);
        if (r.Ok) Notifier.Info(page.Hidden ? Loc.T("Page affichée dans les onglets du deck") : Loc.T("Page masquée : accessible par une action « Page »"));
    }

    /// <summary>Affiche ou masque le badge de notifications de la page web (annulable).</summary>
    public void TogglePageBadge(PageTabViewModel page)
    {
        var r = _doc.SetPageBadgeEnabled(_profile, page.Index, !page.BadgeEnabled);
        if (r.Ok) Notifier.Success(page.BadgeEnabled ? Loc.T("Badge de la page masqué") : Loc.T("Badge de la page affiché"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Règle l'interaction de la page web avec la souris et le doigt (annulable).</summary>
    public void SetPageWebInput(PageTabViewModel page, string mode)
    {
        var r = _doc.SetPageWebInput(_profile, page.Index, mode);
        if (r.Ok) Notifier.Success(Loc.T("Interaction : ") + WebInputModes.All.First(m => m.Mode == WebInputModes.Normalize(mode)).Label, Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Exclut la page web du total de non lus (pastille de la barre des tâches) ou l'y remet (annulable).</summary>
    public void TogglePageBadgeExcluded(PageTabViewModel page)
    {
        var r = _doc.SetPageBadgeExcluded(_profile, page.Index, !page.BadgeExcludeFromTotal);
        if (r.Ok) Notifier.Success(page.BadgeExcludeFromTotal ? Loc.T("Page reprise dans le total") : Loc.T("Page exclue du total"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Déplace la page de <paramref name="delta"/> rangs.</summary>
    public void MovePage(PageTabViewModel page, int delta)
    {
        var r = _doc.MovePage(_profile, page.Index, delta);
        if (r.Ok) { _page = r.Index; RefreshAll(); }
    }

    /// <summary>Supprime la page sans confirmation ; annulable depuis le bandeau (AUDIT-3 2.2).</summary>
    public System.Threading.Tasks.Task DeletePageAsync(PageTabViewModel page)
    {
        if (Profile.Pages.Count <= 1) { Notifier.Info(Loc.T("Un profil doit garder au moins une page")); return System.Threading.Tasks.Task.CompletedTask; }
        int n = DeckDocument.AllButtons(Profile.Pages[page.Index].Buttons).Count();
        var r = _doc.DeletePage(_profile, page.Index);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Suppression impossible")); return System.Threading.Tasks.Task.CompletedTask; }
        SwitchPage(Math.Min(_page, Profile.Pages.Count - 1));
        Notifier.Success(DeletedText(Loc.T("Page"), page.Name, n), Loc.T("Annuler"), () => _doc.Undo());
        return System.Threading.Tasks.Task.CompletedTask;
    }
}
