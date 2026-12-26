using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StreamDak.ViewModels;

namespace StreamDak;

// Poignée du panneau d'édition (la glisser change sa largeur) et menu posé à côté de sa case (ADR 0056).
public partial class MainWindow
{
    MainViewModel? PanelModel => DataContext as MainViewModel;

    void OnCatalogHandleDelta(object sender, DragDeltaEventArgs e) => PanelModel?.ResizeCatalog(-e.HorizontalChange);   // la poignée est à gauche du panneau : vers la gauche = plus large

    void OnCatalogHandleCompleted(object sender, DragCompletedEventArgs e) => PanelModel?.CommitPanelSizes();

    /// <summary>Pose le menu ouvert à côté de sa case, ou au-dessus du dock s'il n'est pas celui d'une case.</summary>
    void PlaceMenu()
    {
        var anchor = Rect.Empty;
        if (_vm.MenuOpen && _vm.IsMenuAnchored && _vm.MenuTile is { } tile && DeckGrid.ItemContainerGenerator.ContainerFromItem(tile) is FrameworkElement { ActualWidth: > 0 } cell)
        {
            // Coordonnées dans la grille, puis place de celle-ci dans la fenêtre, sans les transformations de ses animations d'entrée
            var inGrid = cell.TransformToAncestor(DeckGrid).TransformBounds(new Rect(cell.RenderSize));
            var gridAt = VisualTreeHelper.GetOffset(DeckGrid) + MainArea.TranslatePoint(new Point(), Root) - new Point();
            anchor = Rect.Offset(inGrid, new Vector(gridAt.X, gridAt.Y));
            double pad = _vm.L.TilePad.Left;
            if (anchor.Width > pad * 2 && anchor.Height > pad * 2) anchor.Inflate(-pad, -pad);
        }
        MenuPlace.Anchor = anchor;
    }

    /// <summary>La fenêtre change de taille, menu ouvert : la case a bougé, le menu la suit une fois la grille replacée.</summary>
    void FollowMenuSlot() { if (_vm.MenuOpen) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PlaceMenu); }

    /// <summary>Un champ du menu est cliqué : le deck, sans clavier d'ordinaire, le prend jusqu'à la fermeture du menu.</summary>
    void OnMenuMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FieldAt(e.OriginalSource as DependencyObject) != null) _vm.BeginMenuTyping();
    }

    /// <summary>Clic droit à côté du menu : il se ferme, et celui de la case visée s'ouvre (au lieu de demander deux clics).</summary>
    void OnMenuScrimRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsSyntheticFromTouch()) return;
        var at = e.GetPosition(Root);
        _vm.MenuOpen = false;
        UpdateLayout();
        if (EditTargetAt(Root.InputHitTest(at) as DependencyObject) is { } edit && edit.CanExecute(null)) edit.Execute(null);
    }
}
