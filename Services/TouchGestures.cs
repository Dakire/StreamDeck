using System.Windows.Input;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>Ce qui se trouve sous un doigt.</summary>
/// <param name="Button">Bouton activable (il montre l'état « appuyé »), ou null.</param>
/// <param name="Bar">true sur la barre du haut, hors de ses boutons.</param>
/// <param name="Cell">Case de la grille, ou null.</param>
/// <param name="Tab">Onglet de page, ou null.</param>
/// <param name="WebTile">true dans la tuile d'une page web (bande de commandes comprise).</param>
/// <param name="Grid">true dans le rectangle de la grille, espaces entre les touches compris.</param>
/// <param name="ScrollableTabs">true sur la bande des onglets quand elle déborde.</param>
internal readonly record struct TouchHit(object? Button = null, bool Bar = false, IEditableTile? Cell = null, TabViewModel? Tab = null,
    bool WebTile = false, bool Grid = false, bool ScrollableTabs = false);

/// <summary>
/// Le deck vu par <see cref="TouchGestures"/> : ce que le doigt touche, et les effets des gestes reconnus. Positions en pixels physiques de l'écran.
/// <c>MainWindow</c> l'implémente ; les tests en fournissent une fausse, sans fenêtre.
/// </summary>
internal interface ITouchSurface
{
    /// <summary>Mode édition.</summary>
    bool IsEdit { get; }
    /// <summary>Balayage des pages permis (hors édition, sans menu ni dialogue, réglage allumé).</summary>
    bool CanSwipe { get; }
    /// <summary>Balayage vers le bas permis (dans un dossier).</summary>
    bool CanSwipeBack { get; }
    /// <summary>Une touche est soulevée ou en cours de déplacement.</summary>
    bool IsLifting { get; }
    /// <summary>Durée de l'appui long qui soulève une touche (ms).</summary>
    int LiftDelayMs { get; }
    /// <summary>Mouvement toléré (pixels) pour rester un appui.</summary>
    int Slop { get; }
    /// <summary>Largeur de la grille (DIP).</summary>
    double GridWidth { get; }
    /// <summary>Décalage actuel des onglets qui débordent (DIP).</summary>
    double TabsOffset { get; }
    /// <summary>Élément sous ce point.</summary>
    TouchHit HitAt(int x, int y);
    /// <summary>Point dans le repère fixe de la fenêtre (DIP).</summary>
    (double X, double Y) ToDip(int x, int y);
    /// <summary>true si ce doigt touche encore l'écran.</summary>
    bool InContact(uint id);
    /// <summary>true si cette touche peut être soulevée.</summary>
    bool CanLift(DeckTileViewModel tile);
    /// <summary>true sur la corbeille proposée pendant un déplacement.</summary>
    bool IsOverTrash(int x, int y);
    /// <summary>Zone de bord où se trouve cette abscisse (-1 gauche, +1 droite, 0 ailleurs).</summary>
    int EdgeAt(int x);

    /// <summary>Relâche les doigts confiés à une page web ou à un niveau audio.</summary>
    void ReleaseOtherFingers();
    /// <summary>Montre l'état « appuyé » sur ce bouton (null : sur aucun).</summary>
    void ShowPressed(object? button);
    /// <summary>Le doigt est hors de la page web : elle redevient passive.</summary>
    void LeaveWebPage();
    /// <summary>Allume ou éteint la minuterie qui appelle <see cref="TouchGestures.LongPressTick"/>.</summary>
    void WatchLongPress(bool on);
    /// <summary>Allume ou éteint la minuterie qui appelle <see cref="TouchGestures.EdgeTick"/>.</summary>
    void WatchEdge(bool on);
    /// <summary>Fait défiler les onglets : décalage au moment de l'appui (DIP), puis déplacement du doigt (pixels).</summary>
    void ScrollTabs(double from, int pixels);
    /// <summary>Déplace la fenêtre sous le doigt ; <paramref name="first"/> au premier mouvement.</summary>
    void DragWindow(int x, int y, bool first);
    /// <summary>Appui bref : active ce qui est sous le doigt.</summary>
    void Tap(int x, int y);
    /// <summary>Appui long : ouvre l'édition d'une case.</summary>
    void Edit(ICommand command);
    /// <summary>Même effet, une fois le message du doigt traité.</summary>
    void EditLater(ICommand command);

    /// <summary>Soulève cette touche ; false si elle ne peut pas l'être.</summary>
    bool Lift(DeckTileViewModel tile);
    /// <summary>Repose la touche soulevée sans rien modifier.</summary>
    void CancelLift();
    /// <summary>Début du glissement d'une touche.</summary>
    void BeginDrag(DeckTileViewModel tile);
    /// <summary>La touche suit le doigt au-dessus de cette case ; <paramref name="overTrash"/> : null si la corbeille n'est pas proposée.</summary>
    void DragOver(int x, int y, IEditableTile? cell, bool? overTrash);
    /// <summary>Fin du glissement.</summary>
    void EndDrag();
    /// <summary>Touche soulevée tenue au bord : page voisine.</summary>
    void FlipPage(int side);
    /// <summary>Touche soulevée lâchée sur la corbeille.</summary>
    void DropOnTrash(DeckTileViewModel tile);
    /// <summary>Touche soulevée lâchée sur une case.</summary>
    void DropLifted(DeckTileViewModel tile, IEditableTile cell);
    /// <summary>Touche soulevée lâchée sur l'onglet de cette page.</summary>
    void DropLiftedOnPage(DeckTileViewModel tile, int page);
    /// <summary>Mode édition : touche lâchée sur une case.</summary>
    void MoveTile(DeckTileViewModel tile, IEditableTile cell);
    /// <summary>Mode édition : touche lâchée sur l'onglet de cette page.</summary>
    void MoveTileToPage(DeckTileViewModel tile, int page);
    /// <summary>Mode édition : onglet lâché sur un autre.</summary>
    void MoveTab(int from, int to);

    /// <summary>La page suit le doigt (déplacement horizontal, DIP).</summary>
    void FollowSwipe(double dx);
    /// <summary>Fin du balayage : page suivante (+1), précédente (-1), ou retour en place (0).</summary>
    void EndSwipe(int direction);
    /// <summary>Balayage vers le bas abouti : dossier parent.</summary>
    void SwipeBack();
}

/// <summary>
/// Reconnaissance des gestes du deck, sans fenêtre ni Win32 (ADR 0052) : appui, appui long, soulèvement et déplacement d'une touche, balayage des pages,
/// défilement et déplacement des onglets, déplacement de la fenêtre par sa barre. La fenêtre lui donne les positions du doigt et réalise les effets
/// (<see cref="ITouchSurface"/>).
/// </summary>
internal sealed class TouchGestures(ITouchSurface surface)
{
    /// <summary>Largeur (DIP) de la zone de bord qui change de page pendant un déplacement.</summary>
    public const double EdgeZoneDip = 72;
    /// <summary>Première bascule au bord, puis une page à cet intervalle tant que le doigt reste (ms).</summary>
    public const long EdgeFirstMs = 500, EdgeRepeatMs = 900;

    readonly SwipeGesture _swipe = new();
    uint _swipeId;
    bool _onBar, _barDragging;
    DeckTileViewModel? _dragTile;         // touche saisie au doigt (mode édition, ou soulevée)
    bool _dragging, _draggingTab;
    TabViewModel? _dragTab;               // onglet tenu en mode édition : le lâcher sur un autre onglet change son rang
    DeckTileViewModel? _liftCandidate;    // touche sous le doigt qui sera soulevée par l'appui long (déplacement hors édition)
    DeckTileViewModel? _lifted;           // touche soulevée, doigt encore posé
    ICommand? _liftFallback;              // relâchée sans avoir glissé, la touche soulevée ouvre l'éditeur de sa case
    ICommand? _pressEdit;                 // édition de la case sous le doigt (appui long), null si la case ne s'édite pas
    double? _tabsFrom;                    // défilement des onglets : décalage au moment de l'appui (null : doigt ailleurs)
    long _edgeSince;                      // arrivée du doigt dans la zone d'un bord
    int _edgeSide;                        // -1 gauche, +1 droite, 0 hors zone
    bool _edgeFlipped;
    int _lastDragX;

    /// <summary>Doigt suivi, appui et appui long.</summary>
    public TapRecognizer Tapping { get; } = new();

    /// <summary>true tant qu'un doigt est suivi (posé, pas encore relâché).</summary>
    public bool Tracking => Tapping.Tracking;

    /// <summary>true si une touche soulevée est tenue par le doigt.</summary>
    public bool HoldsTile => _lifted != null;

    /// <summary>Côté de la zone de bord où se trouve le doigt (-1, 0, +1).</summary>
    public static int EdgeSide(double xDip, double widthDip) => xDip <= EdgeZoneDip ? -1 : xDip >= widthDip - EdgeZoneDip ? 1 : 0;

    /// <summary>Oublie le doigt suivi et repose tout ce qu'il tenait, sans rien modifier.</summary>
    public void Reset()
    {
        surface.ReleaseOtherFingers();
        Tapping.Cancel();
        surface.ShowPressed(null);
        _tabsFrom = null;
        DropLongPress();
        _barDragging = false;
        _dragTile = null;
        _dragging = _draggingTab = false;
        _liftCandidate = _lifted = null;
        _liftFallback = null;
        StopEdge();
        EndSwipe(0);
        surface.CancelLift();
        surface.EndDrag();
    }

    /// <summary>Le doigt appartient à un autre contrôle (niveau audio, poignée de taille) : plus d'appui long en attente.</summary>
    public void DropLongPress()
    {
        surface.WatchLongPress(false);
        _pressEdit = null;
    }

    /// <summary>Un doigt se pose.</summary>
    public void Down(uint id, int x, int y, long now)
    {
        // Un doigt suivi qui ne touche plus l'écran (relâchement jamais reçu) ne doit pas bloquer les appuis suivants
        if (Tapping.TrackedId is { } old && (old == id || !surface.InContact(old))) Reset();
        // La page suit déjà un doigt : un autre ne la reprend pas, et ne la laisse pas décalée
        if (Swiping)
        {
            if (id != _swipeId && surface.InContact(_swipeId)) return;
            EndSwipe(0);
        }
        var hit = surface.HitAt(x, y);
        // Un toucher sur le cadre web actif lui a déjà été transmis : celui-ci est ailleurs. Hors de la tuile web, la page redevient passive
        if (!hit.WebTile) surface.LeaveWebPage();
        bool tracked = Tapping.Tracking;   // un second doigt est ignoré
        BeginSwipe(id, x, y, now, hit, tracked);
        Tapping.Slop = surface.Slop;
        Tapping.Down(id, x, y, now);
        if (tracked) { DropLongPress(); _liftCandidate = null; return; }   // ce que tient le premier doigt reste tenu
        _onBar = hit.Bar;
        surface.ShowPressed(hit.Button);   // retour visuel immédiat, avant l'action qui part au relâchement
        // Onglets qui débordent, hors édition (en édition, glisser un onglet le déplace) : le doigt les fait défiler
        _tabsFrom = !surface.IsEdit && hit.ScrollableTabs ? surface.TabsOffset : null;
        _barDragging = false;
        _dragging = _draggingTab = false;
        _dragTile = surface.IsEdit ? hit.Cell as DeckTileViewModel : null;   // glisser une touche pour la déplacer
        _dragTab = surface.IsEdit && _dragTile == null ? hit.Tab : null;
        // Appui long : sur une case qui s'édite
        _pressEdit = hit.Cell?.Edit ?? hit.Tab?.Edit;
        // Hors édition, appui long sur un bouton : il se soulève (seuil réglable) au lieu d'ouvrir l'éditeur tout de suite
        _liftCandidate = hit.Cell as DeckTileViewModel;
        if (_liftCandidate != null && surface.CanLift(_liftCandidate)) Tapping.LongPressThresholdMs = surface.LiftDelayMs; else _liftCandidate = null;
        surface.WatchLongPress(_pressEdit != null || _liftCandidate != null);
    }

    /// <summary>Un doigt bouge.</summary>
    public void Move(uint id, int x, int y, long now)
    {
        if (MoveSwipe(id, x, y, now) || !Tapping.Move(id, x, y)) return;
        surface.WatchLongPress(false);   // le doigt glisse : défilement ou déplacement, pas un appui long
        surface.ShowPressed(null);
        if (_tabsFrom is { } from) surface.ScrollTabs(from, x - Tapping.Origin.X);
        if (_onBar)
        {
            surface.DragWindow(x, y, first: !_barDragging);
            _barDragging = true;
        }
        if (_dragTile != null)
        {
            if (!_dragging) surface.BeginDrag(_dragTile);
            _dragging = true;
        }
        if (_dragging)
        {
            surface.DragOver(x, y, surface.HitAt(x, y).Cell, _lifted != null ? surface.IsOverTrash(x, y) : null);
            if (_lifted != null) { _lastDragX = x; surface.WatchEdge(true); }
        }
        if (_dragTab != null) _draggingTab = true;
    }

    /// <summary>Un doigt se relève.</summary>
    public void Up(uint id, int x, int y, long now)
    {
        if (UpSwipe(id, x, y, now)) return;
        if (Tapping.TrackedId is { } held && held != id) return;   // un second doigt se relève : ce que tient le premier n'est pas déposé
        surface.WatchLongPress(false);
        if (Tapping.TrackedId == id) { surface.ShowPressed(null); _tabsFrom = null; }
        if (_draggingTab && _dragTab is { } movedTab)
        {
            // Relâché après un glissement depuis un onglet : la page prend le rang de l'onglet sous le doigt
            var onTab = surface.HitAt(x, y).Tab;
            Tapping.Up(id, x, y);
            _draggingTab = false;
            _dragTab = null;
            if (onTab != null && onTab.Index != movedTab.Index) surface.MoveTab(movedTab.Index, onTab.Index);
            return;
        }
        _dragTab = null;
        bool barDragged = _barDragging;
        _barDragging = false;
        if (_lifted is { } lifted) { DropLiftedTile(lifted, id, x, y); return; }
        if (_dragging && _dragTile is { } dragged)
        {
            // Mode édition : déposée sur la case sous le doigt, ou sur un onglet (change de page)
            var under = surface.HitAt(x, y);
            Tapping.Up(id, x, y);
            _dragging = false;
            _dragTile = null;
            surface.EndDrag();
            if (under.Cell != null) surface.MoveTile(dragged, under.Cell);
            else if (under.Tab != null) surface.MoveTileToPage(dragged, under.Tab.Index);
            return;
        }
        if (Tapping.Up(id, x, y) && !barDragged) surface.Tap(x, y);   // un appui long consommé n'est pas un appui : l'action ne s'exécute pas
    }

    /// <summary>Touche soulevée (appui long hors édition) : déposée sur la corbeille, une case ou un onglet ; relâchée ailleurs, rien n'est modifié.</summary>
    void DropLiftedTile(DeckTileViewModel lifted, uint id, int x, int y)
    {
        StopEdge();
        bool moved = _dragging;
        bool trash = moved && surface.IsOverTrash(x, y);
        var under = moved ? surface.HitAt(x, y) : default;
        var fallback = _liftFallback;
        Tapping.Up(id, x, y);
        _dragging = false;
        _dragTile = _lifted = null;
        _liftFallback = null;
        if (!moved)
        {
            surface.CancelLift();
            if (fallback != null && fallback.CanExecute(null)) surface.EditLater(fallback);
        }
        else if (trash) surface.DropOnTrash(lifted);
        else if (under.Cell != null) surface.DropLifted(lifted, under.Cell);
        else if (under.Tab != null) surface.DropLiftedOnPage(lifted, under.Tab.Index);
        else surface.CancelLift();
    }

    /// <summary>Le doigt est peut-être resté immobile assez longtemps : la touche se soulève, ou l'éditeur s'ouvre sur la case (une seule fois par appui).</summary>
    public void LongPressTick(long now)
    {
        if (Tapping.TrackedId is not { } held) { surface.WatchLongPress(false); return; }
        // Toucher annulé par Windows (geste système, rejet de paume) : aucun relâchement n'arrive, l'appui long ne doit pas se déclencher doigt levé
        if (!surface.InContact(held)) { Reset(); return; }
        if (!Tapping.TryLongPress(now)) return;
        surface.ShowPressed(null);
        var edit = _pressEdit;
        DropLongPress();
        _swipe.Cancel();   // doigt tenu : plus de balayage
        if (_liftCandidate != null && surface.Lift(_liftCandidate))
        {
            // Si le doigt se relève sans glisser, l'éditeur de la case s'ouvre alors (voir le relâchement)
            _lifted = _dragTile = _liftCandidate;
            _liftCandidate = null;
            _liftFallback = edit;
            return;
        }
        if (edit != null && edit.CanExecute(null)) surface.Edit(edit);
    }

    /// <summary>Touche soulevée tenue près d'un bord : change de page après un court délai, puis régulièrement tant que le doigt y reste.</summary>
    public void EdgeTick(long now)
    {
        if (_lifted == null && !surface.IsLifting) { StopEdge(); return; }
        int side = surface.EdgeAt(_lastDragX);
        if (side == 0 || side != _edgeSide) { _edgeSide = side; _edgeSince = side == 0 ? 0 : now; return; }
        if (now - _edgeSince < (_edgeFlipped ? EdgeRepeatMs : EdgeFirstMs)) return;
        _edgeSince = now;
        _edgeFlipped = true;
        surface.FlipPage(side);
    }

    void StopEdge()
    {
        surface.WatchEdge(false);
        _edgeSince = 0;
        _edgeSide = 0;
        _edgeFlipped = false;
    }

    // ---------- balayage des pages ----------

    /// <summary>
    /// Le doigt peut devenir un balayage s'il est sur la grille (pas sur une page web, qui garde son défilement), si le balayage est permis et si c'est le
    /// seul doigt suivi. Le geste reste « indécis » tant qu'il bouge peu : l'appui et l'appui long gardent leur comportement.
    /// </summary>
    void BeginSwipe(uint id, int x, int y, long now, TouchHit hit, bool tracked)
    {
        _swipe.Cancel();
        if (tracked || !surface.CanSwipe || !hit.Grid || hit.WebTile) return;
        var at = surface.ToDip(x, y);   // la grille elle-même est décalée pendant le geste : repère fixe de la fenêtre
        _swipe.Begin(at.X, at.Y, now, surface.GridWidth, surface.CanSwipeBack);
        _swipeId = id;
    }

    bool Swiping => _swipe.State is SwipeState.Swiping or SwipeState.SwipingDown;

    /// <summary>
    /// Doigt du balayage : tant qu'il est indécis, le reste du traitement continue ; reconnu, la page suit le doigt, et la touche d'origine ne fait rien
    /// (ni action, ni appui long, ni menu). Retourne true si le mouvement a été traité ici.
    /// </summary>
    bool MoveSwipe(uint id, int x, int y, long now)
    {
        if (!_swipe.Active || id != _swipeId) return false;
        var at = surface.ToDip(x, y);
        bool was = Swiping;
        _swipe.Move(at.X, at.Y, now);
        if (!Swiping) return false;
        if (!surface.CanSwipe) { EndSwipe(0); return false; }   // un menu s'est ouvert entre-temps
        if (!was)
        {
            // Balayage reconnu : l'état « touche enfoncée » est abandonné proprement
            Tapping.Cancel();
            surface.ShowPressed(null);
            DropLongPress();
            _liftCandidate = null;
            _dragTile = null;
            _onBar = false;
        }
        if (_swipe.State == SwipeState.Swiping) surface.FollowSwipe(_swipe.DeltaX);
        return true;
    }

    bool UpSwipe(uint id, int x, int y, long now)
    {
        if (!_swipe.Active || id != _swipeId) return false;
        var at = surface.ToDip(x, y);
        bool swiping = Swiping;
        int direction = _swipe.End(at.X, at.Y, now);
        if (!swiping) return false;
        if (direction == SwipeGesture.Back) { _swipe.Cancel(); surface.SwipeBack(); }
        else EndSwipe(direction);
        return true;
    }

    void EndSwipe(int direction)
    {
        _swipe.Cancel();
        surface.EndSwipe(direction);
    }
}
