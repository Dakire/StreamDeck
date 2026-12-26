using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Actions;
using StreamDak.Integrations;

namespace StreamDak.ViewModels;

/// <summary>Ce qu'on fait glisser : une case de la grille ou une entrée du catalogue.</summary>
public sealed record DragPayload(Place? Source, int SourceIndex, string? CatalogId)
{
    /// <summary>true si l'élément glissé vient du catalogue (sinon d'une case de la grille).</summary>
    public bool IsCatalog => CatalogId != null;
}

/// <summary>Effet d'un glisser-déposer sur la case survolée (indiqué pendant le survol, appliqué au dépôt).</summary>
public enum DropKind
{
    /// <summary>Dépôt impossible ici.</summary>
    None,
    /// <summary>Déplace le bouton dans une case vide.</summary>
    Move,
    /// <summary>Copie le bouton (Ctrl enfoncé) dans une case vide.</summary>
    Copy,
    /// <summary>Échange les deux boutons.</summary>
    Swap,
    /// <summary>Range le bouton dans le dossier survolé.</summary>
    IntoFolder,
    /// <summary>Sort le bouton du dossier courant (case « retour »).</summary>
    ToParent,
    /// <summary>Remplace le bouton par l'action du catalogue.</summary>
    Replace,
}

/// <summary>
/// État de l'éditeur : profil, page et dossier en cours de modification, grille, sélection, presse-papiers,
/// glisser-déposer et menus contextuels. Toute modification passe par le <see cref="DeckDocument"/> partagé.
/// </summary>
public sealed partial class EditorViewModel : ObservableObject, IDisposable
{
    /// <summary>Formats de grille proposés (le format « Automatique » suit l'écran du deck).</summary>
    public static readonly FormatChoice[] FormatPresets =
    {
        new(Loc.T("Automatique (selon l'écran)"), 0, 0),
        new(Loc.T("3 × 2 · 6 touches"), 3, 2),
        new(Loc.T("5 × 3 · 15 touches"), 5, 3),
        new(Loc.T("6 × 3 · 18 touches"), 6, 3),
        new(Loc.T("5 × 4 · 20 touches"), 5, 4),
        new(Loc.T("8 × 4 · 32 touches"), 8, 4),
    };

    readonly DeckDocument _doc;
    readonly DisplayService _displays;
    readonly GridState _grid;
    readonly IAppWindows _windows;
    readonly PlatformServices _platform;
    readonly IEditorShell _shell;
    readonly ConfigPersistence _persistence;
    readonly IntegrationManager _integrations;
    readonly List<int> _folder = new();
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    string _profile;
    int _page;
    int _selectedIndex = -1;
    bool _suppressSelection;
    bool _refreshingLists;
    Notice? _toast;

    /// <summary>Cases de la grille affichée (avec la case « retour » dans un dossier).</summary>
    public ObservableCollection<SlotViewModel> Slots { get; } = new();
    /// <summary>Onglets des pages du profil affiché.</summary>
    public ObservableCollection<PageTabViewModel> Pages { get; } = new();
    /// <summary>Fil d'Ariane : profil, page, dossiers ouverts.</summary>
    public ObservableCollection<CrumbViewModel> Crumbs { get; } = new();
    /// <summary>Profils de la liste déroulante.</summary>
    public ObservableCollection<ProfileItemViewModel> Profiles { get; } = new();
    /// <summary>Formats de grille proposés pour le profil.</summary>
    public ObservableCollection<FormatChoice> Formats { get; } = new();
    /// <summary>Écrans proposés pour le deck.</summary>
    public ObservableCollection<ScreenChoice> Screens { get; } = new();

    /// <summary>Catalogue d'actions (panneau de gauche).</summary>
    public CatalogViewModel Catalog { get; }
    /// <summary>Propriétés de la case sélectionnée (panneau de droite).</summary>
    public PropertiesViewModel Properties { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(GridMaxWidth))] int _columns = 5;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GridMaxHeight))] int _rows = 3;
    [ObservableProperty] SlotViewModel? _selectedSlot;
    [ObservableProperty] PageTabViewModel? _selectedPage;
    [ObservableProperty] ProfileItemViewModel? _selectedProfile;
    [ObservableProperty] FormatChoice? _selectedFormat;
    [ObservableProperty] ScreenChoice? _selectedScreen;
    [ObservableProperty] string _deviceText = "";
    [ObservableProperty] bool _deviceConnected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOverflow))] string _overflowText = "";
    [ObservableProperty] bool _isActiveProfile;
    [ObservableProperty] string _appMatchText = "";
    [ObservableProperty] bool _inFolder;
    /// <summary>true quand l'éditeur a été ouvert depuis le deck (clic droit, appui long) sur une seule case : « Enregistrer » et « Annuler » referment la fenêtre.</summary>
    [ObservableProperty] bool _quickEdit;

    // toast
    [ObservableProperty] bool _toastVisible;
    [ObservableProperty] string _toastText = "";
    [ObservableProperty] string? _toastActionText;
    [ObservableProperty] NoticeKind _toastKind;

    /// <summary>Taille maximale de la grille à l'écran : les cases ne grossissent pas indéfiniment sur un grand écran.</summary>
    public double GridMaxWidth => Columns * 180 + 24;
    /// <summary>Hauteur maximale de la grille (le reste défile).</summary>
    public double GridMaxHeight => Rows * 180 + 24;
    /// <summary>true si des boutons dépassent la capacité de la grille (sous-pages sur le deck).</summary>
    public bool HasOverflow => OverflowText.Length > 0;

    /// <summary>true s'il y a une modification à annuler.</summary>
    public bool CanUndo => _doc.CanUndo;
    /// <summary>true s'il y a une modification à rétablir.</summary>
    public bool CanRedo => _doc.CanRedo;
    /// <summary>Info-bulle d'« Annuler » : ce qui sera défait.</summary>
    public string UndoTooltip => _doc.CanUndo ? Loc.F($"Annuler : {_doc.UndoLabel} (Ctrl+Z)") : Loc.T("Rien à annuler");
    /// <summary>Info-bulle de « Rétablir » : ce qui sera refait.</summary>
    public string RedoTooltip => _doc.CanRedo ? Loc.F($"Rétablir : {_doc.RedoLabel} (Ctrl+Y)") : Loc.T("Rien à rétablir");
    /// <summary>true si une case est sélectionnée.</summary>
    public bool HasSelection => _selectedIndex >= 0;
    /// <summary>true si le presse-papiers interne contient un bouton.</summary>
    public bool CanPasteHere => _doc.HasClipboard;

    /// <summary>Emplacement affiché : profil, page, dossiers ouverts.</summary>
    public Place Place => new(_profile, _page, _folder.ToArray());
    DeckProfile Profile => _doc.FindProfile(_profile) ?? _doc.ActiveProfile;
    int Offset => _folder.Count > 0 ? 1 : 0;

    /// <summary>Éditeur sur le document partagé ; <paramref name="shell"/> fournit dialogues et focus.</summary>
    public EditorViewModel(IEditorShell shell, DeckDocument doc, DisplayService displays, GridState grid, IAppWindows windows, PlatformServices platform, IntegrationManager integrations, ConfigPersistence persistence)
    {
        _persistence = persistence;
        _platform = platform;
        _shell = shell;
        _doc = doc;
        _displays = displays;
        _grid = grid;
        _windows = windows;
        _profile = _doc.ActiveProfile.Name;
        _integrations = integrations;
        Catalog = new CatalogViewModel(_doc, a => integrations.CatalogStatus(a.Actions), IsInactiveCategory) { Choose = a => AddCatalogAction(a) };
        Properties = new PropertiesViewModel(_doc, this, shell, platform.Windows, integrations, platform.Audio);

        _doc.Changed += OnDocumentChanged;
        Notifier.Posted += OnNotice;
        _displays.Changed += RefreshDevices;
        _toastTimer.Tick += (_, _) => DismissToast();

        RefreshAll();
    }

    /// <summary>Se désabonne du document, des messages et des écrans (fermeture de la fenêtre).</summary>
    public void Dispose()
    {
        _doc.Changed -= OnDocumentChanged;
        Notifier.Posted -= OnNotice;
        _displays.Changed -= RefreshDevices;
        _toastTimer.Stop();
    }

    // ---------- navigation ----------

    /// <summary>
    /// Se place sur un emplacement donné (appelé quand le deck demande à modifier un bouton). <paramref name="quick"/> : ouverture directe
    /// sur cette case, le focus va au titre (bouton) ou à la recherche d'actions (case vide) pour modifier ou créer sans étape intermédiaire.
    /// <paramref name="addCatalogId"/> : action du catalogue à poser aussitôt dans la case (modèle du deck qui demande des réglages).
    /// </summary>
    public void GoTo(Place? place, int index, bool quick = false, string? addCatalogId = null)
    {
        Properties.Flush();
        Properties.BeginSession();
        QuickEdit = false;
        if (place != null && _doc.FindProfile(place.Profile) != null)
        {
            _profile = _doc.FindProfile(place.Profile)!.Name;
            _page = Math.Clamp(place.Page, 0, Profile.Pages.Count - 1);
            _folder.Clear();
            foreach (var i in place.Path) _folder.Add(i);
            ValidatePlace();
            _selectedIndex = index;
        }
        RefreshAll();
        SelectIndex(_selectedIndex);
        QuickEdit = quick && _selectedIndex >= 0;
        if (!QuickEdit) _shell.FocusSlot(_selectedIndex);
        else if (_doc.Get(Place, _selectedIndex) == null) _shell.FocusCatalogSearch();
        else _shell.FocusTitle();
        // Modèle du deck à compléter : posé après l'ouverture, donc « Annuler » rend la case vide
        if (addCatalogId != null && quick && _selectedIndex >= 0) AddCatalogActionById(addCatalogId, _selectedIndex);
    }

    void ValidatePlace()
    {
        var profile = _doc.FindProfile(_profile) ?? _doc.ActiveProfile;
        _profile = profile.Name;
        _page = Math.Clamp(_page, 0, profile.Pages.Count - 1);
        // garde le plus long préfixe de chemin qui existe encore
        var place = new Place(_profile, _page);
        int keep = 0;
        foreach (var i in _folder)
        {
            var next = place.Enter(i);
            if (_doc.Container(next) == null) break;
            place = next; keep++;
        }
        if (keep < _folder.Count) { _folder.RemoveRange(keep, _folder.Count - keep); _selectedIndex = -1; }
    }

    void SwitchProfile(string name)
    {
        if (string.Equals(name, _profile, StringComparison.OrdinalIgnoreCase)) return;
        _profile = name; _page = 0; _folder.Clear(); _selectedIndex = -1; QuickEdit = false;
        RefreshAll();
        SelectIndex(-1);
    }

    void SwitchPage(int index)
    {
        if (index == _page && _folder.Count == 0) return;
        _page = index; _folder.Clear(); _selectedIndex = -1; QuickEdit = false;
        RefreshAll();
        SelectIndex(-1);
    }

    /// <summary>Ouvre le dossier sélectionné (Entrée, double-clic).</summary>
    public void OpenSelectedFolder()
    {
        if (_selectedIndex < 0 || _doc.Get(Place, _selectedIndex) is not { IsFolder: true }) return;
        _folder.Add(_selectedIndex);
        _selectedIndex = -1; QuickEdit = false;
        RefreshAll();
        SelectIndex(-1);
        _shell.FocusSlot(-1);
    }

    /// <summary>Remonte d'un dossier en sélectionnant celui qu'on quitte (Retour arrière).</summary>
    [RelayCommand]
    public void GoUp()
    {
        if (_folder.Count == 0) return;
        int from = _folder[^1];
        _folder.RemoveAt(_folder.Count - 1);
        _selectedIndex = from;
        RefreshAll();
        SelectIndex(from);
        _shell.FocusSlot(from);
    }

    void GoToDepth(int depth)
    {
        if (depth >= _folder.Count) return;
        int from = _folder[depth];
        _folder.RemoveRange(depth, _folder.Count - depth);
        _selectedIndex = from;
        RefreshAll();
        SelectIndex(from);
    }

    // ---------- sélection ----------

    partial void OnSelectedSlotChanged(SlotViewModel? value)
    {
        if (_suppressSelection) return;
        QuickEdit = false;
        _selectedIndex = value is { IsBack: false } ? value.Index : -1;
        Properties.Show(_selectedIndex >= 0 ? Place : null, _selectedIndex);
        OnPropertyChanged(nameof(HasSelection));
    }

    /// <summary>Sélectionne une case (index de liste, -1 : aucune) et met à jour les propriétés.</summary>
    public void SelectIndex(int index)
    {
        SyncMultiPlace();
        _selectedIndex = index;
        try { SelectIndexCore(index); }
        finally { SelectionChanged?.Invoke(); }
    }

    /// <summary>Index de la case sélectionnée dans la grille affichée, ou -1.</summary>
    public int SelectedIndex => _selectedIndex;

    /// <summary>La sélection a changé (case choisie, désélection) : le deck met en évidence la touche correspondante.</summary>
    public event Action? SelectionChanged;

    void SelectIndexCore(int index)
    {
        var slot = index >= 0 ? Slots.FirstOrDefault(s => !s.IsBack && s.Index == index) : null;
        if (index >= 0 && slot == null) { RefreshSlots(); slot = Slots.FirstOrDefault(s => !s.IsBack && s.Index == index); }
        _suppressSelection = true;
        SelectedSlot = slot;
        _suppressSelection = false;
        Properties.Show(slot != null ? Place : null, slot != null ? index : -1);
        OnPropertyChanged(nameof(HasSelection));
    }

    partial void OnSelectedProfileChanged(ProfileItemViewModel? value)
    {
        if (_refreshingLists || value == null) return;
        SwitchProfile(value.Name);
    }

    partial void OnSelectedPageChanged(PageTabViewModel? value)
    {
        if (_refreshingLists || value == null) return;
        SwitchPage(value.Index);
    }

    partial void OnSelectedFormatChanged(FormatChoice? value)
    {
        if (_refreshingLists || value == null) return;
        _doc.SetProfileLayout(_profile, value.Columns, value.Rows);
    }

    partial void OnSelectedScreenChanged(ScreenChoice? value)
    {
        if (_refreshingLists || value == null || value.IsCurrent(_doc.Config)) return;
        _doc.UpdateSettings(value.ApplyTo, Loc.T("Écran du deck"));
    }

    /// <summary>Première case libre de la grille courante (au-delà du contenu si besoin).</summary>
    int FirstFree() => _doc.FirstEmptyIndex(Place);

    /// <summary>Case visée par une commande : la sélection, sinon la première case libre.</summary>
    int TargetIndex() => _selectedIndex >= 0 ? _selectedIndex : FirstFree();

    // ---------- notifications (toast) ----------

    void OnNotice(Notice n)
    {
        _toast = n;
        ToastText = n.Message;
        ToastKind = n.Kind;
        ToastActionText = n.ActionText;
        ToastVisible = true;
        _toastTimer.Interval = TimeSpan.FromSeconds(n.Kind == NoticeKind.Error ? 10 : n.ActionText != null ? 8 : 4);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    [RelayCommand]
    void DismissToast()
    {
        _toastTimer.Stop();
        ToastVisible = false;
        _toast = null;
    }

    [RelayCommand]
    void ToastAction()
    {
        var a = _toast?.Action;
        DismissToast();
        a?.Invoke();
    }
}
