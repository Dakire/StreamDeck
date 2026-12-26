using System.Linq;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.Actions;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Fluidité de la navigation (AUDIT-3 lot 1) : tuiles réutilisées d'une page à l'autre, onglets mis à jour en place, onglet actif visible,
/// fil d'Ariane, cycle du thème, réglage d'animations de Windows suivi.
/// </summary>
[Collection("ui")]
public class NavigationFluencyTests
{
    readonly WpfHost _host;
    public NavigationFluencyTests(WpfHost host) => _host = host;

    static DeckButton Btn(string label, string type = "hotkey", string value = "ctrl+c") =>
        new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = type, Value = value } } };

    static DeckConfig Config(int pages = 2)
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark", Fullscreen = false };
        var profile = new DeckProfile { Name = "P", Columns = 3, Rows = 2 };
        profile.Pages.Add(new DeckPage { Name = "A", Buttons = { Btn("A1"), Btn("A2"), DeckDocument.NewFolder("Dossier") } });
        profile.Pages.Add(new DeckPage { Name = "B", Buttons = { Btn("B1"), Btn("B2", "hotkey", "ctrl+v") } });
        for (int i = 2; i < pages; i++) profile.Pages.Add(new DeckPage { Name = "Page numéro " + i, Buttons = { Btn("X" + i) } });
        cfg.Profiles.Add(profile);
        return cfg;
    }

    MainViewModel NewDeck(DeckConfig cfg)
    {
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    static DeckTileViewModel Tile(MainViewModel vm, string label) => vm.Tiles.OfType<DeckTileViewModel>().First(t => t.Label == label);

    [Fact]
    public void ChangingPageReusesTheTilesAndTheirCommandsTargetTheNewPage()
    {
        var vm = NewDeck(Config());
        _host.Run(() =>
        {
            var first = vm.Tiles[0];
            vm.Tabs[1].Command.Execute(null);
            Assert.Same(first, vm.Tiles[0]);                                   // même tuile, même conteneur
            var tile = Assert.IsType<DeckTileViewModel>(vm.Tiles[0]);
            Assert.Equal("B1", tile.Label);
            Assert.Equal("B1", tile.Face.Label);
            Assert.True(vm.TryGetSlot(tile, out var place, out var index));
            Assert.Equal(1, place.Page);
            Assert.Equal(0, index);
        });

        // La commande de la tuile réutilisée exécute le bouton de la page affichée
        var keyboard = (SimulatedPlatform)_host.Services.GetRequiredService<PlatformServices>().Keyboard;
        int before = keyboard.Log.Count;
        _host.Run(() => Tile(vm, "B2").Click.Execute(null));
        var limit = System.DateTime.UtcNow.AddSeconds(5);
        while (keyboard.Log.Count == before && System.DateTime.UtcNow < limit) _host.Settle();
        Assert.Contains("ctrl+v", string.Join(" ", keyboard.Log.Skip(before)));
    }

    /// <summary>Même grille, page suivante : ni les dimensions ni une touche identique ne sont republiées, seules les touches différentes sont redessinées.</summary>
    [Fact]
    public void ChangingPageOnlyRedrawsWhatDiffers()
    {
        var cfg = Config();
        cfg.Profiles[0].Pages[1].Buttons[0] = Btn("A1");   // même touche que la première de la page A
        var vm = NewDeck(cfg);
        _host.Run(() =>
        {
            var changed = new System.Collections.Generic.List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            var faces = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 2; i++)
            {
                int at = i;
                ((DeckTileViewModel)vm.Tiles[at]).PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeckTileViewModel.Face)) faces.Add(at); };
            }
            vm.Tabs[1].Command.Execute(null);
            Assert.Equal("B2", ((DeckTileViewModel)vm.Tiles[1]).Face.Label);
            Assert.Equal(new[] { 1 }, faces);
            Assert.DoesNotContain(nameof(MainViewModel.L), changed);

            vm.Resize(1200, 700);   // une vraie nouvelle taille est bien publiée
            Assert.Contains(nameof(MainViewModel.L), changed);
        });
    }

    [Fact]
    public void AReusedFolderTileOpensTheFolderAndATileBusyRunningIsNotReused()
    {
        var vm = NewDeck(Config());
        _host.Run(() =>
        {
            var busy = Tile(vm, "A1");
            busy.RunState = TileRunState.Success;                              // retour d'exécution en cours d'affichage
            vm.Tabs[1].Command.Execute(null);
            Assert.DoesNotContain(busy, vm.Tiles);                             // jamais le retour d'un bouton sur le bouton d'une autre page
            vm.Tabs[0].Command.Execute(null);
            Tile(vm, "Dossier").Click.Execute(null);
            Assert.True(vm.InFolder);
        });
    }

    [Fact]
    public void NavigatingUpdatesTheActiveTabInPlace()
    {
        var vm = NewDeck(Config());
        _host.Run(() =>
        {
            var tabs = vm.Tabs.ToList();
            vm.Tabs[1].Command.Execute(null);
            Assert.Equal(tabs, vm.Tabs.ToList());                              // mêmes onglets
            Assert.False(tabs[0].IsActive);
            Assert.True(tabs[1].IsActive);
            Assert.EndsWith("page courante", tabs[1].AutomationName);
            _host.Document.RenamePage("P", 1, "Bis");                          // la liste change : les onglets sont reconstruits
            Assert.Equal("Bis", vm.Tabs[1].Text);
        });
    }

    [Fact]
    public void TheBreadcrumbNamesThePageBeforeTheFolder()
    {
        var vm = NewDeck(Config());
        _host.Run(() => Tile(vm, "Dossier").Click.Execute(null));
        Assert.Equal("A › Dossier", _host.Run(() => vm.PathText));
    }

    [Fact]
    public void TheThemeMenuCyclesThroughEveryThemeIncludingTixia()
    {
        Assert.Equal("dark", MainViewModel.NextTheme("system"));
        Assert.Equal("tixia", MainViewModel.NextTheme("light"));
        Assert.Equal("system", MainViewModel.NextTheme("tixia"));
        Assert.Equal("system", MainViewModel.NextTheme("inconnu"));
        Assert.Equal("TIXIA", MainViewModel.ThemeLabel("tixia"));
        Assert.Equal(ConfigNormalizer.Themes.OrderBy(t => t), MainViewModel.ThemeCycle.OrderBy(t => t));
    }

    [Fact]
    public void TheWindowsAnimationSettingIsFollowedWithoutRestart()
    {
        _host.Run(() =>
        {
            Motion.Apply(false);
            Motion.Update(false);                                              // Windows coupe les effets d'animation
            Assert.False(Motion.Enabled);
            Assert.Same(Application.Current.Resources["DeckButtonStatic"], Application.Current.Resources["DeckTileStyle"]);
            Motion.Update(true);
            Assert.True(Motion.Enabled);
            Assert.Same(Application.Current.Resources["DeckButton"], Application.Current.Resources["DeckTileStyle"]);
        });
    }

    [Fact]
    public void TheActiveTabIsBroughtIntoViewWhenTheTabsOverflow()
    {
        _host.Reset(Config(pages: 24));
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 900, Height = 600, ShowInTaskbar = false };
            w.Show();
            return w;
        });
        _host.Settle();
        try
        {
            Assert.True(_host.Run(() => win.TabsFadeShown));                   // dès l'ouverture : des pages sont cachées à droite
            _host.Run(() => ((MainViewModel)win.DataContext).Tabs[^1].Command.Execute(null));
            _host.Settle();
            _host.Run(() =>
            {
                Assert.True(win.TabsFadeShown);                                // des pages sont cachées à gauche
                var vm = (MainViewModel)win.DataContext;
                var container = (FrameworkElement)win.TabsList.ItemContainerGenerator.ContainerFromItem(vm.Tabs[^1]);
                var at = container.TransformToAncestor(win.TabsScroll).Transform(new Point(0, 0));
                Assert.InRange(at.X, -1, win.TabsScroll.ViewportWidth - container.ActualWidth + 1);   // l'onglet actif est entièrement visible
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void AFingerDraggedOnOverflowingTabsScrollsThemWithoutChangingPage()
    {
        _host.Reset(Config(pages: 24));
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 900, Height = 600, ShowInTaskbar = false };
            w.PointerInContact = _ => true;
            w.Show();
            return w;
        });
        _host.Settle();
        try
        {
            _host.Run(() =>
            {
                var vm = (MainViewModel)win.DataContext;
                var start = win.TabsScroll.PointToScreen(new Point(win.TabsScroll.ActualWidth * 0.6, win.TabsScroll.ActualHeight / 2));
                double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(win).DpiScaleX;
                int x = (int)start.X, y = (int)start.Y;
                win.HandleTouch(0x0246, 21, x, y, true, 0);
                for (int i = 1; i <= 5; i++) win.HandleTouch(0x0245, 21, x - (int)(i * 40 * dpi), y, true, i * 20);
                win.HandleTouch(0x0247, 21, x - (int)(200 * dpi), y, false, 120);
                win.TabsScroll.UpdateLayout();                                // le défilement s'applique à la mise en page
                Assert.InRange(win.TabsScroll.HorizontalOffset, 150, 250);   // la bande a suivi le doigt
                Assert.Equal(0, vm.Tabs.First(t => t.IsActive).Index);        // aucun onglet activé par le glissé
            });
        }
        finally { _host.Run(win.Close); }
    }

    /// <summary>Captures du lot 1 (touche appuyée au doigt, onglets qui débordent avec fondu) dans les trois thèmes ; gardées avec STREAMDAK_SHOTS.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("amoled")]
    public void ShotOfAPressedKeyAndOverflowingTabs(string theme)
    {
        var cfg = Config(pages: 24);
        cfg.Theme = theme;
        cfg.ReduceMotion = true;   // style statique : l'état appuyé est visible sans attendre l'animation
        _host.Reset(cfg);
        _host.SetTheme(theme);
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 1100, Height = 650, ShowInTaskbar = false };
            w.PointerInContact = _ => true;
            w.Show();
            return w;
        });
        _host.Settle();
        try
        {
            _host.Run(() =>
            {
                var key = WpfHost.Descendants<System.Windows.Controls.Primitives.ButtonBase>(win).First(e => e.DataContext is DeckTileViewModel t && t.Label == "A1");
                var c = key.PointToScreen(new Point(key.ActualWidth / 2, key.ActualHeight / 2));
                win.HandleTouch(0x0246, 30, (int)c.X, (int)c.Y, true, 0);
            });
            var path = _host.Render(win, $"lot1-appui-onglets-{theme}", 1100, 650);
            Assert.True(System.IO.File.Exists(path));
            _host.Run(win.ResetTouchTracking);
        }
        finally { _host.Run(win.Close); }
    }
}
