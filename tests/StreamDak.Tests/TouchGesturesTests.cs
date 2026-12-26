using System.Collections.Generic;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Gestes du doigt sur le deck, rejoués sans fenêtre ni écran : ce que chaque suite de positions déclenche, et surtout ce qu'elle ne déclenche pas.</summary>
public class TouchGesturesTests
{
    /// <summary>Deck fictif de 1000 × 600 : barre du haut (y &lt; 50), touches A (x &lt; 200), B et une page web, onglets en bas (y &gt; 500).</summary>
    sealed class FakeSurface : ITouchSurface
    {
        public readonly List<string> Log = new();
        public readonly DeckTileViewModel A = Tile("A"), B = Tile("B");
        public readonly TabViewModel Tab0 = new() { Text = "Un", Index = 0, Command = Nothing }, Tab1 = new() { Text = "Deux", Index = 1, Command = Nothing };
        public bool Contact = true, Trash, TabsOverflow, LongPressRunning, EdgeRunning;

        static RelayCommand Nothing => new(() => { });
        static DeckTileViewModel Tile(string name) => new() { Label = name, Click = Nothing, Edit = Nothing };

        public bool IsEdit { get; set; }
        public bool CanSwipe { get; set; } = true;
        public bool CanSwipeBack { get; set; }
        public bool IsLifting { get; set; }
        public int LiftDelayMs { get; set; } = 400;
        public int Slop => 12;
        public double GridWidth => 1000;
        public double TabsOffset => 30;

        public TouchHit HitAt(int x, int y) => y switch
        {
            < 50 => new(Bar: true),
            > 500 => new(Button: x < 500 ? Tab0 : Tab1, Tab: x < 500 ? Tab0 : Tab1, ScrollableTabs: TabsOverflow),
            _ => x < 200 ? new(Button: A, Cell: A, Grid: true) : x < 400 ? new(Button: B, Cell: B, Grid: true) : x < 600 ? new(WebTile: true, Grid: true) : new(Grid: true),
        };
        public (double X, double Y) ToDip(int x, int y) => (x, y);
        public bool InContact(uint id) => Contact;
        public bool CanLift(DeckTileViewModel tile) => !IsEdit;
        public bool IsOverTrash(int x, int y) => Trash;
        public int EdgeAt(int x) => TouchGestures.EdgeSide(x, 1000);

        void Add(string what) => Log.Add(what);
        string Name(IEditableTile? c) => (c as DeckTileViewModel)?.Label ?? "-";
        public void ReleaseOtherFingers() { }
        public void ShowPressed(object? button) => Pressed = button;
        public object? Pressed;
        public void LeaveWebPage() => Add("quitte la page web");
        public void WatchLongPress(bool on) => LongPressRunning = on;
        public void WatchEdge(bool on) => EdgeRunning = on;
        public void ScrollTabs(double from, int pixels) => Add($"onglets {from}{pixels:+0;-0}");
        public void DragWindow(int x, int y, bool first) => Add(first ? "fenêtre saisie" : "fenêtre");
        public void Tap(int x, int y) => Add("appui");
        public void Edit(ICommand command) => Add("éditer");
        public void EditLater(ICommand command) => Add("éditer après");
        public bool Lift(DeckTileViewModel tile) { Add($"soulève {tile.Label}"); return IsLifting = true; }
        public void CancelLift() { if (IsLifting) Add("repose"); IsLifting = false; }
        public void BeginDrag(DeckTileViewModel tile) => Add($"glisse {tile.Label}");
        public void DragOver(int x, int y, IEditableTile? cell, bool? overTrash) => Add($"sur {Name(cell)}");
        public void EndDrag() { }
        public void FlipPage(int side) => Add($"page {side:+0;-0}");
        public void DropOnTrash(DeckTileViewModel tile) => Add($"jette {tile.Label}");
        public void DropLifted(DeckTileViewModel tile, IEditableTile cell) => Add($"pose {tile.Label} sur {Name(cell)}");
        public void DropLiftedOnPage(DeckTileViewModel tile, int page) => Add($"pose {tile.Label} page {page}");
        public void MoveTile(DeckTileViewModel tile, IEditableTile cell) => Add($"déplace {tile.Label} sur {Name(cell)}");
        public void MoveTileToPage(DeckTileViewModel tile, int page) => Add($"déplace {tile.Label} page {page}");
        public void MoveTab(int from, int to) => Add($"onglet {from} vers {to}");
        public void FollowSwipe(double dx) => Add($"suit {dx:0}");
        public void EndSwipe(int direction) { if (direction != 0) Add($"balayage {direction:+0;-0}"); }
        public void SwipeBack() => Add("dossier parent");
    }

    readonly FakeSurface _deck = new();
    readonly TouchGestures _touch;
    public TouchGesturesTests() => _touch = new TouchGestures(_deck);

    void Expect(params string[] log)
    {
        _deck.Log.RemoveAll(l => l == "quitte la page web");
        Assert.Equal(log, _deck.Log);
        _deck.Log.Clear();
    }

    [Fact]
    public void AShortTouchPressesTheKeyThenActivatesIt()
    {
        _touch.Down(1, 100, 100, 0);
        Assert.Same(_deck.A, _deck.Pressed);
        _touch.Move(1, 105, 104, 40);      // tremblement : reste un appui
        _touch.Up(1, 105, 104, 80);
        Assert.Null(_deck.Pressed);
        Assert.False(_touch.Tracking);
        Expect("appui");
    }

    [Fact]
    public void ALongTouchLiftsTheKeyAndReleasingItInPlaceOpensItsEditor()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.LongPressTick(399);
        Expect();
        _touch.LongPressTick(400);
        Assert.False(_deck.LongPressRunning);
        Assert.True(_touch.HoldsTile);
        _touch.LongPressTick(900);         // une seule fois par appui
        _touch.Up(1, 100, 100, 950);
        Expect("soulève A", "repose", "éditer après");
    }

    [Theory]
    [InlineData(300, 100, false, "pose A sur B")]
    [InlineData(700, 520, false, "pose A page 1")]
    [InlineData(300, 100, true, "jette A")]        // la corbeille l'emporte sur la case qu'elle recouvre
    [InlineData(700, 300, false, "repose")]
    public void ALiftedKeyIsDroppedWhereTheFingerLeaves(int x, int y, bool trash, string expected)
    {
        _touch.Down(1, 100, 100, 0);
        _touch.LongPressTick(400);
        _touch.Move(1, x, y, 500);
        _deck.Trash = trash;
        _deck.Log.Clear();
        _touch.Up(1, x, y, 600);
        Assert.False(_touch.HoldsTile);
        Assert.False(_deck.EdgeRunning);
        Expect(expected);
    }

    [Fact]
    public void AKeyHeldAtTheEdgeTurnsPagesAfterADelayThenRegularly()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.LongPressTick(400);
        _touch.Move(1, 980, 100, 500);
        Assert.True(_deck.EdgeRunning);
        _deck.Log.Clear();
        foreach (long t in new long[] { 1000, 1400, 1500, 2300, 2400 }) _touch.EdgeTick(t);
        Expect("page +1", "page +1");      // 500 ms après l'arrivée au bord, puis 900 ms plus tard
    }

    [Fact]
    public void TheFirstDelayAtTheEdgeIsTheSameForEveryKeyMoved()
    {
        for (long start = 0; start <= 10_000; start += 10_000)
        {
            _touch.Down(1, 100, 100, start);
            _touch.LongPressTick(start + 400);
            _touch.Move(1, 980, 100, start + 500);
            _deck.Log.Clear();
            _touch.EdgeTick(start + 1000);
            _touch.EdgeTick(start + 1500);
            Expect("page +1");
            _touch.Up(1, 700, 300, start + 1600);
            _deck.Log.Clear();
        }
    }

    [Fact]
    public void ASecondFingerNeverDropsTheKeyHeldByTheFirst()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.LongPressTick(400);
        _touch.Move(1, 300, 100, 500);
        _touch.Down(2, 700, 300, 550);
        _touch.Up(2, 700, 300, 600);
        Assert.True(_touch.HoldsTile);
        _deck.Log.Clear();
        _touch.Move(1, 300, 110, 650);
        _touch.Up(1, 300, 110, 700);
        Expect("sur B", "pose A sur B");
    }

    [Fact]
    public void ASecondFingerLeavesThePageUnderTheSwipingFinger()
    {
        _touch.Down(1, 390, 200, 0);
        _touch.Move(1, 300, 205, 60);
        _touch.Down(2, 100, 300, 70);
        _touch.Up(2, 100, 300, 90);
        _touch.Up(1, 200, 205, 120);
        Expect("suit -90", "balayage +1");     // la page va au bout, la touche sous le second doigt ne fait rien
    }

    [Fact]
    public void AHorizontalSwipeChangesPageAndNeverActivatesTheKey()
    {
        _touch.Down(1, 390, 200, 0);
        _touch.Move(1, 300, 205, 60);
        Assert.False(_touch.Tracking);
        Assert.Null(_deck.Pressed);
        Assert.False(_deck.LongPressRunning);
        _touch.Up(1, 200, 205, 120);
        Expect("suit -90", "balayage +1");
    }

    [Fact]
    public void ADownwardSwipeInAFolderGoesBackToTheParent()
    {
        _deck.CanSwipeBack = true;
        _touch.Down(1, 100, 100, 0);
        _touch.Move(1, 102, 160, 50);
        _touch.Up(1, 102, 260, 100);
        Expect("dossier parent");
    }

    [Fact]
    public void AVerticalMoveOutsideAFolderDoesNothing()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.Move(1, 102, 200, 50);
        _touch.Up(1, 102, 260, 100);
        Expect();
    }

    [Fact]
    public void AMenuOpenedDuringTheSwipeCancelsIt()
    {
        _touch.Down(1, 390, 200, 0);
        _deck.CanSwipe = false;
        _touch.Move(1, 200, 200, 50);
        _touch.Up(1, 100, 200, 90);
        Expect();
    }

    [Fact]
    public void ATouchThatWindowsCancelledNeverTriggersALongPressNorBlocksTheNextOne()
    {
        _touch.Down(1, 100, 100, 0);
        _deck.Contact = false;             // doigt levé sans relâchement reçu
        _touch.LongPressTick(600);
        Assert.False(_touch.Tracking);
        Assert.Null(_deck.Pressed);
        Expect();

        _touch.Down(2, 100, 100, 1000);
        _touch.Down(3, 300, 100, 1100);    // le doigt 2 est perdu à son tour : le 3 le remplace
        _touch.Up(3, 300, 100, 1150);
        Expect("appui");
    }

    [Fact]
    public void ASecondFingerIsIgnored()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.Down(2, 300, 100, 20);
        Assert.Same(_deck.A, _deck.Pressed);
        _touch.Up(2, 300, 100, 60);
        Expect();
        _touch.Up(1, 100, 100, 90);
        Expect("appui");
    }

    [Fact]
    public void OnlyATouchOutsideTheWebPageMakesItPassiveAndItsScrollIsNotASwipe()
    {
        _touch.Down(1, 500, 200, 0);
        Assert.Empty(_deck.Log);
        _touch.Move(1, 420, 200, 40);
        _touch.Up(1, 420, 200, 80);
        Assert.Empty(_deck.Log);
        _touch.Down(2, 100, 100, 200);
        Assert.Contains("quitte la page web", _deck.Log);
    }

    [Fact]
    public void EditModeDragsKeysAndTabsInsteadOfSwiping()
    {
        _deck.IsEdit = true;
        _deck.CanSwipe = false;
        _touch.Down(1, 100, 100, 0);
        _touch.Move(1, 300, 100, 50);
        _touch.Up(1, 300, 100, 90);
        Expect("glisse A", "sur B", "déplace A sur B");

        _touch.Down(1, 100, 100, 200);
        _touch.Move(1, 700, 520, 250);
        _touch.Up(1, 700, 520, 290);
        Expect("glisse A", "sur -", "déplace A page 1");

        _touch.Down(1, 100, 520, 400);
        _touch.Move(1, 700, 520, 450);
        _touch.Up(1, 700, 520, 490);
        Expect("onglet 0 vers 1");

        _touch.Down(1, 100, 100, 600);     // appui long en édition : le menu de la case, tout de suite
        _touch.LongPressTick(600 + TapRecognizer.LongPressMs);
        _touch.Up(1, 100, 100, 1200);
        Expect("éditer");
    }

    [Fact]
    public void TheTopBarMovesTheWindowAndOverflowingTabsScroll()
    {
        _touch.Down(1, 500, 20, 0);
        _touch.Move(1, 540, 20, 20);
        _touch.Move(1, 580, 20, 40);
        _touch.Up(1, 580, 20, 60);
        Expect("fenêtre saisie", "fenêtre");

        _deck.TabsOverflow = true;
        _touch.Down(1, 600, 520, 100);
        _touch.Move(1, 550, 520, 120);
        _touch.Up(1, 550, 520, 140);
        Expect("onglets 30-50");
    }

    [Fact]
    public void ResetPutsBackWhatTheFingerHeldWithoutChangingAnything()
    {
        _touch.Down(1, 100, 100, 0);
        _touch.LongPressTick(400);
        _touch.Move(1, 300, 100, 500);
        _deck.Log.Clear();
        _touch.Reset();
        Assert.False(_touch.Tracking || _touch.HoldsTile || _deck.EdgeRunning || _deck.LongPressRunning);
        _touch.Up(1, 300, 100, 600);       // le relâchement tardif n'a plus d'effet
        Expect("repose");
    }
}
