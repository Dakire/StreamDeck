using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamDak.Controls;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Paramètres (ADR 0043) : une section à la fois, la recherche les montre toutes, les intégrations sont repliées.</summary>
[Collection("ui")]
public class SettingsNavigationTests
{
    readonly WpfHost _host;
    public SettingsNavigationTests(WpfHost host) => _host = host;

    /// <summary>Toutes les sections affichées à la suite et toutes les intégrations dépliées (une recherche que chaque section satisfait), pour les tests qui parcourent la fenêtre entière.</summary>
    internal static SettingsWindow WithEverySection(SettingsWindow win)
    {
        var vm = (SettingsViewModel)win.DataContext;
        vm.SettingsSearch = "e";
        Assert.All(vm.Sections.Where(s => s.Available), s => Assert.True(s.IsShown, s.Id));
        win.FillShownSections();
        foreach (var card in vm.Integrations) card.IsExpanded = true;
        return win;
    }

    static string[] Cards(SettingsWindow win) =>
        ((Panel)win.FindName("CardsPanel")).Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).Select(c => (string)c.Tag).ToArray();

    string[] BindingProblems() { lock (_host.Bindings.Messages) return _host.Bindings.Messages.Select(m => m.Length > 400 ? m[..400] : m).ToArray(); }

    [Fact]
    public void OneSectionIsShownAtATimeAndTheSearchShowsEveryMatch()
    {
        _host.Reset();
        _host.Run(() =>
        {
            var win = new SettingsWindow(_host.Services);
            try
            {
                var vm = (SettingsViewModel)win.DataContext;
                Assert.Equal(new[] { "appearance" }, Cards(win));

                vm.SelectedSection = vm["backups"];
                Assert.Equal(new[] { "backups" }, Cards(win));
                vm.SelectedSection = null;                                             // Ctrl + clic dans la liste : la page ne se vide pas
                Assert.Equal(new[] { "backups" }, Cards(win));

                vm.SettingsSearch = "web";
                Assert.Equal(vm.Sections.Where(s => s.IsVisible).Select(s => s.Id), Cards(win));
                Assert.Contains("touch", Cards(win));
                vm.SettingsSearch = "";
                Assert.Equal(new[] { "backups" }, Cards(win));

                vm.SettingsSearch = "obs";
                win.ShowSection("updates");                                            // ouverture depuis le menu du deck
                Assert.Equal("", vm.SettingsSearch);
                Assert.Equal(new[] { "updates" }, Cards(win));
                win.ShowSection("inconnue");
                Assert.Equal(new[] { "updates" }, Cards(win));
            }
            finally { win.Close(); }
        });
    }

    static string[] Built(SettingsWindow win) =>
        ((Panel)win.FindName("CardsPanel")).Children.OfType<Border>().Where(c => c.Child != null).Select(c => (string)c.Tag).ToArray();

    /// <summary>TODO 5.1 : l'ouverture ne construit que la section affichée ; les autres le sont à leur premier affichage et gardées, une recherche les remplit sans figer la frappe.</summary>
    [Fact]
    public void ASectionIsBuiltTheFirstTimeItIsShownAndKept()
    {
        _host.Reset();
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            _host.Run(() =>
            {
                Assert.Equal(new[] { "appearance" }, Built(win));
                Assert.Equal("", vm.DiagnosticText);                                    // relevé des processus : seulement si on le regarde
                var first = ((Panel)win.FindName("CardsPanel")).Children.OfType<Border>().First().Child;
                win.ShowSection("diagnostic");
                Assert.NotEqual("", vm.DiagnosticText);
                win.ShowSection("appearance");
                Assert.Equal(new[] { "appearance", "diagnostic" }, Built(win));
                Assert.Same(first, ((Panel)win.FindName("CardsPanel")).Children.OfType<Border>().First().Child);
                vm.SettingsSearch = "e";
                Assert.Equal(2, Built(win).Length);                                     // la lettre tapée ne les attend pas
                vm.SettingsSearch = "";
            });
            _host.Settle();
            Assert.Equal(2, _host.Run(() => Built(win)).Length);                        // recherche effacée avant : rien à construire
            _host.Run(() => vm.SettingsSearch = "sauvegarde");
            _host.Settle();
            Assert.Contains("backups", _host.Run(() => Built(win)));
            _host.Run(() => { vm.SettingsSearch = "e"; Assert.True(win.ScrollToSection("about")); });
            Assert.Equal(_host.Run(() => vm.Sections.Where(s => s.Available).Select(s => s.Id).ToArray()), _host.Run(() => Built(win)));
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void EverySectionHasACardAndEveryCardASection()
    {
        _host.Reset();
        _host.Run(() =>
        {
            var win = new SettingsWindow(_host.Services);
            try
            {
                var tags = ((Panel)win.FindName("CardsPanel")).Children.OfType<FrameworkElement>().Select(c => (string)c.Tag);
                Assert.Equal(((SettingsViewModel)win.DataContext).Sections.Select(s => s.Id), tags);   // même ordre : les résultats d'une recherche suivent la liste
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void TheUpdateEntryOfTheDeckMenuOpensTheUpdatesSection()
    {
        _host.Reset();
        var updates = (UpdateService)_host.Services.GetService(typeof(UpdateService))!;
        _host.Run(() =>
        {
            var windows = new FakeAppWindows();
            var vm = _host.Create<MainViewModel>(new FakeDeckShell(), windows);
            vm.Resize(1600, 900);
            try
            {
                updates.Release = UpdateUiTests.Release();
                vm.OpenMenuCommand.Execute(null);
                QuickEditTests.Pick(vm, $"Version {updates.NewVersionText} disponible");
                Assert.Equal("updates", Assert.Single(windows.Settings));
                vm.OpenMenuCommand.Execute(null);
                QuickEditTests.Pick(vm, "Paramètres");
                Assert.Null(windows.Settings[1]);                                      // entrée ordinaire : la section affichée est gardée
            }
            finally { updates.Release = null; }
        });
    }

    [Fact]
    public void AnIntegrationIsFoldedUntilItIsEnabled()
    {
        _host.Reset();
        _host.Run(() =>
        {
            var win = new SettingsWindow(_host.Services);
            try
            {
                var vm = (SettingsViewModel)win.DataContext;
                Assert.All(vm.Integrations, c => Assert.False(c.IsExpanded));
                var card = vm.Integrations.First(c => c.HasFields);
                card.IsEnabled = true;
                Assert.True(card.IsExpanded);
                card.IsEnabled = false;
                Assert.True(card.IsExpanded);                                          // rien ne se replie sous le doigt
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void TheThemePreviewIsNotGreyedOut()
    {
        _host.Reset();
        _host.Run(() =>
        {
            var win = new SettingsWindow(_host.Services);
            try { Assert.All(((SettingsViewModel)win.DataContext).ThemeEditor.Preview, f => Assert.False(f.IsDisabled)); }
            finally { win.Close(); }
        });
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("tixia")]
    public void TheDeckPreviewStaysBesideTheSettingsWhenTheWindowIsWideAndFollowsTheDeck(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"parametres-apercu-etroit-{theme}", 1000, 860);
            Assert.False(vm.ShowSidePreview);                       // trop étroit : l'aperçu reste dans la section Apparence
            _host.Render(win, $"parametres-apercu-{theme}", 1160, 860);
            Assert.True(vm.ShowSidePreview);
            _host.Run(() =>
            {
                Assert.Equal(6, vm.ThemeEditor.DeckPreview.Count);
                var first = _host.Services.GetRequiredService<StreamDak.DeckDocument>().Config.Profiles[0].Pages[0].Buttons.First(b => !b.Blank && b.Widget == null);
                Assert.Equal(first.Label, vm.ThemeEditor.DeckPreview[0].Label);    // les vraies touches, pas des exemples
            });
            Assert.Empty(BindingProblems());
        }
        finally { _host.Run(win.Close); }
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void ShotOfEverySection(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            foreach (var section in vm.Sections.Where(s => s.Available))
            {
                _host.Run(() => win.ShowSection(section.Id));
                _host.Settle();
                if (section.Id == "touch")                                             // interrupteurs rendus une fois leur animation finie
                {
                    _host.Render(win, $"parametres-{section.Id}-{theme}", 1000, 860);
                    System.Threading.Thread.Sleep(300);
                    _host.Settle();
                }
                Assert.True(System.IO.File.Exists(_host.Render(win, $"parametres-{section.Id}-{theme}", 1000, 860)));
            }
            _host.Run(() => { win.ShowSection("integrations"); vm.Integrations.First(c => c.HasFields).IsEnabled = true; });
            _host.Settle();
            _host.Render(win, $"parametres-integration-ouverte-{theme}", 1000, 860);
            Assert.Empty(BindingProblems());
        }
        finally { _host.Run(win.Close); }
    }
}

/// <summary>Défauts d'affichage du deck relevés sur les rendus.</summary>
[Collection("ui")]
public class DeckVisualFixTests
{
    readonly WpfHost _host;
    public DeckVisualFixTests(WpfHost host) => _host = host;

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    [InlineData("amoled")]
    public void TheIconOfAFolderIsReadableOnItsBody(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        _host.Run(() =>
        {
            foreach (var color in new[] { "#7C3AED", "#B45309", "#0E7490", "#334155", "#F5F0E1" })
            {
                var folder = DeckDocument.NewFolder("Jeux");
                folder.Color = color;
                var face = TileFaceData.From(folder);
                var icon = ((SolidColorBrush)face.Foreground).Color;
                foreach (var stop in face.Background is GradientBrush g ? g.GradientStops.Select(s => s.Color) : new[] { ((SolidColorBrush)face.Background).Color })
                {
                    double ratio = Theme.Contrast(icon.ToString().Remove(1, 2), stop.ToString().Remove(1, 2));
                    Assert.True(ratio >= 3, $"{theme}, dossier {color} : contraste {ratio:0.0}");
                }
            }
        });
    }

    [Fact]
    public void TheOutlineOfTheSelectedEmptyCellSurroundsTheWholeCell()
    {
        _host.Reset();
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "deck-case-vide-choisie", 1600, 900);
            _host.Run(() => win.EditCell(null, 12));
            _host.Settle();
            _host.Render(win, "deck-case-vide-choisie", 1600, 900);
            _host.Run(() =>
            {
                var cell = WpfHost.Descendants<Button>((FrameworkElement)win.Content).Single(b => b.DataContext is AddTileViewModel { IsSelected: true });
                var outline = WpfHost.Descendants<Border>(cell).Single(b => b.BorderThickness.Left == 4);
                Assert.True(outline.ActualWidth > cell.ActualWidth - 2 && outline.ActualHeight > cell.ActualHeight - 2,
                    $"liseré de {outline.ActualWidth:0} × {outline.ActualHeight:0} dans une case de {cell.ActualWidth:0} × {cell.ActualHeight:0}");
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void TheStepBadgeLeavesATitleAtTheTopUncovered()
    {
        _host.Reset();
        _host.Run(() =>
        {
            DeckButton Button(string? position) => new()
            {
                Label = "Gestionnaire", Icon = "Star24", Color = "#1D4ED8", TitlePosition = position,
                Actions = { new DeckAction { Type = "delay", Value = "1" }, new DeckAction { Type = "delay", Value = "1" } },
            };
            VerticalAlignment Badge(string? position)
            {
                var face = new TileFace { Width = 110, Height = 84, Face = TileFaceData.From(Button(position)) };
                face.Measure(new Size(110, 84));
                face.Arrange(new Rect(0, 0, 110, 84));
                face.UpdateLayout();
                return ((FrameworkElement)face.FindName("StepBadge")).VerticalAlignment;
            }
            Assert.Equal(VerticalAlignment.Bottom, Badge("top"));
            Assert.Equal(VerticalAlignment.Top, Badge(null));
        });
    }
}
