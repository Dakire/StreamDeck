using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

// Annuler / rétablir et opérations sur la case sélectionnée : copier, supprimer, déplacer, enregistrer.
public sealed partial class EditorViewModel
{
    // ---------- historique ----------
    [RelayCommand] void Undo()
    {
        Properties.Flush();
        var label = _doc.UndoLabel;
        if (_doc.Undo()) Notifier.Info(Loc.F($"Annulé : {label}"));
    }

    [RelayCommand] void Redo()
    {
        Properties.Flush();
        var label = _doc.RedoLabel;
        if (_doc.Redo()) Notifier.Info(Loc.F($"Rétabli : {label}"));
    }

    // ---------- opérations sur la sélection ----------
    bool NeedSelection(string what)
    {
        Properties.Flush();   // l'opération porte sur le bouton tel qu'il est saisi
        if (_selectedIndex >= 0) return true;
        Notifier.Info(Loc.F($"Sélectionne d'abord une case pour {what}"));
        return false;
    }

    [RelayCommand]
    void Copy()
    {
        if (!NeedSelection(Loc.T("la copier"))) return;
        if (_doc.Copy(Place, _selectedIndex)) { Notifier.Info(Loc.T("Copié")); NotifyHistory(); Properties.Show(Place, _selectedIndex); }
        else Notifier.Info(Loc.T("Cette case est vide : rien à copier"));
    }

    [RelayCommand]
    void Cut()
    {
        if (!NeedSelection(Loc.T("la couper"))) return;
        var r = _doc.Cut(Place, _selectedIndex);
        if (r.Ok) Notifier.Success(Loc.T("Coupé : colle-le dans une autre case"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Info(Loc.T("Cette case est vide : rien à couper"));
    }

    [RelayCommand]
    void Paste()
    {
        Properties.Flush();
        if (!_doc.HasClipboard) { Notifier.Info(Loc.T("Le presse-papiers est vide : copie d'abord un bouton")); return; }
        int target = TargetIndex();
        bool replacing = _doc.Get(Place, target) != null;
        var r = _doc.Paste(Place, target);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Collage impossible")); return; }
        SelectIndex(target);
        Notifier.Success(replacing ? Loc.T("Collé (case remplacée)") : Loc.T("Collé"), replacing ? Loc.T("Annuler") : null, replacing ? () => _doc.Undo() : null);
    }

    [RelayCommand]
    void Duplicate()
    {
        if (!NeedSelection(Loc.T("la dupliquer"))) return;
        var r = _doc.Duplicate(Place, _selectedIndex);
        if (!r.Ok) { Notifier.Info(Loc.T("Cette case est vide : rien à dupliquer")); return; }
        SelectIndex(r.Index);
        Notifier.Success(Loc.T("Bouton dupliqué"));
    }

    /// <summary>
    /// Supprime le bouton sélectionné, sans confirmation : l'opération est annulable et le bandeau propose « Annuler » (AUDIT-3 2.2).
    /// </summary>
    [RelayCommand]
    public void DeleteSelection()
    {
        if (!NeedSelection(Loc.T("la supprimer"))) return;
        var b = _doc.Get(Place, _selectedIndex);
        if (b == null) { Notifier.Info(Loc.T("Cette case est déjà vide")); return; }
        int count = b.IsFolder ? DeckDocument.AllButtons(b.Children ?? new()).Count() : 0;
        int idx = _selectedIndex;
        var r = _doc.ClearButton(Place, idx);
        if (!r.Ok) return;
        SelectIndex(idx);
        Notifier.Success(DeletedText(b.IsFolder ? Loc.T("Dossier") : Loc.T("Bouton"), b.Label, count), Loc.T("Annuler"), () => _doc.Undo());
        _shell.FocusSlot(idx);
    }

    /// <summary>Texte du bandeau après une suppression : « Dossier « Jeux » supprimé, avec 3 boutons ».</summary>
    internal static string DeletedText(string what, string name, int buttons)
    {
        var text = string.IsNullOrWhiteSpace(name) ? Loc.F($"{what} supprimé") : Loc.F($"{what} « {name} » supprimé");
        if (what == Loc.T("Page")) text = text.Replace(Loc.T("supprimé"), Loc.T("supprimée"), StringComparison.Ordinal);
        return buttons switch { 0 => text, 1 => text + Loc.T(", avec 1 bouton"), _ => Loc.F($"{text}, avec {buttons} boutons") };
    }

    /// <summary>Crée un dossier dans la case sélectionnée, ou dans la première case libre.</summary>
    public void CreateFolderHere()
    {
        int target = TargetIndex();
        if (_doc.Get(Place, target) != null) { Notifier.Info(Loc.T("Choisis une case vide pour créer un dossier")); return; }
        var r = _doc.CreateFolder(Place, target);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Création impossible")); return; }
        SelectIndex(target);
        Notifier.Success(Loc.T("Dossier créé : double-clique pour l'ouvrir"));
        _shell.FocusTitle();
    }

    [RelayCommand] void NewFolder() => CreateFolderHere();

    [RelayCommand]
    void ResetButton()
    {
        if (!NeedSelection(Loc.T("la réinitialiser"))) return;
        Properties.ResetAppearance();
    }

    /// <summary>
    /// Valide la saisie en cours et enregistre sur le disque sans attendre. Ouvert depuis le deck, referme l'éditeur : le bouton est prêt.
    /// </summary>
    [RelayCommand]
    public void SaveButton()
    {
        Properties.Flush();
        Properties.MarkSaved();
        _persistence.Flush();
        if (QuickEdit) _shell.Close();
        else Notifier.Success(Loc.T("Modifications enregistrées"));
    }

    /// <summary>
    /// Annule ce qui a été fait sur la case depuis son ouverture (saisie en cours comprise) : le bouton retrouve son état d'origine,
    /// ou la case redevient vide si le bouton vient d'y être créé. Ouvert depuis le deck, referme l'éditeur.
    /// </summary>
    [RelayCommand]
    public void CancelButton()
    {
        bool reverted = Properties.RevertToBaseline();
        if (QuickEdit) _shell.Close();
        else if (reverted) Notifier.Info(Loc.T("Modifications annulées"));
    }

    [RelayCommand] void RenameButton() { if (NeedSelection(Loc.T("modifier son titre"))) _shell.FocusTitle(); }
    [RelayCommand] void ShowProperties() { if (NeedSelection(Loc.T("voir ses propriétés"))) _shell.FocusProperties(); }

    /// <summary>
    /// Sélectionne la case voisine (flèches du clavier) sans rien déplacer ; sans sélection, la première case. Au bord de la grille, rien ne change.
    /// </summary>
    public void SelectNeighbor(int dx, int dy)
    {
        Properties.Flush();
        if (_selectedIndex < 0) { SelectIndex(0); _shell.FocusSlot(0); return; }
        int pos = _selectedIndex + Offset;
        int col = pos % Columns + dx, row = pos / Columns + dy;
        if (col < 0 || col >= Columns || row < 0 || row >= Rows) return;
        int target = row * Columns + col - Offset;
        if (target < 0) return;   // case « retour » d'un dossier
        SelectIndex(target);
        _shell.FocusSlot(target);
    }

    /// <summary>Échange la case sélectionnée avec sa voisine (Alt + flèches, ou menu Déplacer).</summary>
    public void MoveSelection(int dx, int dy)
    {
        if (_selectedIndex < 0) return;
        Properties.Flush();
        int pos = _selectedIndex + Offset;
        int col = pos % Columns, row = pos / Columns;
        int ncol = col + dx, nrow = row + dy;
        if (ncol < 0 || ncol >= Columns || nrow < 0 || nrow >= Rows) { Notifier.Info(Loc.T("Bord de la grille atteint")); return; }
        int target = nrow * Columns + ncol - Offset;
        if (target < 0) return;
        if (_doc.Get(Place, _selectedIndex) == null) return;
        var r = _doc.MoveButton(Place, _selectedIndex, Place, target);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Déplacement impossible")); return; }
        SelectIndex(target);
        _shell.FocusSlot(target);
    }
}
