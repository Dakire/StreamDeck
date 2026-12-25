using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

// Sélection multiple (AUDIT-3 2.1, décision Q5) : bouton « Sélectionner » du mode édition (chaque toucher ajoute ou retire un bouton) et Ctrl / Maj + clic.
// Les opérations groupées passent par le document : une seule étape d'annulation chacune, avec un libellé qui dit combien de boutons.
public partial class EditorViewModel
{
    readonly SortedSet<int> _multi = new();
    Place? _multiPlace;

    /// <summary>Mode « Sélectionner » : un toucher sur un bouton l'ajoute à la sélection ou l'en retire, au lieu de le choisir seul.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MultiSelectLabel))] bool _isMultiSelect;

    /// <summary>Index des boutons sélectionnés dans la grille affichée, dans l'ordre de la grille.</summary>
    public IReadOnlyCollection<int> MultiSelection => _multi;
    /// <summary>Nombre de boutons sélectionnés.</summary>
    public int MultiCount => _multi.Count;
    /// <summary>true si au moins un bouton est sélectionné (les actions groupées sont utilisables).</summary>
    public bool HasMultiSelection => _multi.Count > 0;
    /// <summary>Texte de la barre de sélection : « 3 boutons sélectionnés ».</summary>
    public string MultiSelectionText => _multi.Count switch
    {
        0 => Loc.T("Touche les boutons à sélectionner"),
        1 => Loc.T("1 bouton sélectionné"),
        var n => Loc.F($"{n} boutons sélectionnés"),
    };
    /// <summary>Libellé du bouton du mode édition.</summary>
    public string MultiSelectLabel => IsMultiSelect ? Loc.T("Fin de la sélection") : Loc.T("Sélectionner");

    /// <summary>true si ce bouton fait partie de la sélection multiple.</summary>
    public bool IsInMultiSelection(int index) => _multi.Contains(index);

    /// <summary>Ajoute le bouton à la sélection ou l'en retire (une case vide est ignorée). Hors du mode « Sélectionner » (Ctrl + clic), le bouton déjà choisi seul rejoint la sélection.</summary>
    public void ToggleInSelection(int index)
    {
        SyncMultiPlace();
        if (_doc.Get(Place, index) == null) return;
        if (!IsMultiSelect && _multi.Count == 0 && _selectedIndex >= 0 && _selectedIndex != index && _doc.Get(Place, _selectedIndex) != null) _multi.Add(_selectedIndex);
        if (!_multi.Remove(index)) _multi.Add(index);
        NotifyMulti();
    }

    /// <summary>Vide la sélection multiple (le mode « Sélectionner » reste tel quel).</summary>
    public void ClearMultiSelection()
    {
        if (_multi.Count == 0) return;
        _multi.Clear();
        NotifyMulti();
    }

    [RelayCommand] void ToggleMultiSelect() => IsMultiSelect = !IsMultiSelect;

    partial void OnIsMultiSelectChanged(bool value)
    {
        SyncMultiPlace();
        if (!value) _multi.Clear();
        else if (_selectedIndex >= 0 && _doc.Get(Place, _selectedIndex) != null) _multi.Add(_selectedIndex);
        NotifyMulti();
    }

    /// <summary>Une autre grille (page, dossier, profil) : la sélection ne la suit pas.</summary>
    void SyncMultiPlace()
    {
        if (_multiPlace != null && _multiPlace.Equals(Place)) return;
        _multiPlace = Place;
        if (_multi.Count > 0) { _multi.Clear(); NotifyMulti(); }
    }

    void NotifyMulti()
    {
        OnPropertyChanged(nameof(MultiCount));
        OnPropertyChanged(nameof(HasMultiSelection));
        OnPropertyChanged(nameof(MultiSelectionText));
        DeleteMultiCommand.NotifyCanExecuteChanged();
        DuplicateMultiCommand.NotifyCanExecuteChanged();
        CopyMultiCommand.NotifyCanExecuteChanged();
        SelectionChanged?.Invoke();
    }

    /// <summary>Après une opération : la sélection garde les boutons qui existent encore à ces places.</summary>
    void AfterGroupOp(IEnumerable<int>? keep = null)
    {
        _multi.Clear();
        if (keep != null) foreach (var i in keep.Where(i => _doc.Get(Place, i) != null)) _multi.Add(i);
        RefreshSlots();
        NotifyHistory();
        NotifyMulti();
    }

    [RelayCommand(CanExecute = nameof(HasMultiSelection))]
    void DeleteMulti()
    {
        SyncMultiPlace();
        int n = _multi.Count;
        if (!_doc.ClearButtons(Place, _multi).Ok) return;
        AfterGroupOp();
        SelectIndex(-1);
        Notifier.Success(n == 1 ? Loc.T("1 bouton supprimé") : Loc.F($"{n} boutons supprimés"), Loc.T("Annuler"), () => _doc.Undo());
    }

    [RelayCommand(CanExecute = nameof(HasMultiSelection))]
    void DuplicateMulti()
    {
        SyncMultiPlace();
        int n = _multi.Count;
        var before = _multi.ToList();
        if (!_doc.DuplicateButtons(Place, _multi).Ok) return;
        AfterGroupOp(before);
        Notifier.Success(n == 1 ? Loc.T("1 bouton dupliqué") : Loc.F($"{n} boutons dupliqués"), Loc.T("Annuler"), () => _doc.Undo());
    }

    [RelayCommand(CanExecute = nameof(HasMultiSelection))]
    void CopyMulti()
    {
        SyncMultiPlace();
        if (!_doc.CopyButtons(Place, _multi)) return;
        NotifyHistory();
        Notifier.Info(_multi.Count == 1 ? Loc.T("1 bouton copié") : Loc.F($"{_multi.Count} boutons copiés : « Coller » les pose à partir de la case choisie"));
    }

    /// <summary>Donne cette couleur à tous les boutons sélectionnés (une étape d'annulation).</summary>
    public void RecolorMulti(string color)
    {
        SyncMultiPlace();
        int n = _multi.Count;
        var before = _multi.ToList();
        if (!_doc.RecolorButtons(Place, _multi, color).Ok) return;
        AfterGroupOp(before);
        Properties.Show(_selectedIndex >= 0 ? Place : null, _selectedIndex);
        Notifier.Success(n == 1 ? Loc.T("Couleur changée") : Loc.F($"Couleur de {n} boutons changée"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Envoie les boutons sélectionnés vers une autre grille, dans ses premières cases libres.</summary>
    public void MoveMultiTo(Place destination, string destinationName)
    {
        SyncMultiPlace();
        int n = _multi.Count;
        var r = _doc.MoveButtonsTo(Place, _multi, destination);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Déplacement impossible")); return; }
        AfterGroupOp();
        SelectIndex(-1);
        Notifier.Success(n == 1 ? Loc.F($"1 bouton déplacé vers « {destinationName} »") : Loc.F($"{n} boutons déplacés vers « {destinationName} »"), Loc.T("Annuler"), () => _doc.Undo());
    }
}
