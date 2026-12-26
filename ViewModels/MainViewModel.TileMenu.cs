using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

// Menu d'une case du deck (clic droit, appui long) : décrit en MenuItemSpec comme ceux de l'éditeur, mais affiché dans la feuille
// du deck. Un ContextMenu WPF est une fenêtre popup séparée : le toucher n'y serait plus traité par le deck (ADR 0013).
public partial class MainViewModel
{
    /// <summary>Menu décrit affiché dans la feuille (case, page, profil, écran) ; fermé quand la feuille montre le menu général.</summary>
    readonly SheetMenu _sheetMenu;
    bool _hintShown;
    bool _firstRun;
    bool _screenAsked;

    /// <summary>
    /// Au premier lancement avec plusieurs écrans, ou quand l'écran enregistré a disparu alors qu'un autre est branché : menu « Sur quel écran afficher
    /// le deck ? » dans la feuille du deck (jamais une fenêtre, AUDIT-3 4.3). Une fois par situation : redemandé seulement si l'écran revient puis repart.
    /// true si le menu est ouvert.
    /// </summary>
    public bool OfferScreenChoice(IReadOnlyList<DisplayInfo> displays)
    {
        var c = _doc.Config;
        if (!ScreenPrompt.ShouldAsk(displays, c.Monitor, c.MonitorDevice, _firstRun))
        {
            if (!_firstRun) _screenAsked = false;   // l'écran est revenu : une prochaine disparition redemandera
            return false;
        }
        if (_screenAsked || MenuOpen || IsEdit || Dialog != null) return false;
        _screenAsked = true;
        _firstRun = false;
        var items = displays.Select(d =>
        {
            var target = d;
            return new MenuItemSpec(target.ToString(), () =>
                UseScreen(target), ScreenIcon(target));
        }).ToList();
        items.Add(new MenuItemSpec(Loc.T("Garder cet écran (modifiable dans les paramètres)"), () => { }, SymbolRegular.Checkmark24));
        OpenSpecMenu(Loc.T("Sur quel écran afficher le deck ?"), items);
        return true;
    }

    void UseScreen(DisplayInfo target) =>
        _doc.UpdateSettings(cfg => { cfg.Monitor = target.Index; cfg.MonitorDevice = target.Device; }, Loc.T("Écran du deck"));

    static SymbolRegular ScreenIcon(DisplayInfo target) => target.Primary ? SymbolRegular.Desktop24 : SymbolRegular.DesktopArrowRight24;

    /// <summary>Case dont le menu est ouvert : entourée, et le menu se place à côté d'elle.</summary>
    (Place Place, int Index)? _menuSlot;
    TileMenuTitleViewModel? _menuTitle;
    bool _menuTyping;

    /// <summary>true si le menu ouvert est celui d'une case : posé à côté d'elle, sans voile sombre ; sinon au-dessus du dock.</summary>
    [ObservableProperty] bool isMenuAnchored;

    /// <summary>Tuile dont le menu est ouvert, ou null.</summary>
    public object? MenuTile => _menuSlot is { } slot ? Tiles.FirstOrDefault(t => TryGetSlot(t, out var p, out var i) && i == slot.Index && p.Equals(slot.Place)) : null;

    partial void OnMenuOpenChanged(bool value)
    {
        if (!value)
        {
            _sheetMenu.Close();
            _menuSlot = null;
            var title = _menuTitle;
            _menuTitle = null;
            title?.Commit();
            if (_menuTyping)
            {
                _menuTyping = false;
                if (!IsEdit) _shell.SetEditing(false);   // le clavier revient à l'application précédente
            }
            ApplySelection();
        }
        UpdateWebSuspension();
    }

    /// <summary>
    /// Un champ du menu est touché (titre, recherche) : la fenêtre prend le clavier jusqu'à la fermeture du menu. Jamais avant : ouvrir le menu ne retire pas le
    /// focus à l'application en cours.
    /// </summary>
    public void BeginMenuTyping()
    {
        if (!MenuOpen || IsEdit || _menuTyping) return;
        StopTyping();
        _menuTyping = true;
        _shell.SetEditing(true);
    }

    /// <summary>
    /// Clé et fabrique d'une case sans bouton : emplacement « + » en édition, invitation sur la première case d'une page vide,
    /// sinon case éteinte qui ouvre le menu de création (clic droit, appui long).
    /// </summary>
    (TileKey Key, Func<object> Create) FreeTile(Place place, int at, bool welcome)
    {
        // Les commandes retrouvent leur case à l'appui : la tuile peut être réutilisée pour la même case d'une autre page (voir CanReuse)
        if (IsEdit)
            return (new TileKey("add", place, at, null, null, false, true), () =>
            {
                AddTileViewModel? add = null;
                add = new AddTileViewModel
                {
                    Click = new RelayCommand(() => { if (TryGetSlot(add!, out var p, out var i)) SelectTile(p, i); }),
                    Edit = new RelayCommand(() => { if (TryGetSlot(add!, out var p, out var i)) OpenTileMenu(p, i); }),
                };
                return add;
            });
        if (welcome) return (new TileKey("welcome", place, at, null, null, false, false), () => new WelcomeTileViewModel { Click = new RelayCommand(() => OpenTileMenu(place, at)) });
        return (new TileKey("spacer", place, at, null, null, false, false), () =>
        {
            SpacerTileViewModel? spacer = null;
            spacer = new SpacerTileViewModel { Edit = new RelayCommand(() => { if (TryGetSlot(spacer!, out var p, out var i)) OpenTileMenu(p, i); }) };
            return spacer;
        });
    }

    /// <summary>Indice affiché une fois par lancement, tant que la page est vide ou presque : jamais en permanence, jamais par-dessus un autre message.</summary>
    void ShowDiscoveryHintOnce(int buttons)
    {
        if (_hintShown || buttons > 2 || Status != null || MenuOpen) return;
        _hintShown = true;
        SetStatus(Loc.T("Astuce : appui long (ou clic droit) sur une case vide pour ajouter un bouton"), error: false);
    }

    /// <summary>
    /// Ouvre le menu de la case : création sur une case vide, actions sur un bouton. En mode édition, c'est le menu complet de l'éditeur
    /// (copier, déplacer, dossier, réinitialiser…) : les panneaux autour du deck remplacent l'ancienne fenêtre d'édition.
    /// </summary>
    void OpenTileMenu(Place place, int index)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var button = _doc.Get(place, index);
        var title = button == null ? Loc.T("Case vide") : button.Label.Length > 0 ? button.Label : Loc.T("Bouton");
        IReadOnlyList<MenuItemSpec>? items = null;
        if (IsEdit && Editor is { } editor)
        {
            // Même grille : une simple sélection (la saisie en cours est validée), rien n'est reconstruit ; c'était un rechargement complet de l'éditeur
            // (cases, pages, écrans, propriétés) à chaque clic droit, 150 à 230 ms mesurés. Autre grille : l'éditeur s'y place.
            if (!editor.Place.Equals(place)) editor.GoTo(place, index);
            else if (editor.SelectedIndex != index) editor.SelectIndex(index);
            if (editor.Slots.FirstOrDefault(s => s.Index == index && !s.IsBack) is { } slot) items = editor.BuildSlotMenu(slot);
        }
        OpenSpecMenu(title, items ?? BuildTileMenu(place, index), (place, index));
        if (started.ElapsedMilliseconds > 50) Log.Info($"Menu de la case « {title} » ouvert en {started.ElapsedMilliseconds} ms");
    }

    /// <summary>Affiche une description de menu dans la feuille du deck ; <paramref name="slot"/> : la case à côté de laquelle la placer.</summary>
    void OpenSpecMenu(string title, IReadOnlyList<MenuItemSpec> items, (Place, int)? slot = null)
    {
        _profileMenu = false;
        _menuSlot = slot;
        _menuTitle = items.Select(i => i.Content).OfType<TileMenuTitleViewModel>().FirstOrDefault();
        IsMenuAnchored = slot != null;
        _sheetMenu.Open(title, items);
        ApplySelection();
        MenuOpen = true;
    }

    /// <summary>Options de la page affichée (renommer, dupliquer, masquer, supprimer…), en mode édition.</summary>
    [RelayCommand]
    void OpenPageMenu() => OpenPageMenuAt(_page);

    /// <summary>Menu d'une page (clic droit ou appui long sur son onglet), en mode édition.</summary>
    void OpenPageMenuAt(int index)
    {
        if (Editor is not { } editor || editor.Pages.FirstOrDefault(p => p.Index == index) is not { } page) return;
        OpenSpecMenu(Loc.F($"Page « {page.Name} »"), editor.BuildPageMenu(page));
    }

    /// <summary>Glisser-déposer d'un onglet : la page <paramref name="from"/> prend le rang <paramref name="to"/> (annulable) ; la page affichée reste la même.</summary>
    public void MoveTab(int from, int to)
    {
        if (!IsEdit || from == to) return;
        int shown = _page;
        var result = _doc.MovePage(CurrentProfile.Name, from, to - from);
        if (!result.Ok) return;
        _page = shown == from ? to : from < shown && shown <= to ? shown - 1 : to <= shown && shown < from ? shown + 1 : shown;
        Editor?.GoTo(CurrentPlace, -1);
        Rebuild();
    }

    /// <summary>
    /// Options du profil affiché, en mode édition : changer de profil, format de la grille, puis renommer, dupliquer, exporter, importer,
    /// nouveau profil depuis un modèle et suppression.
    /// </summary>
    void OpenProfileEditMenu()
    {
        if (Editor is not { } editor) return;
        var items = new List<MenuItemSpec>();
        if (ProfileCount > 1)
            items.Add(new(Loc.T("Changer de profil"), Icon: SymbolRegular.PersonSwap24, Children: _doc.Config.Profiles
                .Select(p => new MenuItemSpec(p.Name, () => SwitchProfile(p.Name), SymbolRegular.Person24, Checked: p.Name.Equals(CurrentProfile.Name, StringComparison.Ordinal))).ToList()));
        items.Add(new(Loc.T("Format de la grille"), Icon: SymbolRegular.Grid24, Children: editor.Formats
            .Select(f => new MenuItemSpec(f.Text, () => editor.SelectedFormat = f, Checked: f.Equals(editor.SelectedFormat))).ToList()));
        items.Add(MenuItemSpec.Separator);
        items.AddRange(editor.BuildProfileMenu(CurrentProfile.Name));
        OpenSpecMenu(Loc.F($"Profil « {CurrentProfile.Name} »"), items);
    }

    /// <summary>
    /// Menu d'une case, hors édition (ADR 0056). Case vide : recherche, actions récentes, toutes les actions, dossier, coller. Touche : titre et couleur sur place,
    /// copier, couper, dupliquer, supprimer, puis les réglages. Chaque entrée écrit une seule fois dans le document (un seul pas d'annulation).
    /// </summary>
    public IReadOnlyList<MenuItemSpec> BuildTileMenu(Place place, int index) =>
        _doc.Get(place, index) is { } button ? BuildButtonMenu(place, index, button) : BuildEmptyTileMenu(place, index);

    List<MenuItemSpec> BuildEmptyTileMenu(Place place, int index)
    {
        void Pick(CatalogAction action) { MenuOpen = false; CreateFromCatalog(action, place, index); }
        return
        [
            new("", Content: new TileMenuSearchViewModel(_doc.Config, Pick, a => _integrations.CatalogStatus(a.Actions))),
            new(Loc.T("Toutes les actions"), Icon: SymbolRegular.Apps24, Children: CatalogMenu.Categories(a => CreateFromCatalog(a, place, index))),
            new(Loc.T("Dossier"), () => CreateFolderAt(place, index), SymbolRegular.FolderAdd24, Big: true),
            new(Loc.T("Coller"), () => PasteHere(place, index), SymbolRegular.ClipboardPaste24, Enabled: _doc.HasClipboard, Big: true),
        ];
    }

    void CreateFolderAt(Place place, int index)
    {
        var result = _doc.CreateFolder(place, index);
        if (result.Ok) Notifier.Success(Loc.T("Dossier créé"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Error(result.Message ?? Loc.T("Création impossible"));
    }

    /// <summary>Titre et couleurs du menu d'une touche. Un bouton remplacé entre-temps (rechargement, téléphone) n'est jamais modifié par le menu resté ouvert.</summary>
    TileMenuTitleViewModel BuildTitle(Place place, int index, DeckButton button)
    {
        var target = button;
        void Change(Action<DeckButton> edit, string label, string done)
        {
            if (!ReferenceEquals(_doc.Get(place, index), target)) return;
            var result = _doc.UpdateButton(place, index, edit, label);
            if (!result.Ok) { Notifier.Error(result.Message ?? Loc.T("Modification impossible")); return; }
            target = _doc.Get(place, index)!;
            Notifier.Success(done, Loc.T("Annuler"), () => _doc.Undo());
        }
        return new TileMenuTitleViewModel(button, title => Change(b => b.Label = title, Loc.T("Modifier le titre"), Loc.T("Titre modifié")),
            color => Change(b => b.Color = color, Loc.T("Modifier la couleur"), Loc.T("Couleur modifiée")), () => MenuOpen = false);
    }

    /// <summary>
    /// Menu d'un bouton, selon ce qu'il est : un dossier s'ouvre, un widget se règle, un bouton se modifie ou se remplace par une autre action.
    /// Les entrées d'édition ouvrent le mode édition sur la case, au bon onglet.
    /// </summary>
    List<MenuItemSpec> BuildButtonMenu(Place place, int index, DeckButton button)
    {
        var widget = WidgetTypes.Find(button.Widget);
        var items = new List<MenuItemSpec>
        {
            new("", Content: BuildTitle(place, index, button)),
            new(Loc.T("Copier"), () => CopyHere(place, index), SymbolRegular.Copy24, Big: true),
            new(Loc.T("Couper"), () => CutHere(place, index), SymbolRegular.Cut24, Big: true),
            new(Loc.T("Dupliquer"), () => DuplicateHere(place, index), SymbolRegular.CopyAdd24, Big: true),
            new(Loc.T("Supprimer"), () => DeleteHere(place, index, button.IsFolder), SymbolRegular.Delete24, Danger: true, Big: true),
        };
        if (button.IsFolder) items.Add(new(Loc.T("Ouvrir le dossier"), () => { if (place.Equals(CurrentPlace)) EnterFolder(index); }, SymbolRegular.FolderOpen24));
        else items.Add(new(widget != null ? Loc.F($"Régler le widget « {widget.Name} »") : Loc.T("Modifier l'action"),
            () => StartEditing(place, index, focus: TileEditFocus.Properties), SymbolRegular.Edit24));
        if (widget == null) items.Add(new(Loc.T("Changer l'icône"), () => StartEditing(place, index, focus: TileEditFocus.Icon), SymbolRegular.Image24));
        items.Add(new(Loc.T("Déplacer"), () =>
        {
            StartEditing(place, index, focus: TileEditFocus.None);
            Notifier.Info(Loc.T("Glisse la touche vers une autre case (ou Alt + flèches)"));
        }, SymbolRegular.ArrowMove24));
        if (!button.IsFolder)
            items.Add(new(Loc.T("Remplacer par une autre action"), Icon: SymbolRegular.ArrowSwap24, Children: CatalogMenu.Categories(a => ReplaceFromCatalog(a, place, index))));
        return items;
    }

    /// <summary>Remplace le bouton par une action du catalogue, en une modification annulable ; si l'action demande un réglage, l'édition s'ouvre dessus.</summary>
    void ReplaceFromCatalog(CatalogAction action, Place place, int index)
    {
        var button = action.CreateButton();
        var result = _doc.PutButton(place, index, button, Loc.F($"Remplacer par « {action.Name} »"));
        if (!result.Ok) { Notifier.Error(result.Message ?? Loc.T("Remplacement impossible")); return; }
        _doc.AddRecent(action.Id);
        if (QuickCreate.NeedsSetup(button, _doc.Config, _doc.FindProfile(place.Profile)))
        {
            StartEditing(place, index, focus: TileEditFocus.Properties);
            Notifier.Info(Loc.F($"« {action.Name} » : complète ses réglages à droite"));
            return;
        }
        Notifier.Success(Loc.F($"Remplacé par « {action.Name} »"), Loc.T("Annuler"), () => _doc.Undo());
    }

    // ---------- création et opérations : une écriture, un pas d'annulation, « Annuler » touchable ----------

    /// <summary>
    /// Pose l'action du catalogue dans la case. Si le bouton demande encore un réglage (raccourci, chemin, adresse), l'éditeur rapide
    /// s'ouvre sur la case et la pose elle-même : « Annuler » y rend la case vide.
    /// </summary>
    void CreateFromCatalog(CatalogAction action, Place place, int index)
    {
        var button = action.CreateButton();
        if (QuickCreate.NeedsSetup(button, _doc.Config, _doc.FindProfile(place.Profile)))
        {
            StartEditing(place, index, action.Id);   // les réglages à compléter se font dans le panneau de propriétés du deck
            return;
        }
        var result = _doc.AddButton(place, index, button, Loc.F($"Ajouter « {action.Name} »"));
        if (!result.Ok) { Notifier.Error(result.Message ?? Loc.T("Ajout impossible")); return; }
        _doc.AddRecent(action.Id);
        Notifier.Success(Loc.F($"« {action.Name} » ajouté"), Loc.T("Annuler"), () => _doc.Undo());
    }

    void DuplicateHere(Place place, int index)
    {
        var result = _doc.Duplicate(place, index);
        if (result.Ok) Notifier.Success(Loc.T("Bouton dupliqué dans la prochaine case libre"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Error(result.Message ?? Loc.T("Duplication impossible"));
    }

    void CopyHere(Place place, int index)
    {
        if (_doc.Copy(place, index)) Notifier.Info(Loc.T("Bouton copié : appui long sur une case vide pour le coller"));
    }

    void CutHere(Place place, int index)
    {
        var result = _doc.Cut(place, index);
        if (result.Ok) Notifier.Success(Loc.T("Bouton coupé : appui long sur une case vide pour le coller"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Error(result.Message ?? Loc.T("Coupe impossible"));
    }

    void PasteHere(Place place, int index)
    {
        var result = _doc.Paste(place, index);
        if (result.Ok) Notifier.Success(Loc.T("Bouton collé"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Error(result.Message ?? Loc.T("Collage impossible"));
    }

    void DeleteHere(Place place, int index, bool folder)
    {
        var result = _doc.ClearButton(place, index);
        if (result.Ok) Notifier.Success(folder ? Loc.T("Dossier supprimé") : Loc.T("Bouton supprimé"), Loc.T("Annuler"), () => _doc.Undo());
        else Notifier.Error(result.Message ?? Loc.T("Suppression impossible"));
    }
}
