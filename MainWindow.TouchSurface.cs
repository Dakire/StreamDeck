using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>Ce que <see cref="TouchGestures"/> demande à la fenêtre : élément sous le doigt, et effets des gestes reconnus.</summary>
public partial class MainWindow : ITouchSurface
{
    (int X, int Y) _dragOffset;

    bool ITouchSurface.IsEdit => _vm.IsEdit;
    bool ITouchSurface.CanSwipe => _vm.CanSwipe;
    bool ITouchSurface.CanSwipeBack => _vm.CanSwipeBack;
    bool ITouchSurface.IsLifting => _vm.IsLifting;
    int ITouchSurface.LiftDelayMs => _vm.LiftDelayMs;
    int ITouchSurface.Slop => (int)Math.Ceiling(12 * VisualTreeHelper.GetDpi(this).DpiScaleX);
    double ITouchSurface.GridWidth => DeckGrid.ActualWidth;
    double ITouchSurface.TabsOffset => TabsScroll.HorizontalOffset;

    TouchHit ITouchSurface.HitAt(int x, int y)
    {
        var visual = HitVisual(x, y);
        var (button, bar, _) = ActivatableOf(visual);
        return new TouchHit(button, bar, TileAt(visual), TabAt(visual), IsInsideWebTile(visual), IsOverDeckGrid(x, y), IsOverTabs(x, y));
    }

    (double X, double Y) ITouchSurface.ToDip(int x, int y)
    {
        var at = Root.PointFromScreen(new Point(x, y));
        return (at.X, at.Y);
    }

    bool ITouchSurface.InContact(uint id) => PointerInContact(id);
    bool ITouchSurface.CanLift(DeckTileViewModel tile) => _vm.CanLift(tile);
    bool ITouchSurface.IsOverTrash(int x, int y) => IsOverTrashZone(x, y);
    int ITouchSurface.EdgeAt(int x) => TouchGestures.EdgeSide(Root.PointFromScreen(new Point(x, 0)).X, Root.ActualWidth);

    void ITouchSurface.ReleaseOtherFingers()
    {
        CancelWebTouches();
        _levelTouch?.PointerCancel();
        _levelTouch = null;
    }

    void ITouchSurface.ShowPressed(object? button) => SetPressed(button as ButtonBase);
    void ITouchSurface.LeaveWebPage() => _vm.EndWebInteractions();
    void ITouchSurface.WatchLongPress(bool on) => _longPressTimer.IsEnabled = on;
    void ITouchSurface.WatchEdge(bool on) => _edgeTimer.IsEnabled = on;

    void ITouchSurface.ScrollTabs(double from, int pixels) => TabsScroll.ScrollToHorizontalOffset(from - pixels / VisualTreeHelper.GetDpi(this).DpiScaleX);

    /// <summary>Déplace la fenêtre sous le doigt depuis la barre du haut (sort du plein écran au premier mouvement).</summary>
    void ITouchSurface.DragWindow(int x, int y, bool first)
    {
        if (first)
        {
            if (_full) GoWindowed(CurrentScreen(), new POINT { X = x, Y = y });
            GetWindowRect(Hwnd, out var r);
            _dragOffset = (x - r.Left, y - r.Top);
        }
        SetWindowPos(Hwnd, IntPtr.Zero, x - _dragOffset.X, y - _dragOffset.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    void ITouchSurface.Tap(int x, int y)
    {
        var visual = HitVisual(x, y);
        var (target, bar, binding) = ActivatableOf(visual);
        var field = FieldAt(visual);
        if (TouchTrace)
            Log.Info($"[tactile] appui ({x},{y}) visuel={Chain(visual)} bouton={target?.GetType().Name ?? "-"} actif={target?.IsEnabled} liaison={binding != null} barre={bar} menu={_vm.MenuOpen} édition={_vm.IsEdit} dialogue={_vm.HasDialog}");
        Later(() =>
        {
            if (field != null) { _vm.BeginMenuTyping(); field.Focus(); }   // champ d'un panneau ou d'un menu : le toucher lui donne le clavier
            else if (target != null) { if (target.IsEnabled) Activate(target); }
            else if (binding != null) { if (binding.CanExecute(null)) binding.Execute(null); }
            else if (bar) OnBarTap();
        });
    }

    /// <summary>
    /// L'action part APRÈS le message : une commande qui ouvre une boîte de dialogue (boucle modale) ou démarre un traitement ne doit pas tourner dans le
    /// WM_POINTERUP, sinon Windows n'a pas fini de traiter ce toucher et le deck semble figé.
    /// </summary>
    void Later(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Input, action);

    void ITouchSurface.Edit(ICommand command) => command.Execute(null);
    void ITouchSurface.EditLater(ICommand command) => Later(() => command.Execute(null));

    bool ITouchSurface.Lift(DeckTileViewModel tile) => _vm.Lift(tile);
    void ITouchSurface.CancelLift() => _vm.CancelLift();
    void ITouchSurface.BeginDrag(DeckTileViewModel tile) => _vm.BeginDrag(tile);

    void ITouchSurface.DragOver(int x, int y, IEditableTile? cell, bool? overTrash)
    {
        var at = Root.PointFromScreen(new Point(x, y));
        _vm.UpdateDrag(at.X, at.Y, cell);
        if (overTrash is { } over) _vm.IsOverTrash = over;
    }

    void ITouchSurface.EndDrag() => _vm.EndDrag();
    void ITouchSurface.FlipPage(int side) => _vm.FlipPageWhileLifting(side);
    void ITouchSurface.DropOnTrash(DeckTileViewModel tile) => Later(() => _vm.DropOnTrash(tile));
    void ITouchSurface.DropLifted(DeckTileViewModel tile, IEditableTile cell) => Later(() => _vm.DropLifted(tile, cell));
    void ITouchSurface.DropLiftedOnPage(DeckTileViewModel tile, int page) => Later(() => _vm.DropLiftedOnPage(tile, page));
    void ITouchSurface.MoveTile(DeckTileViewModel tile, IEditableTile cell) => Later(() => _vm.MoveTile(tile, cell));
    void ITouchSurface.MoveTileToPage(DeckTileViewModel tile, int page) => Later(() => _vm.MoveTileToPage(tile, page));
    void ITouchSurface.MoveTab(int from, int to) => Later(() => _vm.MoveTab(from, to));
    void ITouchSurface.SwipeBack() => _vm.SwipeBack();

    /// <summary>Distance d'entrée de la page après un balayage (DIP) : l'animation d'entrée part de plus loin que pour un toucher d'onglet.</summary>
    double _swipeEntryOffset;

    /// <summary>La grille suit le doigt (avec résistance s'il n'y a pas de page dans ce sens). Sans animations, la grille ne bouge pas pendant le geste.</summary>
    void ITouchSurface.FollowSwipe(double dx)
    {
        if (!Motion.Enabled) return;
        GridShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        GridShift.X = SwipeGesture.Follow(dx, DeckGrid.ActualWidth, _vm.HasSwipeTarget(-Math.Sign(dx)));
    }

    /// <summary>
    /// Fin du balayage : change de page par la commande des onglets (la nouvelle page entre du côté où va le doigt), ou revient en place, avec un rebond élastique
    /// au bout de la liste. <paramref name="direction"/> 0 : rien ne change.
    /// </summary>
    void ITouchSurface.EndSwipe(int direction)
    {
        if (direction != 0)
        {
            _swipeEntryOffset = Math.Clamp(Math.Abs(GridShift.X), 36, 160);
            bool moved = _vm.SwipePage(direction);
            _swipeEntryOffset = 0;
            if (moved) return;
        }
        if (GridShift.X == 0 && !GridShift.HasAnimatedProperties) return;
        if (!Motion.Enabled) { GridShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null); GridShift.X = 0; return; }
        bool edge = !_vm.HasSwipeTarget(-Math.Sign(GridShift.X));
        System.Windows.Media.Animation.IEasingFunction ease = edge
            ? new System.Windows.Media.Animation.ElasticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Oscillations = 1, Springiness = 6 }
            : new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        double from = GridShift.X;
        GridShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        GridShift.X = 0;   // valeur de base à 0 : l'animation part du décalage du doigt et y revient
        GridShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new System.Windows.Media.Animation.DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(edge ? 380 : 200)) { EasingFunction = ease });
    }

    /// <summary>Double appui sur la barre : plein écran / fenêtre.</summary>
    void OnBarTap()
    {
        long now = Environment.TickCount64;
        bool second = now - _lastBarTapTick <= DoubleTapMs;
        _lastBarTapTick = second ? 0 : now;
        if (second) ToggleFullscreen();
    }
}
