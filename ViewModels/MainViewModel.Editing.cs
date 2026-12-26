using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

// Mode édition intégré au deck : un seul panneau à droite (ADR 0056), le catalogue d'actions pour une case vide, les réglages pour une touche.
// Le moteur est l'EditorViewModel (catalogue, sélection, brouillon, annuler / rétablir), sans sa fenêtre.
public partial class MainViewModel
{
    /// <summary>Éditeur intégré (catalogue, sélection, propriétés), non nul pendant le mode édition.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasEditor))] EditorViewModel? editor;

    /// <summary>Largeur du panneau d'édition, 0 hors mode édition.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PanelInset))] double catalogWidth;

    /// <summary>Largeur laissée à la poignée entre la grille et le panneau (0 hors mode édition, ou panneau posé sur la grille).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PanelInset), nameof(ShowHandle))] double handleSize;

    /// <summary>true dans une petite fenêtre : le panneau se pose sur la grille, et seulement quand une case est choisie.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PanelInset))] bool isPanelOverlay;
    /// <summary>true si le panneau est visible.</summary>
    [ObservableProperty] bool isPanelOpen;
    /// <summary>true si le dock a la place d'écrire le nom de ses commandes d'édition ; sinon leurs icônes seules.</summary>
    [ObservableProperty] bool isDockRoomy = true;
    /// <summary>true si le dock montre les points des sous-pages : en édition, un dock étroit garde la place pour les onglets.</summary>
    [ObservableProperty] bool showDots = true;

    /// <summary>true si la barre de sélection multiple a la place d'écrire le nom de ses commandes.</summary>
    [ObservableProperty] bool isSelectionBarRoomy = true;
    /// <summary>true si la poignée du panneau est utilisable.</summary>
    public bool ShowHandle => HandleSize > 0;

    /// <summary>Place prise par le panneau à droite : le dock, les messages et le menu se centrent dans le reste.</summary>
    public System.Windows.Thickness PanelInset => new(0, 0, IsPanelOverlay ? 0 : CatalogWidth + HandleSize, 0);

    /// <summary>true pendant le mode édition (les panneaux sont affichés).</summary>
    public bool HasEditor => Editor != null;

    /// <summary>Largeur de la zone de saisie de la poignée (DIP) : elle déborde sur les marges voisines, vides.</summary>
    public const double HandleThickness = 36;   // cible tactile minimale du mode édition (AGENTS.md)
    /// <summary>Place réelle entre la grille et le panneau (DIP).</summary>
    public const double HandleGap = 12;
    /// <summary>Largeur minimale du panneau (DIP).</summary>
    public const double MinCatalogWidth = 300;
    /// <summary>En dessous de cette largeur de fenêtre, le panneau se pose sur la grille au lieu de la réduire.</summary>
    public const double OverlayBelow = 800;

    // Largeur en cours de glissement (avant d'être écrite dans la configuration)
    double? _catalogLive;

    /// <summary>Glisse la poignée du panneau : <paramref name="delta"/> positif = plus large. Applique tout de suite, sans écrire la configuration.</summary>
    public void ResizeCatalog(double delta)
    {
        if (!IsEdit || IsPanelOverlay || _rawW <= 0) return;
        double start = _catalogLive ?? CatalogWidth;
        _catalogLive = Math.Clamp(start + delta, MinCatalogWidth, Math.Max(MinCatalogWidth, _rawW * 0.5));
        if (Math.Abs(_catalogLive.Value - CatalogWidth) < 6) return;   // la grille n'est reconstruite que de 6 DIP en 6
        ApplyPanelWidths();
        Rebuild(navigation: false);
    }

    /// <summary>Fin du glissement : la largeur est mémorisée (réglage, hors historique).</summary>
    public void CommitPanelSizes()
    {
        if (_catalogLive is not { } width) return;
        _catalogLive = null;
        _doc.UpdateSettings(c => c.CatalogWidth = Math.Round(width), Loc.T("Largeur du panneau"));
    }

    /// <summary>Referme le panneau posé sur la grille (petite fenêtre) : plus aucune case choisie.</summary>
    [RelayCommand] void ClosePanel() => Editor?.SelectIndex(-1);

    /// <summary>Panneau proportionnel à l'écran, borné pour garder des cibles tactiles confortables et une grille lisible.</summary>
    void ApplyPanelWidths()
    {
        IsPanelOverlay = IsEdit && _rawW > 0 && _rawW < OverlayBelow;
        if (IsPanelOverlay) { CatalogWidth = Math.Min(360, _rawW - 48); HandleSize = 0; }
        else if (IsEdit && _rawW > 0)
        {
            // Largeur choisie en glissant la poignée (mémorisée), sinon proportionnelle à la fenêtre
            CatalogWidth = Math.Clamp(_catalogLive ?? _doc.Config.CatalogWidth ?? Math.Clamp(_rawW * 0.29, 320, 420), MinCatalogWidth, Math.Max(MinCatalogWidth, _rawW * 0.5));
            HandleSize = HandleGap;
        }
        else CatalogWidth = HandleSize = 0;
        _w = _rawW - PanelInset.Right;
        _h = _rawH;
        IsDockRoomy = _w >= 760;
        ShowDots = !IsEdit || IsDockRoomy;
        IsSelectionBarRoomy = _w >= 1200;
        UpdatePanelOpen();
    }

    void UpdatePanelOpen() => IsPanelOpen = Editor is { } editor && (!IsPanelOverlay || (editor.SelectedIndex >= 0 && !editor.IsMultiSelect));

    partial void OnIsEditChanged(bool value)
    {
        StopTyping();   // la saisie au clavier d'un widget web et le mode édition se disputent l'activation de la fenêtre
        if (value)
        {
            if (Editor == null)
            {
                Editor = _editorFactory(_shell.EditorShell);
                Editor.SelectionChanged += ApplySelection;
                Editor.Properties.HotkeyProblem = _hotkeys.ProblemOf;
                Editor.Properties.Tester = button => _ = TestAsync(button);
            }
            _shell.SetEditing(true);
            _editCheckpoint = _doc.Checkpoint();
            Editor.GoTo(CurrentPlace, -1);
        }
        else
        {
            Dialog?.Abandon();   // une boîte ouverte ne survit pas à la fin de l'édition
            _editCheckpoint = null;
            EndDrag();
            if (Editor is { } e)
            {
                e.Properties.Flush();
                e.SelectionChanged -= ApplySelection;
                Editor = null;
                e.Dispose();
            }
            _shell.SetEditing(false);
        }
        ApplyPanelWidths();
        Rebuild();
    }

    /// <summary>Sélectionne une case dans le panneau de propriétés (un toucher sur une touche en mode édition).</summary>
    /// <summary>
    /// Toucher d'un bouton en mode édition : le choisit seul ; en mode « Sélectionner », ou avec Ctrl / Maj, l'ajoute à la sélection multiple ou l'en retire.
    /// </summary>
    void SelectTile(Place place, int index)
    {
        if (Editor is not { } editor) return;
        bool modifier = (System.Windows.Input.Keyboard.Modifiers & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)) != 0;
        if (editor.IsMultiSelect || modifier)
        {
            if (!editor.Place.Equals(place)) editor.GoTo(place, index);
            editor.ToggleInSelection(index);
            return;
        }
        editor.ClearMultiSelection();
        editor.GoTo(place, index);
    }

    /// <summary>« Couleur » de la barre de sélection : la palette des boutons, dans la feuille du deck.</summary>
    [RelayCommand]
    void ColorSelection()
    {
        if (Editor is not { HasMultiSelection: true } editor) return;
        var items = PropertiesViewModel.Palette
            .Select((color, i) => new MenuItemSpec(PropertiesViewModel.PaletteNames[i], () => editor.RecolorMulti(color), Wpf.Ui.Controls.SymbolRegular.Circle24)).ToList();
        OpenSpecMenu(Loc.F($"Couleur de {DeckDocument.Buttons(editor.MultiCount)}"), items);
    }

    /// <summary>« Déplacer vers… » de la barre de sélection : autres pages du profil, dossier parent, dossiers de la grille (hors sélection).</summary>
    [RelayCommand]
    void MoveSelection()
    {
        if (Editor is not { HasMultiSelection: true } editor) return;
        var here = editor.Place;
        var items = new System.Collections.Generic.List<MenuItemSpec>();
        if (here.Parent is { } parent) items.Add(new MenuItemSpec(Loc.T("Dossier parent"), () => editor.MoveMultiTo(parent, Loc.T("dossier parent")), Wpf.Ui.Controls.SymbolRegular.ArrowUp24));
        if (_doc.Container(here) is { } list)
            for (int i = 0; i < list.Count; i++)
                if (list[i] is { IsFolder: true } folder && !editor.IsInMultiSelection(i))
                {
                    var into = here.Enter(i);
                    var name = string.IsNullOrWhiteSpace(folder.Label) ? Loc.T("Dossier") : folder.Label;
                    items.Add(new MenuItemSpec(Loc.F($"Dossier « {name} »"), () => editor.MoveMultiTo(into, name), Wpf.Ui.Controls.SymbolRegular.Folder24));
                }
        if (_doc.FindProfile(here.Profile) is { } profile)
            for (int p = 0; p < profile.Pages.Count; p++)
                if (p != here.Page || !here.IsRoot)
                {
                    var page = new Place(here.Profile, p);
                    var name = profile.Pages[p].Name;
                    items.Add(new MenuItemSpec(Loc.F($"Page « {name} »"), () => editor.MoveMultiTo(page, name), Wpf.Ui.Controls.SymbolRegular.DocumentOnePage24));
                }
        if (items.Count == 0) { Notifier.Info(Loc.T("Aucune autre page ni dossier où déplacer ces boutons")); return; }
        OpenSpecMenu(Loc.F($"Déplacer {DeckDocument.Buttons(editor.MultiCount)} vers…"), items);
    }

    /// <summary>
    /// Entre en mode édition sur cette case : le panneau s'ouvre à droite, le titre (bouton) ou la recherche d'actions
    /// (case vide) reçoit le clavier. <paramref name="addCatalogId"/> : action du catalogue posée aussitôt dans la case vide.
    /// </summary>
    public void StartEditing(Place place, int index, string? addCatalogId = null, TileEditFocus focus = TileEditFocus.Title)
    {
        if (!IsEdit) IsEdit = true;
        if (Editor is not { } editor) return;
        editor.GoTo(place, index);
        if (addCatalogId != null) editor.AddCatalogActionById(addCatalogId, index);
        if (_doc.Get(place, index) == null) { if (addCatalogId == null) _shell.EditorShell.FocusCatalogSearch(); return; }
        switch (focus)
        {
            case TileEditFocus.Title: _shell.EditorShell.FocusTitle(); break;
            case TileEditFocus.Icon: _shell.EditorShell.FocusIcon(); break;
            case TileEditFocus.Properties: _shell.EditorShell.FocusProperties(); break;
        }
    }

    /// <summary>
    /// Glisser-déposer d'une touche sur une autre case, en mode édition (souris ou doigt) : déplacée sur une case vide, rangée dans un dossier,
    /// échangée avec un autre bouton. Une seule modification annulable. Sans effet hors édition ou pour une case de départ vide.
    /// </summary>
    public void MoveTile(object from, object to)
    {
        if (!DragAllowed || !TryGetSlot(from, out var sourcePlace, out int sourceIndex)) return;
        MoveFrom(sourcePlace, sourceIndex, to);
    }

    /// <summary>Déplacement depuis un emplacement d'origine connu (la tuile glissée a pu disparaître avec la page quittée pendant un glissé).</summary>
    void MoveFrom(Place sourcePlace, int sourceIndex, object to)
    {
        if (IsBackTile(to))
        {
            var up = _doc.MoveToParent(sourcePlace, sourceIndex);
            if (!up.Ok) { Notifier.Error(up.Message ?? Loc.T("Déplacement impossible")); return; }
            Notifier.Success(Loc.T("Bouton sorti du dossier"), Loc.T("Annuler"), () => _doc.Undo());
            return;
        }
        if (!TryGetSlot(to, out var targetPlace, out int targetIndex)) return;
        var source = _doc.Get(sourcePlace, sourceIndex);
        if (source == null || (sourcePlace.Equals(targetPlace) && sourceIndex == targetIndex)) return;
        var existing = _doc.Get(targetPlace, targetIndex);
        bool intoFolder = existing is { IsFolder: true };
        var result = intoFolder ? _doc.MoveIntoFolder(sourcePlace, sourceIndex, targetPlace, targetIndex) : _doc.MoveButton(sourcePlace, sourceIndex, targetPlace, targetIndex);
        if (!result.Ok) { Notifier.Error(result.Message ?? Loc.T("Déplacement impossible")); return; }
        if (!intoFolder && IsEdit) SelectTile(targetPlace, targetIndex);
        Notifier.Success(intoFolder ? Loc.T("Bouton déplacé dans le dossier") : existing == null ? Loc.T("Bouton déplacé") : Loc.T("Boutons échangés"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Poignée d'un widget glissée sur la grille : le widget sélectionné prend cette taille (ramenée à ce qui tient).</summary>
    public void ResizeSelectedWidget(int cols, int rows) => Editor?.Properties.ResizeTo(cols, rows);

    /// <summary>true pour la case « retour » d'un dossier (elle accepte une touche : elle la sort du dossier).</summary>
    bool IsBackTile(object tile) { int at = Tiles.IndexOf(tile); return at >= 0 && at < _tileKeys.Count && _tileKeys[at].Kind == "back"; }

    /// <summary>Touche glissée puis lâchée sur l'onglet d'une page : elle y est déplacée (première case libre) ; annulable.</summary>
    public void MoveTileToPage(DeckTileViewModel moved, int pageIndex)
    {
        if (!DragAllowed || !TryGetSlot(moved, out var sourcePlace, out int sourceIndex)) return;
        MoveFromToPage(sourcePlace, sourceIndex, pageIndex);
    }

    void MoveFromToPage(Place sourcePlace, int sourceIndex, int pageIndex)
    {
        if (pageIndex == _page || _doc.Get(sourcePlace, sourceIndex) == null) return;
        var dst = new Place(CurrentProfile.Name, pageIndex);
        var result = _doc.MoveButton(sourcePlace, sourceIndex, dst, _doc.FirstEmptyIndex(dst));
        if (!result.Ok) { Notifier.Error(result.Message ?? Loc.T("Déplacement impossible")); return; }
        Editor?.SelectIndex(-1);
        var name = CurrentProfile.Pages[pageIndex].Name;
        Notifier.Success(Loc.F($"Bouton déplacé vers « {name} »"), Loc.T("Annuler"), () => _doc.Undo());
    }

    // ---------- glissement : touche atténuée, case visée en surbrillance, étiquette qui suit le pointeur ----------

    DeckTileViewModel? _dragSource;

    /// <summary>true pendant le glissement d'une touche.</summary>
    [ObservableProperty] bool isDragging;
    /// <summary>Position de l'étiquette qui suit le pointeur (DIP, repère de la fenêtre).</summary>
    [ObservableProperty] double dragX;
    /// <summary>Position verticale de l'étiquette (DIP).</summary>
    [ObservableProperty] double dragY;
    /// <summary>Face de la touche glissée.</summary>
    [ObservableProperty] TileFaceData? dragFace;
    /// <summary>Ce que ferait un dépôt ici : « Déplacer ici », « Échanger », « Ranger dans le dossier », ou « Déposer sur une case ».</summary>
    [ObservableProperty] string dragHint = "";

    /// <summary>Début du glissement d'une touche (souris ou doigt).</summary>
    public void BeginDrag(DeckTileViewModel tile)
    {
        if (!DragAllowed) return;
        EndDrag();
        _dragSource = tile;
        tile.IsDragSource = true;
        DragFace = tile.Face;
        DragHint = Loc.T("Déposer sur une case");
        IsDragging = true;
    }

    /// <summary>Le pointeur bouge : l'étiquette le suit et la case visée s'allume si le dépôt y est possible.</summary>
    public void UpdateDrag(double x, double y, object? target)
    {
        if (!IsDragging || _dragSource == null) return;
        DragX = x + 14;
        DragY = y + 14;
        bool back = target != null && IsBackTile(target);
        bool valid = target != null && !ReferenceEquals(target, _dragSource) && (back || TryGetSlot(target, out _, out _));
        foreach (var tile in Tiles)
        {
            bool on = valid && ReferenceEquals(tile, target);
            if (tile is DeckTileViewModel deck) deck.IsDropTarget = on;
            else if (tile is AddTileViewModel add) add.IsDropTarget = on;
        }
        DragHint = !valid ? Loc.T("Déposer sur une case")
            : back ? Loc.T("Sortir du dossier")
            : target is DeckTileViewModel { Button: { IsFolder: true } } ? Loc.T("Ranger dans le dossier")
            : target is DeckTileViewModel ? Loc.T("Échanger")
            : Loc.T("Déplacer ici");
        if (IsOverTrash) DragHint = Loc.T("Supprimer le bouton");
        Spread(valid && !back ? target as PlacedTile : null);
    }

    /// <summary>Écarte les touches qui entourent la case visée (null : tout revient en place). La touche tenue et la cible ne bougent pas.</summary>
    void Spread(PlacedTile? target)
    {
        var deck = Tiles.OfType<DeckTileViewModel>().ToList();
        if (target == null || deck.Count == 0)
        {
            foreach (var t in deck) { if (t.SpreadX != 0) t.SpreadX = 0; if (t.SpreadY != 0) t.SpreadY = 0; }
            return;
        }
        var offsets = DragSpread.Offsets(L.Columns, deck.Select(t => t.Cell).ToList(), _dragSource?.Cell ?? -1, target.Cell);
        for (int i = 0; i < deck.Count; i++)
        {
            if (deck[i].SpreadX != offsets[i].X) deck[i].SpreadX = offsets[i].X;
            if (deck[i].SpreadY != offsets[i].Y) deck[i].SpreadY = offsets[i].Y;
        }
    }

    /// <summary>Fin du glissement (dépôt ou abandon) : tout redevient normal.</summary>
    public void EndDrag()
    {
        Spread(null);
        if (_dragSource != null) _dragSource.IsDragSource = false;
        _dragSource = null;        foreach (var tile in Tiles)
        {
            if (tile is DeckTileViewModel deck) deck.IsDropTarget = false;
            else if (tile is AddTileViewModel add) add.IsDropTarget = false;
        }
        IsDragging = false;
    }

    // ---------- tout annuler et quitter ----------

    string? _editCheckpoint;

    /// <summary>
    /// « Tout annuler » : sort du mode édition en annulant tout ce qui a été fait depuis son ouverture (après confirmation s'il y a quelque chose
    /// à perdre ; le retour en arrière reste annulable). « Terminer » garde les modifications.
    /// </summary>
    [RelayCommand]
    async Task QuitEdit()
    {
        Editor?.Properties.DiscardDraft();   // une saisie en attente ne doit pas être réécrite après le retour en arrière
        if (_editCheckpoint != null && _doc.HasChangesSince(_editCheckpoint))
        {
            if (!await ConfirmAsync(Loc.T("Tout annuler ?"), Loc.T("Les modifications faites depuis l'ouverture du mode édition seront annulées. Tu pourras les rétablir avec « Annuler »."), Loc.T("Tout annuler"), danger: true))
                return;
            _doc.RevertTo(_editCheckpoint, Loc.T("Abandon des modifications"));
        }
        IsEdit = false;
        Rebuild();
    }

    bool _testing;

    /// <summary>
    /// « Tester » : exécute le bouton comme un vrai appui sans quitter l'édition. Le clavier est rendu à l'application précédente le temps de l'essai, sinon un
    /// raccourci irait au deck lui-même (Alt+F4 le fermerait). Un second appui arrête une macro.
    /// </summary>
    async Task TestAsync(DeckButton def)
    {
        if (_testing) { if (_macros.TryGetValue(def, out var macro)) macro.Stop.Cancel(); return; }
        if (TilesOf(def).FirstOrDefault() is not { } tile || Editor is not { } editor) return;
        _testing = true;
        editor.Properties.IsTesting = Actions.StepRepeat.IsMacro(def);
        void Done()
        {
            if (!_testing) return;
            _testing = false;
            editor.Properties.IsTesting = false;
            if (IsEdit) _shell.SetEditing(true);
        }
        _shell.SetEditing(false);
        try
        {
            await Task.Delay(TestFocusDelay);   // Windows rend le premier plan de façon asynchrone
            await RunTileAsync(tile, Done);
        }
        finally { Done(); }
    }

    /// <summary>Délai laissé à l'application précédente pour revenir au premier plan avant un essai.</summary>
    static readonly TimeSpan TestFocusDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Met en évidence la touche sélectionnée, ou celle dont le menu est ouvert (liseré d'accent), sans reconstruire la grille.</summary>
    void ApplySelection()
    {
        UpdatePanelOpen();
        var place = Editor?.Place;
        int selected = Editor?.SelectedIndex ?? -1;
        foreach (var tile in Tiles)
        {
            bool on = TryGetSlot(tile, out var p, out var i)
                      && ((place != null && p.Equals(place) && (i == selected || Editor!.IsInMultiSelection(i))) || (_menuSlot is { } menu && menu.Index == i && menu.Place.Equals(p)));
            if (tile is DeckTileViewModel deck) deck.IsSelected = on;
            else if (tile is AddTileViewModel add) add.IsSelected = on;
            else if (tile is SpacerTileViewModel spacer) spacer.IsSelected = on;
        }
    }
}

/// <summary>Champ qui reçoit le clavier quand le menu d'une case ouvre l'édition : titre, icône, réglages de l'action, ou aucun (déplacement).</summary>
public enum TileEditFocus
{
    /// <summary>Titre du bouton, texte sélectionné.</summary>
    Title,
    /// <summary>Choix de l'icône.</summary>
    Icon,
    /// <summary>Premier réglage de l'action ou du widget.</summary>
    Properties,
    /// <summary>Rien : la touche est seulement sélectionnée.</summary>
    None,
}
