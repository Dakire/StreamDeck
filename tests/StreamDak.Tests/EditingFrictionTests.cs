using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamDak.Integrations;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Recherche tolérante du catalogue et classement par pertinence (AUDIT-3 2.4), logique pure.</summary>
public class CatalogRankingTests
{
    [Theory]
    [InlineData("volmue", "audio.up")]          // lettres inversées
    [InlineData("captre ecran", "sys.snip")]    // lettre manquante
    [InlineData("bureua", "sys.desktop")]
    public void ATypoIsTolerated(string query, string expectedId) =>
        Assert.Contains(ActionCatalog.Search(query), a => a.Id == expectedId);

    [Fact]
    public void ATypoInTheNameRanksAboveATypoInTheDescription()
    {
        var entries = new[]
        {
            new CatalogAction("desc", "X", "Niveau audio", "Roue pour régler le volume", "Star24", "#000000", Array.Empty<DeckAction>()),
            new CatalogAction("name", "X", "Volume +", "Augmente le son", "Star24", "#000000", Array.Empty<DeckAction>()),
        };
        Assert.Equal("name", ActionCatalog.Rank("volmue", entries)[0].Id);
    }

    [Fact]
    public void ShortWordsMustMatchExactlyToAvoidNoise() =>
        Assert.DoesNotContain(ActionCatalog.Search("zqx"), a => true);

    [Fact]
    public void AnEntryWhoseNameStartsWithTheWordComesFirst()
    {
        var entries = new[]
        {
            new CatalogAction("b", "X", "Ouvrir un site", "Ouvre le bureau à distance", "Star24", "#000000", Array.Empty<DeckAction>()),
            new CatalogAction("a", "X", "Bureau", "Affiche le bureau", "Star24", "#000000", Array.Empty<DeckAction>()),
            new CatalogAction("c", "X", "Bureautique", "Suite", "Star24", "#000000", Array.Empty<DeckAction>()),
        };
        Assert.Equal(new[] { "a", "c", "b" }, ActionCatalog.Rank("bureau", entries).Select(a => a.Id));
    }

    [Theory]
    [InlineData("chat", "chat", 0)]
    [InlineData("chat", "caht", 1)]   // inversion
    [InlineData("chat", "chats", 1)]
    [InlineData("chat", "chien", 3)]
    public void EditDistanceCountsSwapsAsOneStep(string a, string b, int expected) =>
        Assert.Equal(expected, ActionCatalog.EditDistance(a, b));
}

/// <summary>Recherche d'icônes en français et emoji (AUDIT-3 2.3).</summary>
public class IconSearchTests
{
    [Theory]
    [InlineData("micro", "mic")]
    [InlineData("dossier", "folder")]
    [InlineData("écran", "desktop")]
    [InlineData("mail", "mail")]          // un nom anglais marche toujours
    public void AFrenchWordIsTranslatedIntoFluentNameFragments(string query, string fragment) =>
        Assert.Contains(fragment, IconSearch.Fragments(query));

    [Fact]
    public void EveryTranslationFindsAtLeastOneFluentIcon()
    {
        var names = Enum.GetNames<Wpf.Ui.Controls.SymbolRegular>().Where(n => n.EndsWith("24", StringComparison.Ordinal)).ToList();
        foreach (var word in new[] { "son", "micro", "muet", "camera", "ecran", "dossier", "fichier", "maison", "reglages", "clavier", "souris", "lumiere", "jeu",
                     "musique", "lecture", "pause", "suivant", "precedent", "enregistrer", "direct", "discussion", "courriel", "calendrier", "horloge", "minuteur",
                     "etoile", "coeur", "personne", "equipe", "telephone", "lien", "web", "recherche", "verrou", "cle", "capture", "copier", "coller", "poubelle",
                     "ajouter", "batterie", "reseau", "imprimante", "code", "terminal", "outils", "meteo", "carte", "panier", "argent", "image", "casque", "eclair",
                     "fusee", "drapeau", "epingle", "partager", "telecharger", "envoyer", "eteindre", "actualiser", "zoom", "livre", "graphique", "cadeau" })
        {
            var fragments = IconSearch.Fragments(word);
            Assert.True(names.Any(n => IconSearch.Matches(n, fragments)), $"aucune icône pour « {word} »");
        }
    }

    [Fact]
    public void EmojiAreFoundByFrenchKeywordsAndAllShownWithoutQuery()
    {
        Assert.Contains("🎮", IconSearch.FindEmoji("manette"));
        Assert.Contains("🔇", IconSearch.FindEmoji("muet"));
        Assert.Empty(IconSearch.FindEmoji("zzz"));
        Assert.Equal(IconSearch.Emoji.Count, IconSearch.FindEmoji("").Count());
    }
}

/// <summary>Intégration non prête signalée dans le catalogue (AUDIT-3 2.5).</summary>
public class CatalogIntegrationStatusTests
{
    [Fact]
    public async Task AnEntryTellsWhetherItsIntegrationIsDisabledOrNotConnected()
    {
        var fake = new FakeIntegration("fake") { OnConnect = _ => throw new InvalidOperationException("logiciel fermé") };
        var doc = new DeckDocument(ConfigStore.DefaultConfig());
        using var manager = new IntegrationManager(new IIntegration[] { fake }, doc, new MemorySecrets(), async (_, ct) => await Task.Delay(5, ct));
        var step = new[] { new DeckAction { Type = "fake", Value = "ping" } };
        Assert.Equal("Désactivée", manager.CatalogStatus(step));
        Assert.Null(manager.CatalogStatus(new[] { new DeckAction { Type = "hotkey", Value = "ctrl+c" } }));   // pas une intégration

        doc.UpdateSettings(c => { c.Integrations ??= new(); c.Integrations["fake"] = new IntegrationConfig { Enabled = true }; });
        manager.Start();
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (fake.State is not ConnectionState.Error and not ConnectionState.Disconnected && DateTime.UtcNow < limit) await Task.Delay(10);
        Assert.Equal("Non connectée", manager.CatalogStatus(step));
    }
}

/// <summary>Suppression sans confirmation et image recadrée (AUDIT-3 2.2, 2.3), dans le harnais.</summary>
[Collection("ui")]
public class EditingFrictionUiTests
{
    readonly WpfHost _host;
    public EditingFrictionUiTests(WpfHost host) => _host = host;

    [Theory]
    [InlineData("Bouton", "Copier", 0, "Bouton « Copier » supprimé")]
    [InlineData("Dossier", "Jeux", 3, "Dossier « Jeux » supprimé, avec 3 boutons")]
    [InlineData("Page", "Média", 1, "Page « Média » supprimée, avec 1 bouton")]
    [InlineData("Bouton", "", 0, "Bouton supprimé")]
    public void TheDeletionBannerSaysWhatWasDeleted(string what, string name, int buttons, string expected) =>
        Assert.Equal(expected, EditorViewModel.DeletedText(what, name, buttons));

    [Fact]
    public void ANonSquareImageIsCroppedToACentredSquareUnderANewName()
    {
        _host.Reset();
        var name = _host.Run(() =>
        {
            var wide = BitmapSource.Create(300, 100, 96, 96, PixelFormats.Bgra32, null, new byte[300 * 100 * 4], 300 * 4);
            return IconStore.Store(wide);
        });
        Assert.True(_host.Run(() => IconStore.IsNotSquare(name)));
        var cropped = _host.Run(() => IconStore.CropSquare(name));
        Assert.NotNull(cropped);
        Assert.NotEqual(name, cropped);
        Assert.True(File.Exists(IconStore.Resolve(name)));                     // l'original reste (annuler le retrouve)
        Assert.False(_host.Run(() => IconStore.IsNotSquare(cropped)));
        Assert.Null(_host.Run(() => IconStore.CropSquare(cropped)));           // déjà carrée
    }

    [Fact]
    public void TheCatalogShowsOneRankedResultListWhileSearching()
    {
        _host.Reset();
        var vm = _host.Run(() => new CatalogViewModel(_host.Document));
        _host.Run(() =>
        {
            vm.Search = "volmue";
            var section = Assert.Single(vm.Sections);
            Assert.Equal(CatalogViewModel.ResultsTitle, section.Title);
            Assert.Contains(section.Items, i => i.Action.Id == "audio.up");
            Assert.StartsWith(section.Items[0].Action.Category + " · ", section.Items[0].Subtitle);
        });
    }

    /// <summary>Captures du lot 2 : catalogue en recherche (résultats classés, intégration non prête) et icônes cherchées en français avec les emoji.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("amoled")]
    public void ShotOfTheRankedCatalogAndTheFrenchIconSearch(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"lot2-deck-{theme}", 1600, 900);                     // première mise en page : les tuiles existent
            _host.Run(() =>
            {
                vm.OpenMenuCommand.Execute(null);
                QuickEditTests.Pick(vm, "Modifier le deck");
                vm.Tiles.OfType<DeckTileViewModel>().First().Click.Execute(null);
                vm.Editor!.Catalog.Search = "volmue";
                vm.Editor.Properties.Tab = PropertiesTab.Appearance;
                vm.Editor.Properties.ShowAllIcons = true;                            // la recherche d'icônes est derrière « Toutes les icônes »
                vm.Editor.Properties.IconSearch = "micro";
            });
            _host.Render(win, $"lot2-catalogue-icones-{theme}", 1600, 900);
            System.Threading.Thread.Sleep(400);                                      // fin des animations d'ouverture (sections, panneaux)
            _host.Settle();
            var path = _host.Render(win, $"lot2-catalogue-icones-{theme}", 1600, 900);
            Assert.True(File.Exists(path));
            _host.Run(() =>
            {
                Assert.NotEmpty(vm.Editor!.Properties.EmojiChoices);
                Assert.Contains(vm.Editor.Properties.IconChoices, c => c.Name.StartsWith("Mic", StringComparison.Ordinal));
            });
        }
        finally { _host.Run(win.Close); }
    }
}
