using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>Cases de la grille : vue de la page ou du dossier, puis réconciliation tuile par tuile.</summary>
public partial class MainViewModel
{
    /// <summary>Case de la vue courante : un bouton de la grille, un emplacement vide ou la flèche « retour » d'un dossier.</summary>
    readonly record struct ViewItem(DeckButton? Button, int ListIndex, bool IsBack);

    List<ViewItem> BuildView()
    {
        var items = new List<ViewItem>();
        if (_folder.Count > 0) items.Add(new ViewItem(null, -1, true));
        var list = CurrentList;
        for (int i = 0; i < list.Count; i++)
            items.Add(new ViewItem(list[i].Blank ? null : list[i], i, false));
        return items;
    }

    /// <summary>
    /// Identité d'une case : tant qu'elle ne change pas, la tuile existante est gardée et seule sa face est recalculée.
    /// Le bouton est comparé par référence (le document modifie les boutons en place) ; le titre et le dossier font partie
    /// de la clé car ils fixent le nom de la tuile et sa commande.
    /// </summary>
    readonly record struct TileKey(string Kind, Place Place, int Index, DeckButton? Button, string? Label, bool IsFolder, bool IsEdit,
        int Slot = -1, int Cols = 1, int Rows = 1, string? Options = null);

    readonly List<TileKey> _tileKeys = new();

    void BuildTiles(List<ViewItem> view)
    {
        if (_folder.Count == 0 && CurrentPage is { IsWeb: true } webPage) { BuildWebPageTile(webPage); return; }
        // Réconciliation tuile par tuile plutôt que Clear + Add : une modification de document (titre tapé dans l'éditeur,
        // réglage) ne régénère plus les 32 conteneurs de la grille, seulement les cases qui ont réellement changé.
        var place = CurrentPlace;
        int offset = _folder.Count > 0 ? 1 : 0;
        int first = _sub * _capacity;
        int cols = Math.Max(1, L.Columns), rows = Math.Max(1, L.Rows);
        bool empty = !view.Any(v => v.Button != null);   // aucune touche : la première case invite à ajouter un bouton
        bool Occupied(int cell) => first + cell < view.Count && (view[first + cell].IsBack || view[first + cell].Button != null);
        var covered = new HashSet<int>();                 // cases recouvertes par un widget : pas de tuile
        int at = 0;                                       // position dans Tiles (une tuile par case non recouverte)
        for (int slot = 0; slot < _capacity; slot++)
        {
            if (covered.Contains(slot)) continue;
            int i = first + slot;
            TileKey key;
            Func<object> create;
            int spanCols = 1, spanRows = 1;
            if (i >= view.Count)
            {
                // Au-delà du contenu : en édition, chaque case libre propose d'ajouter un bouton
                (key, create) = FreeTile(place, i - offset, i == offset && empty);
            }
            else if (view[i].IsBack)
            {
                key = new TileKey("back", place, -1, null, null, false, false);
                create = () => new DeckTileViewModel
                {
                    Face = new TileFaceData
                    {
                        Label = Loc.T("Retour"), Symbol = SymbolRegular.ArrowLeft24, HasSymbol = true,
                        Foreground = Theme.B(Theme.Current.Text), LabelBrush = Theme.B(Theme.Current.Text), Background = Theme.B(Theme.SurfaceHi),
                    },
                    Label = Loc.T("Retour"), AccessibleName = Loc.T("Retour au dossier parent"), IsEdit = false,
                    Click = new RelayCommand(FolderUp),
                };
            }
            else if (view[i].Button == null)
            {
                (key, create) = FreeTile(place, view[i].ListIndex, i == offset && empty);
            }
            else
            {
                var def = view[i].Button!;
                int idx = view[i].ListIndex;
                bool edit = IsEdit;
                bool widget = def.Widget != null;
                string? signature = null;
                if (widget)
                {
                    var (wantCols, wantRows) = def.Span();
                    (spanCols, spanRows) = TileSpans.Effective(slot, wantCols, wantRows, cols, rows, Occupied);
                    foreach (var cell in TileSpans.Covered(slot, spanCols, spanRows, cols)) covered.Add(cell);
                    signature = WidgetSignature(def);
                }
                // Hors édition, un widget est une tuile d'affichage ; en édition, c'est une touche comme les autres (sélectionnable)
                key = new TileKey(widget && !edit ? "widget" : "button", place, idx, def, def.Label, def.IsFolder, edit, slot, spanCols, spanRows, signature);
                create = widget && !edit
                    ? () => CreateWidgetTile(def, place, idx)
                    : () => CreateButtonTile(def, edit);
            }

            // Navigation : la tuile de la même case est réutilisée pour le bouton de la nouvelle page (seule la face change, AUDIT-3 1.2)
            if (at < Tiles.Count && CanReuse(_tileKeys[at], key) && Tiles[at] is DeckTileViewModel { CanRebind: true } reused)
            {
                reused.Rebind(key.Button!);
                UpdateFace(reused);
                _tileKeys[at] = key;
                at++;
                continue;
            }
            if (at < Tiles.Count && CanReuse(_tileKeys[at], key) && key.Kind is "spacer" or "add")
            {
                _tileKeys[at] = key;   // case vide ou « + » : ses commandes retrouvent leur case à l'appui, rien d'autre à changer
                at++;
                continue;
            }
            if (at < Tiles.Count && _tileKeys[at] == key)
            {
                if (Tiles[at] is DeckTileViewModel kept && key.Kind == "button") UpdateFace(kept);   // couleur, icône, thème…
                else if (Tiles[at] is WidgetTileViewModel keptWidget) keptWidget.Face = TileFaceData.From(keptWidget.Button);
                at++;
                continue;
            }
            var item = create();
            if (item is DeckTileViewModel created && key.Kind == "button") UpdateFace(created);
            if (item is PlacedTile placed) { placed.Cell = slot; placed.ColSpan = spanCols; placed.RowSpan = spanRows; }
            // Insertion puis retrait plutôt que remplacement : remplacé, le conteneur WPF gardait un instant le gabarit de l'ancienne case (une touche) et reliait
            // ses liaisons à la nouvelle (une case vide), soit une vingtaine d'erreurs de liaison et de travail perdu par case changée de sorte (AUDIT-3 6.4).
            // Dans cet ordre, la nouvelle tuile est déjà dans la grille quand le retrait libère les widgets qui n'y sont plus.
            if (at < Tiles.Count) { Tiles.Insert(at, item); Tiles.RemoveAt(at + 1); _tileKeys[at] = key; }
            else { Tiles.Add(item); _tileKeys.Add(key); }
            at++;
        }
        while (Tiles.Count > at)
        {
            Tiles.RemoveAt(Tiles.Count - 1);
            _tileKeys.RemoveAt(_tileKeys.Count - 1);
        }
        if (_typing && !Tiles.OfType<WebWidgetViewModel>().Any(w => w.IsTyping)) StopTyping();   // la tuile en saisie a disparu (page changée)
        UpdateLiveTimer();
        ApplySelection();
        ShowDiscoveryHintOnce(view.Count(v => v.Button != null));
    }

    /// <summary>
    /// true si la tuile de l'ancienne clé peut servir pour la nouvelle sans être recréée : même sorte de case (touche, case vide, « + »), même
    /// case d'une seule cellule, même mode ; seule la case visée (page, dossier, index) ou le bouton change. Les widgets sont toujours recréés.
    /// </summary>
    static bool CanReuse(TileKey old, TileKey key) =>
        old != key && old.Kind == key.Kind && key.Kind is "button" or "spacer" or "add" && old.IsEdit == key.IsEdit
        && old.Slot == key.Slot && old.Cols == 1 && old.Rows == 1 && key.Cols == 1 && key.Rows == 1 && old.Options == null && key.Options == null;

    /// <summary>
    /// Touche de la grille. Ses commandes ne capturent pas sa case : elles la retrouvent à l'appui (<see cref="TryGetSlot"/>), ce qui permet de
    /// réutiliser la tuile pour une autre page. Hors édition, un dossier s'ouvre et un bouton s'exécute ; en édition, la touche est sélectionnée.
    /// </summary>
    DeckTileViewModel CreateButtonTile(DeckButton def, bool edit)
    {
        DeckTileViewModel? tile = null;
        tile = new DeckTileViewModel
        {
            Button = def, Label = def.Label, IsEdit = edit,
            Edit = new RelayCommand(() => { if (TryGetSlot(tile!, out var p, out var i)) OpenTileMenu(p, i); }),   // clic droit, appui long
            Click = new AsyncRelayCommand(() => ClickTileAsync(tile!), AsyncRelayCommandOptions.AllowConcurrentExecutions),
        };
        return tile;
    }

    Task ClickTileAsync(DeckTileViewModel tile)
    {
        if (!TryGetSlot(tile, out var place, out var index) || tile.Button is not { } def) return Task.CompletedTask;
        if (tile.IsEdit) { SelectTile(place, index); return Task.CompletedTask; }   // mode édition : sélectionne la touche
        if (def.IsFolder) { EnterFolder(index); return Task.CompletedTask; }
        return RunTileAsync(tile);
    }
}
