using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>
/// Toucher du deck sans souris système. WPF n'active pas les boutons à partir du toucher : il attend la souris synthétique de Windows,
/// qui déplace le curseur. Le deck avale donc les WM_POINTER du doigt (voir WndProc) et traite lui-même l'appui : bouton visé trouvé
/// par test de collision, activé par l'automatisation WPF (même chemin qu'un clic, commande comprise), barre du haut déplaçable
/// au doigt, double appui sur la barre = plein écran. Un appui long (immobile) sur un bouton ou une case vide ouvre l'éditeur sur
/// cette case, sans exécuter l'action ; le clic droit de la souris fait de même (voir <see cref="OnDeckRightClick"/>).
/// Ici : lecture des messages, doigts confiés à une page web, à un niveau audio ou à une poignée, et recherche de l'élément sous le doigt. Les gestes
/// eux-mêmes sont reconnus par <see cref="TouchGestures"/>, leurs effets sont dans <c>MainWindow.TouchSurface.cs</c>.
/// </summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO
    {
        public uint pointerType, pointerId, frameId, pointerFlags;
        public IntPtr sourceDevice, hwndTarget;
        public POINT ptPixelLocation, ptHimetricLocation, ptPixelLocationRaw, ptHimetricLocationRaw;
        public uint dwTime, historyCount;
        public int inputData;
        public uint dwKeyStates;
        public ulong performanceCount;
        public int buttonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO pointerInfo;
        public uint touchFlags, touchMask;
        public RECT rcContact, rcContactRaw;
        public uint orientation, pressure;
    }

    [DllImport("user32.dll")] static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO info);
    [DllImport("user32.dll")] static extern bool GetPointerTouchInfo(uint pointerId, out POINTER_TOUCH_INFO info);
    [DllImport("user32.dll")] static extern bool GetPointerDeviceRects(IntPtr device, out RECT pointerDeviceRect, out RECT displayRect);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004;
    const int DoubleTapMs = 450;
    const uint POINTER_FLAG_INCONTACT = 0x0004;

    static MainWindow? _touchOwner;
    readonly TouchGestures _touch;
    internal TapRecognizer _tap => _touch.Tapping;
    long _lastBarTapTick;
    Controls.LevelControl? _levelTouch;   // roue ou curseur de niveau audio tenu par un doigt (le doigt est routé vers lui, pas vers le test d'appui)
    uint _levelPointer;
    readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer _longPressTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    bool _touchWired;
    ButtonBase? _pressed;                 // bouton qui montre l'état « appuyé » sous le doigt (retour visuel dès la pose)

    /// <summary>
    /// Pose l'état « appuyé » sur le bouton sous le doigt (ou le retire avec null). WPF ne voit pas le toucher du deck : sans cela, une touche ne réagit
    /// qu'au relâchement. Retiré quand le doigt glisse, balaie, se soulève, déclenche un appui long ou quitte l'écran.
    /// </summary>
    void SetPressed(ButtonBase? button)
    {
        if (ReferenceEquals(_pressed, button)) return;
        if (_pressed != null) Behaviors.TouchPress.SetIsPressed(_pressed, false);
        _pressed = button;
        if (button != null) Behaviors.TouchPress.SetIsPressed(button, true);
    }

    /// <summary>Bouton qui montre l'état « appuyé » sous le doigt, ou null (tests).</summary>
    internal ButtonBase? PressedButton => _pressed;

    /// <summary>Oublie le doigt suivi (fin ou début du mode édition : son relâchement est traité par WPF, pas par le deck).</summary>
    internal void ResetTouchTracking() => _touch.Reset();

    /// <summary>Échap pendant un déplacement : annulation propre, rien n'est modifié. Retourne true si un déplacement était en cours.</summary>
    internal bool CancelTouchLift()
    {
        if (!_touch.HoldsTile && !_vm.IsLifting) return false;
        ResetTouchTracking();
        return true;
    }

    /// <summary>Vrai tant qu'un doigt est suivi par le deck (posé, pas encore relâché).</summary>
    internal bool IsTouchTracking => _touch.Tracking;

    /// <summary>Un message WM_POINTER d'un doigt ou d'un stylet (déjà retiré du traitement par défaut de Windows).</summary>
    void OnTouchPointer(int msg, IntPtr wParam)
    {
        uint id = (uint)((long)wParam & 0xFFFF);
        if (!GetPointerInfo(id, out var info)) return;
        if (RouteToWebFrame(msg, WebTouchOf(id, info))) { _lastTouchTick = Environment.TickCount64; return; }
        HandleTouch(msg, id, info.ptPixelLocation.X, info.ptPixelLocation.Y, (info.pointerFlags & POINTER_FLAG_INCONTACT) != 0);
    }

    /// <summary>Contact du doigt tel que Windows le décrit (position, drapeaux, zone de contact, pression, surfaces du périphérique), pour la page web.</summary>
    static Controls.WebTouchPoint WebTouchOf(uint id, POINTER_INFO info)
    {
        Int32Rect contact = default, device = default, display = default;
        uint pressure = 0, orientation = 0, mask = 0;
        if (GetPointerTouchInfo(id, out var touch))
        {
            contact = new Int32Rect(touch.rcContact.Left, touch.rcContact.Top, touch.rcContact.Right - touch.rcContact.Left, touch.rcContact.Bottom - touch.rcContact.Top);
            pressure = touch.pressure;
            orientation = touch.orientation;
            mask = touch.touchMask;
        }
        if (GetPointerDeviceRects(info.sourceDevice, out var d, out var s))
        {
            device = new Int32Rect(d.Left, d.Top, d.Right - d.Left, d.Bottom - d.Top);
            display = new Int32Rect(s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top);
        }
        return new Controls.WebTouchPoint(id, info.frameId, info.pointerFlags, new Point(info.ptPixelLocation.X, info.ptPixelLocation.Y),
            info.ptHimetricLocation.X, info.ptHimetricLocation.Y, info.dwTime, contact, pressure, orientation, mask, device, display);
    }

    /// <summary>Doigts posés sur une page web active : chacun appartient à son cadre jusqu'au relâchement (défilement, pincement à deux doigts).</summary>
    readonly System.Collections.Generic.Dictionary<uint, (Controls.DeckWebView Frame, Controls.WebTouchPoint Last)> _webTouches = new();

    /// <summary>
    /// Doigt sur une page web en interaction (cadre activé) : il est transmis à la page comme un vrai toucher, avec les données de Windows, et ne passe ni par
    /// le test d'appui, ni par l'appui long, ni par le balayage des pages (la page garde son défilement). Retourne true si le message a été transmis.
    /// Par défaut la page est toujours en interaction : le premier toucher lui va (ADR 0037). En mode « toucher pour activer », au repos, le bouclier transparent
    /// reçoit ce premier toucher (ADR 0032). Édition, menu ou dialogue ouverts : rien n'est transmis.
    /// </summary>
    internal bool RouteToWebFrame(int msg, Controls.WebTouchPoint p)
    {
        if (_webTouches.TryGetValue(p.Id, out var held))
        {
            held.Frame.Forward(msg, p);
            if (msg == WM_POINTERUP) _webTouches.Remove(p.Id);
            else _webTouches[p.Id] = (held.Frame, p);
            return true;
        }
        if (msg != WM_POINTERDOWN || !Controls.DeckWebView.CanForwardTouch || _vm.IsEdit || _vm.MenuOpen || _vm.HasDialog) return false;
        if (WebFrameAt((int)p.Screen.X, (int)p.Screen.Y) is not { } web || !web.Forward(msg, p)) return false;
        _webTouches[p.Id] = (web, p);
        return true;
    }

    /// <summary>Doigts encore posés sur une page web : la page reçoit un relâchement annulé (passage en édition, fenêtre fermée), rien ne reste « appuyé ».</summary>
    void CancelWebTouches()
    {
        foreach (var (id, (frame, last)) in _webTouches)
            frame.Forward(WM_POINTERUP, last with { Flags = (last.Flags & ~POINTER_FLAG_INCONTACT) | 0x8000 | 0x40000 });   // CANCELED | UP
        _webTouches.Clear();
    }

    /// <summary>Cadre web activé (en interaction, affiché) sous le point (pixels écran), ou null.</summary>
    Controls.DeckWebView? WebFrameAt(int x, int y)
    {
        for (DependencyObject? d = HitVisual(x, y); d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is not Controls.WebWidgetView view) continue;
            if (view.Frame is not { IsEnabled: true, IsVisible: true } web) return null;
            var at = web.PointFromScreen(new Point(x, y));
            return at.X >= 0 && at.Y >= 0 && at.X < web.ActualWidth && at.Y < web.ActualHeight ? web : null;
        }
        return null;
    }

    /// <summary>true si ce doigt touche encore l'écran (Windows peut annuler un toucher sans relâchement : geste système, rejet de paume).</summary>
    internal Func<uint, bool> PointerInContact { get; set; } = id => GetPointerInfo(id, out var info) && (info.pointerFlags & POINTER_FLAG_INCONTACT) != 0;

    /// <summary>
    /// Traitement d'un doigt (pixels physiques, écran) : contrôles de niveau et poignées d'abord, puis balayage de la grille, appui, appui long, glissés.
    /// Séparé de la lecture du message pour que les tests puissent rejouer un geste hors écran (<paramref name="nowMs"/> : horloge du geste, sinon celle du système).
    /// </summary>
    internal void HandleTouch(int msg, uint id, int x, int y, bool inContact, long? nowMs = null)
    {
        if (!_touchWired)
        {
            _touchWired = true;
            _longPressTimer.Tick += (_, _) => _touch.LongPressTick(Environment.TickCount64);
            _edgeTimer.Tick += (_, _) => _touch.EdgeTick(Environment.TickCount64);
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && CancelTouchLift()) e.Handled = true; };   // Échap annule un déplacement en cours
        }
        long now = nowMs ?? Environment.TickCount64;
        _lastTouchTick = Environment.TickCount64;
        if (RouteToLevelControl(msg, id, x, y, inContact)) return;
        if (RouteToResizeHandle(msg, x, y)) return;
        if (msg == WM_POINTERDOWN) _touch.Down(id, x, y, now);
        else if (msg == WM_POINTERUPDATE) _touch.Move(id, x, y, now);
        else if (msg == WM_POINTERUP) _touch.Up(id, x, y, now);
    }

    /// <summary>true si le point (pixels écran) est sur la bande des onglets de pages et qu'elle déborde (il y a de quoi faire défiler).</summary>
    bool IsOverTabs(int x, int y)
    {
        if (!TabsScroll.IsVisible || TabsScroll.ExtentWidth - TabsScroll.ViewportWidth <= 1) return false;
        var at = TabsScroll.PointFromScreen(new Point(x, y));
        return at.X >= 0 && at.Y >= 0 && at.X < TabsScroll.ActualWidth && at.Y < TabsScroll.ActualHeight;
    }

    /// <summary>true si le point (pixels écran) est dans le rectangle de la grille des touches (espaces entre les touches compris).</summary>
    bool IsOverDeckGrid(int x, int y)
    {
        if (!DeckGrid.IsVisible || DeckGrid.ActualWidth <= 0) return false;
        var at = Root.PointFromScreen(new Point(x, y));
        var origin = DeckGrid.TranslatePoint(new Point(0, 0), Root);
        var bounds = new Rect(new Point(origin.X - GridShift.X, origin.Y), new Size(DeckGrid.ActualWidth, DeckGrid.ActualHeight));
        return bounds.Contains(at);
    }

    bool _touchResizing;

    /// <summary>
    /// Poignée de coin d'un widget sélectionné (mode édition) : le doigt posé dessus lui appartient jusqu'au relâchement, la taille suit le doigt sur la grille ;
    /// ni appui, ni appui long, ni glissement de touche. Retourne true si le message a été traité ici.
    /// </summary>
    bool RouteToResizeHandle(int msg, int x, int y)
    {
        if (_touchResizing)
        {
            if (msg == WM_POINTERUPDATE) ResizeTo(DeckGrid.PointFromScreen(new Point(x, y)));
            else if (msg == WM_POINTERUP) { _touchResizing = false; _touch.DropLongPress(); }
            return true;
        }
        if (msg != WM_POINTERDOWN || !_vm.IsEdit || !IsResizeHandle(HitVisual(x, y), out var cell)) return false;
        _touchResizing = true;
        _resizeCell = cell;
        _touch.DropLongPress();
        return true;
    }

    /// <summary>
    /// Roue ou curseur de niveau audio : un doigt posé dessus lui appartient jusqu'à son relâchement (rotation continue, pas d'appui long, pas de test d'appui).
    /// Retourne true si le message a été traité ici. Un second doigt pendant le geste est ignoré.
    /// </summary>
    bool RouteToLevelControl(int msg, uint id, int x, int y, bool inContact)
    {
        if (_levelTouch != null && id != _levelPointer)
        {
            // Un autre doigt : ignoré tant que le premier tient le contrôle ; si le premier a été perdu (relâchement jamais reçu), le contrôle est libéré
            if (GetPointerInfo(_levelPointer, out var held) && (held.pointerFlags & POINTER_FLAG_INCONTACT) != 0) return true;
            _levelTouch.PointerCancel();
            _levelTouch = null;
        }
        if (_levelTouch == null)
        {
            if (msg != WM_POINTERDOWN || _vm.IsEdit || _vm.MenuOpen || _vm.HasDialog || _touch.Tracking) return false;
            if (LevelControlAt(HitVisual(x, y)) is not { IsEnabled: true } level) return false;
            _levelTouch = level;
            _levelPointer = id;
            _touch.DropLongPress();
            level.PointerDown(level.PointFromScreen(new Point(x, y)));
            return true;
        }
        var at = _levelTouch.PointFromScreen(new Point(x, y));
        if (msg == WM_POINTERUPDATE && inContact) _levelTouch.PointerMove(at);
        else if (msg == WM_POINTERUP || !inContact)
        {
            _levelTouch.PointerUp(at);
            _levelTouch = null;
        }
        return true;
    }

    /// <summary>true si le point (pixels écran) est sur la corbeille proposée pendant un déplacement hors édition.</summary>
    bool IsOverTrashZone(int x, int y)
    {
        if (!_vm.ShowTrash || !TrashZone.IsVisible) return false;
        var local = TrashZone.PointFromScreen(new Point(x, y));
        return local.X >= 0 && local.Y >= 0 && local.X <= TrashZone.ActualWidth && local.Y <= TrashZone.ActualHeight;
    }

    /// <summary>true si l'élément est dans la tuile d'une page web (bande de commandes comprise).</summary>
    internal static bool IsInsideWebTile(DependencyObject? hit)
    {
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Controls.WebWidgetView) return true;
        return false;
    }

    /// <summary>Contrôle de niveau audio qui contient cet élément, ou null.</summary>
    static Controls.LevelControl? LevelControlAt(DependencyObject? hit)
    {
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Controls.LevelControl level) return level;
        return null;
    }

    /// <summary>Élément visuel sous le point (pixels écran), ou null.</summary>
    DependencyObject? HitVisual(int x, int y)
    {
        DependencyObject? hit = null;
        // Un élément invisible n'intercepte jamais un appui ; le fond du menu (seul élément à MouseBinding) ne l'intercepte que menu ouvert
        VisualTreeHelper.HitTest(this,
            d => d is UIElement ue && (!ue.IsVisible || (!_vm.MenuOpen && ue.InputBindings.OfType<MouseBinding>().Any()))
                ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
            r => { hit = r.VisualHit; return HitTestResultBehavior.Stop; },
            new PointHitTestParameters(PointFromScreen(new Point(x, y))));
        return hit;
    }

    /// <summary>
    /// Commande d'édition de la case qui contient cet élément (bouton, case vide, emplacement « + »), ou null : barre, dock, menu,
    /// flèche « retour ». Le contexte de données d'un élément de la case est la case elle-même.
    /// </summary>
    internal static ICommand? EditTargetAt(DependencyObject? hit) => TileAt(hit)?.Edit ?? TabAt(hit)?.Edit;

    /// <summary>Onglet de page qui contient cet élément, ou null.</summary>
    internal static TabViewModel? TabAt(DependencyObject? hit)
    {
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: TabViewModel tab }) return tab;
        return null;
    }

    /// <summary>Case (bouton, case vide, emplacement « + », flèche « retour ») qui contient cet élément, ou null.</summary>
    internal static IEditableTile? TileAt(DependencyObject? hit)
    {
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: IEditableTile tile }) return tile;
        return null;
    }

    /// <summary>
    /// Clic droit de la souris sur un bouton ou une case vide : l'éditeur s'ouvre directement dessus. Le clic droit que Windows fabrique
    /// depuis un appui long du doigt est ignoré (l'appui long est déjà traité par <see cref="TouchGestures.LongPressTick"/>) : pas de double ouverture.
    /// </summary>
    void OnDeckRightClick(object sender, MouseButtonEventArgs e)
    {
        if (TouchTrace) Log.Info($"[tactile] clic droit synthétique={IsSyntheticFromTouch()} source={e.OriginalSource?.GetType().Name} menu={_vm.MenuOpen}");
        if (IsSyntheticFromTouch()) { e.Handled = true; return; }
        if (EditTargetAt(e.OriginalSource as DependencyObject) is { } edit && edit.CanExecute(null))
        {
            edit.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>Vrai si le message souris en cours est fabriqué par Windows à partir du toucher (signature 0xFF515700 dans les informations supplémentaires).</summary>
    static bool IsSyntheticFromTouch() => ((long)GetMessageExtraInfo() & 0xFFFFFF00) == 0xFF515700;

    /// <summary>Élément activable qui contient cet élément visuel : bouton, commande d'un MouseBinding, ou barre du haut.</summary>
    (ButtonBase? button, bool bar, ICommand? binding) ActivatableOf(DependencyObject? hit)
    {
        bool bar = false;
        ICommand? binding = null;
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ButtonBase { IsEnabled: true } b) return (b, false, null);
            if (d == DragBar) bar = true;
            if (binding == null && d is UIElement ue)
                binding = ue.InputBindings.OfType<MouseBinding>().FirstOrDefault(m => m.MouseAction == MouseAction.LeftClick)?.Command;
        }
        return (null, bar, binding);
    }

    /// <summary>Types des 8 premiers ancêtres visuels d'un élément (diagnostic).</summary>
    static string Chain(DependencyObject? d)
    {
        var names = new System.Collections.Generic.List<string>();
        for (int i = 0; d != null && i < 8; i++, d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) names.Add(d.GetType().Name);
        return names.Count == 0 ? "aucun" : string.Join("<", names);
    }

    /// <summary>Champ de saisie qui contient cet élément, ou null.</summary>
    static TextBoxBase? FieldAt(DependencyObject? hit)
    {
        for (DependencyObject? d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is TextBoxBase { IsEnabled: true } box) return box;
        return null;
    }

    /// <summary>Active un bouton comme le ferait un clic (commande, bascule), sans événement souris.</summary>
    static void Activate(ButtonBase button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
        else if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
    }
}
