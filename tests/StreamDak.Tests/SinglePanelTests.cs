using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Panneau unique du mode édition et menu posé à côté de sa case (ADR 0056) : petite fenêtre, bords, essai d'une touche.</summary>
[Collection("ui")]
public class SinglePanelTests
{
    readonly WpfHost _host;
    public SinglePanelTests(WpfHost host) { _host = host; }

    DeckDocument Doc => _host.Document;
    Place Root => new(Doc.ActiveProfile.Name, 0);

    static DeckTileViewModel Tile(MainViewModel vm, string label) => vm.Tiles.OfType<DeckTileViewModel>().First(t => t.Label == label);

    MainWindow NewWindow(string theme = "dark")
    {
        _host.Reset();
        _host.SetTheme(theme);
        _host.Run(() => Doc.UpdateSettings(c => c.ReduceMotion = true));      // état final, pas le fondu d'ouverture
        return _host.Run(() => new MainWindow(_host.Services));
    }

    /// <summary>true si rien ne masque l'élément (hors écran, IsVisible est toujours faux).</summary>
    static bool Shown(DependencyObject? d)
    {
        for (; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement { Visibility: not Visibility.Visible } and not Window) return false;
        return true;
    }

    static Rect BoundsOf(FrameworkElement element, MainWindow win)
    {
        var root = (Visual)win.FindName("Root");
        return element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
    }

    [Fact]
    public void InASmallWindowThePanelCoversTheGridOnlyWhileACellIsChosen()
    {
        _host.Reset();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(640, 420); return v; });
        _host.Settle();
        _host.Run(() =>
        {
            double grid = vm.L.GridW;
            vm.IsEdit = true;
            Assert.True(vm.IsPanelOverlay);
            Assert.False(vm.IsPanelOpen);                                     // rien de choisi : la grille est libre
            Assert.Equal(grid, vm.L.GridW, 1);                                // et garde sa taille
            Assert.Equal(0, vm.PanelInset.Right);
            Assert.False(vm.ShowHandle);
            Tile(vm, "Muet").Click.Execute(null);
            Assert.True(vm.IsPanelOpen);
            vm.ClosePanelCommand.Execute(null);
            Assert.False(vm.IsPanelOpen);
            Assert.Equal(-1, vm.Editor!.SelectedIndex);
            Tile(vm, "Muet").Click.Execute(null);
            vm.Editor.IsMultiSelect = true;                                   // sélection de plusieurs touches : le panneau ne cache pas la grille
            Assert.False(vm.IsPanelOpen);
            vm.Resize(1280, 800);
            Assert.False(vm.IsPanelOverlay);
            Assert.True(vm.IsPanelOpen);
        });
    }

    [Theory]
    [InlineData(1280, 800, "dark")]
    [InlineData(1280, 800, "light")]
    [InlineData(1280, 800, "amoled")]
    [InlineData(1280, 800, "tixia")]
    [InlineData(640, 420, "dark")]
    public void TheMenuSitsBesideItsTileInsideTheWindow(int width, int height, string theme)
    {
        var win = NewWindow(theme);
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"menu-case-{width}-{theme}", width, height);
            var cells = _host.Run(() => vm.Tiles.OfType<IEditableTile>().Where(t => t.Edit != null).ToList());
            foreach (var (cell, name) in new[] { (cells[0], "touche"), (cells[^1], "vide") })
            {
                _host.Run(() => cell.Edit!.Execute(null));
                _host.Settle();
                _host.Render(win, $"menu-case-{name}-{width}-{theme}", width, height);
                _host.Run(() =>
                {
                    Assert.True(vm.MenuOpen);
                    var card = BoundsOf((FrameworkElement)win.FindName("MenuCard"), win);
                    var tile = BoundsOf((FrameworkElement)win.DeckGrid.ItemContainerGenerator.ContainerFromItem(vm.MenuTile), win);
                    Assert.True(new Rect(0, vm.L.TopH, width, height - vm.L.TopH).Contains(card), $"{name} : menu {card} dans {width}×{height}");
                    if (width >= 1280)
                    {
                        Assert.False(Rect.Intersect(card, tile) is { Width: > 1, Height: > 1 }, $"{name} : le menu {card} recouvre sa case {tile}");
                        Assert.True(Math.Min(Math.Abs(card.Left - tile.Right), Math.Abs(tile.Left - card.Right)) < 30, "à côté de la case");
                        // Tout tient sans défiler
                        var scroll = WpfHost.Descendants<ScrollViewer>((DependencyObject)win.FindName("MenuCard")).First();
                        Assert.Equal(0, scroll.ScrollableHeight);
                    }
                    foreach (var b in WpfHost.Descendants<Button>((DependencyObject)win.FindName("MenuCard")).Where(b => b.ActualHeight > 0))
                        Assert.True(b.ActualHeight >= 36, $"{b.DataContext} : {b.ActualHeight}");
                    vm.CloseMenuCommand.Execute(null);
                });
            }
            if (cells[^1] is SpacerTileViewModel)                              // petite fenêtre : la page est pleine
            {
            // Une liste plus longue remonte au lieu d'être rognée
            _host.Run(() => { cells[^1].Edit!.Execute(null); QuickEditTests.Pick(vm, "Toutes les actions"); });
            _host.Settle();
            _host.Render(win, $"menu-case-categories-{width}-{theme}", width, height);
            _host.Run(() => Assert.True(new Rect(0, vm.L.TopH, width, height - vm.L.TopH).Contains(BoundsOf((FrameworkElement)win.FindName("MenuCard"), win))));
            }
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }

    [Theory]
    [InlineData(640, 420)]
    [InlineData(1024, 600)]
    [InlineData(1280, 800)]
    public void TheEditDockAndPanelFitTheWindow(int width, int height)
    {
        var win = NewWindow();
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"edition-taille-{width}", width, height);
            _host.Run(() => vm.IsEdit = true);
            _host.Settle();
            _host.Render(win, $"edition-taille-{width}", width, height);
            void DockFits() => _host.Run(() =>
            {
                var dock = BoundsOf((FrameworkElement)win.FindName("Dock"), win);
                Assert.True(dock.Left >= 0 && dock.Right <= width - vm.PanelInset.Right + 0.5, $"dock {dock}");
                Assert.True(((FrameworkElement)win.FindName("TabsScroll")).ActualWidth >= (vm.Editor!.IsMultiSelect ? 0 : 100), "onglets de pages écrasés");
                var undo = WpfHost.Descendants<Button>((DependencyObject)win.FindName("Dock")).First(b => b.Command == vm.Editor.UndoCommand);
                var last = BoundsOf(undo, win);                                // les commandes de sélection s'arrêtent avant « Annuler »
                foreach (var b in WpfHost.Descendants<Button>((DependencyObject)win.FindName("Dock")).Where(b => b.DataContext is MainViewModel && Shown(b)))
                {
                    var at = BoundsOf(b, win);
                    Assert.True(vm.Editor.IsMultiSelect is false || at.Right <= last.Left + 0.5 || at.Left >= last.Left - 0.5, $"{System.Windows.Automation.AutomationProperties.GetName(b)} coupé : {at} / {last}");
                    Assert.True(at.Right <= dock.Right + 0.5, $"{System.Windows.Automation.AutomationProperties.GetName(b)} dépasse du dock : {at} / {dock}");
                }
            });
            DockFits();
            _host.Run(() => Tile(vm, "Muet").Click.Execute(null));
            _host.Settle();
            _host.Render(win, $"edition-taille-touche-{width}", width, height);
            _host.Run(() =>
            {
                var panel = BoundsOf((FrameworkElement)win.FindName("EditPanel"), win);
                Assert.True(new Rect(0, vm.L.TopH, width, height - vm.L.TopH).Contains(panel), $"panneau {panel}");
                var title = win.DeckProps.TitleBox;
                Assert.True(title.ActualWidth > 150 && title.ActualHeight >= 36);
                vm.Editor!.IsMultiSelect = true;
            });
            _host.Settle();
            _host.Render(win, $"edition-taille-selection-{width}", width, height);
            DockFits();
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public async Task TestingAButtonGivesTheKeyboardBackThenReturnsToEditing()
    {
        _host.Reset();
        var shell = new FakeDeckShell();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(shell, new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        _host.Run(() =>
        {
            vm.StartEditing(Root, 0);
            Assert.True(shell.Editing);
            vm.Editor!.Properties.Title = "Essai";
            vm.Editor.Properties.TestCommand.Execute(null);
            Assert.Equal("Essai", Doc.Get(Root, 0)!.Label);                   // l'essai porte sur ce qui est affiché
            Assert.False(shell.Editing);                                      // un raccourci irait sinon au deck lui-même
        });
        await Eventually.True(() => _host.Run(() => shell.Editing), 5);
        _host.Run(() =>
        {
            Assert.True(vm.IsEdit);
            Assert.False(vm.Editor!.Properties.IsTesting);
            Assert.True(vm.HasStatus);                                        // simulation : l'action est annoncée
            vm.EndEditCommand.Execute(null);
        });
    }

    [Fact]
    public async Task ASecondTouchOnTestStopsALongMacroAndLeavingEditModeKeepsTheKeyboardAway()
    {
        _host.Reset();
        var shell = new FakeDeckShell();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(shell, new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        _host.Run(() =>
        {
            Doc.PutButton(Root, 12, new DeckButton { Label = "Longue", Actions = { new DeckAction { Type = "delay", Value = "60000" }, new DeckAction { Type = "media", Value = "stop" } } }, "test");
            vm.StartEditing(Root, 12);
            vm.Editor!.Properties.TestCommand.Execute(null);
            Assert.Equal("Arrêter", vm.Editor.Properties.TestLabel);
        });
        await Eventually.True(() => _host.Run(() => Tile(vm, "Longue").CanStop), 5);
        _host.Run(() => vm.Editor!.Properties.TestCommand.Execute(null));
        await Eventually.True(() => _host.Run(() => shell.Editing && !vm.Editor!.Properties.IsTesting), 5);

        _host.Run(() => vm.Editor!.Properties.TestCommand.Execute(null));
        await Eventually.True(() => _host.Run(() => Tile(vm, "Longue").CanStop), 5);
        _host.Run(() => { vm.Editor!.Properties.TestCommand.Execute(null); vm.EndEditCommand.Execute(null); });
        await Task.Delay(300);                                                // laisse finir l'essai : il ne doit pas reprendre le clavier
        Assert.False(shell.Editing);
    }
}
