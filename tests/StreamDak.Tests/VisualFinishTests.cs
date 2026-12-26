using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Quand le deck demande sur quel écran s'afficher (AUDIT-3 4.3), logique pure.</summary>
public class ScreenPromptTests
{
    static readonly DisplayInfo Main = FakeDisplays.Screen(@"\\.\DISPLAY1", 0, 2560, 1440, primary: true);
    static readonly DisplayInfo Touch = FakeDisplays.Screen(@"\\.\DISPLAY2", 2560, 1920, 1080);
    static List<DisplayInfo> List(params DisplayInfo[] d) => d.Select((x, i) => x with { Index = i }).ToList();

    [Fact]
    public void TheFirstLaunchAsksOnlyWithSeveralScreens()
    {
        Assert.True(ScreenPrompt.ShouldAsk(List(Main, Touch), -1, null, firstRun: true));
        Assert.False(ScreenPrompt.ShouldAsk(List(Main), -1, null, firstRun: true));
        Assert.False(ScreenPrompt.ShouldAsk(List(Main, Touch), -1, null, firstRun: false));   // automatique, déjà lancé : rien
    }

    [Fact]
    public void AMissingSavedScreenAsksWhenAnotherIsConnected()
    {
        Assert.True(ScreenPrompt.ShouldAsk(List(Main, Touch), 1, @"\\.\DISPLAY7", firstRun: false));
        Assert.False(ScreenPrompt.ShouldAsk(List(Main, Touch), 1, Touch.Device, firstRun: false));
        Assert.True(ScreenPrompt.ShouldAsk(List(Main, Touch), 4, null, firstRun: false));     // ancien réglage par numéro, écran absent
        Assert.False(ScreenPrompt.ShouldAsk(List(Main), 0, @"\\.\DISPLAY7", firstRun: false)); // un seul écran : rien à choisir
    }
}

/// <summary>Clé facultative <c>LogLevel</c> (lot 7) : valeurs reconnues, priorité de la variable d'environnement, fichier non alourdi.</summary>
public class LogLevelConfigTests
{
    [Theory]
    [InlineData("debug", "debug")] [InlineData(" Verbose ", "debug")] [InlineData("WARN", "warning")]
    [InlineData("information", null)] [InlineData("n'importe quoi", null)] [InlineData(null, null)]
    public void ValuesAreNormalizedAndUnknownOnesFallBackToNormal(string? value, string? expected) => Assert.Equal(expected, LogLevels.Normalize(value));

    [Fact]
    public void TheEnvironmentVariableWinsOverTheConfiguration()
    {
        Assert.Equal("warning", LogLevels.Effective("warning", "debug"));
        Assert.Equal("error", LogLevels.Effective("error", "debug"));
        Assert.Equal("debug", LogLevels.Effective(null, "debug"));
        Assert.Equal("debug", LogLevels.Effective("  ", "debug"));
    }

    [Fact]
    public void TheKeyIsWrittenOnlyWhenChangedAndAnInvalidValueIsDropped()
    {
        var cfg = ConfigStore.DefaultConfig();
        Assert.DoesNotContain("LogLevel", ConfigStore.Serialize(cfg));
        cfg.LogLevel = "Débogage";
        ConfigNormalizer.Normalize(cfg);
        Assert.Null(cfg.LogLevel);
        cfg.LogLevel = "DEBUG";
        ConfigNormalizer.Normalize(cfg);
        Assert.Contains("\"LogLevel\": \"debug\"", ConfigStore.Serialize(cfg));
    }
}

/// <summary>Paramètres (AUDIT-3 3.4, 3.5) et choix d'écran dans le deck (4.3), dans le harnais.</summary>
[Collection("ui")]
public class VisualFinishUiTests
{
    readonly WpfHost _host;
    public VisualFinishUiTests(WpfHost host) => _host = host;

    [Fact]
    public void TheSearchKeepsOnlyMatchingSectionsIgnoringAccents()
    {
        _host.Reset();
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            _host.Run(() =>
            {
                vm.SettingsSearch = "journal";
                Assert.Equal(new[] { "diagnostic" }, vm.Sections.Where(s => s.IsVisible).Select(s => s.Id));
                vm.SettingsSearch = "ecran";                                         // sans accent : « écran »
                Assert.Contains(vm.Sections, s => s.Id == "deck" && s.IsVisible);
                vm.SettingsSearch = "zzzz";
                Assert.True(vm.NoSectionFound);
                vm.SettingsSearch = "";
                Assert.All(vm.Sections.Where(s => s.Available), s => Assert.True(s.IsVisible));
            });
            _host.Render(win, "lot7-parametres-recherche", 1100, 900);
            _host.Run(() =>
            {
                vm.SettingsSearch = "sauvegarde";
                Assert.True(win.ScrollToSection("backups"));
                Assert.False(win.ScrollToSection("appearance"));                   // masquée par la recherche
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public async Task AConfirmationIsShownInsideTheSettingsWindow()
    {
        _host.Reset();
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            var answer = await _host.Run(() =>
            {
                var task = win.ConfirmAsync("Restaurer ?", "La configuration actuelle sera remplacée.", "Restaurer", danger: true);
                Assert.True(vm.HasDialog);
                Assert.True(vm.Dialog!.IsDanger);
                Assert.DoesNotContain(System.Windows.Application.Current.Windows.OfType<System.Windows.Window>(), w => w != win && w.IsVisible && w.Owner == win);
                vm.Dialog.ConfirmCommand.Execute(null);
                return task;
            });
            Assert.True(answer);
            Assert.False(_host.Run(() => vm.HasDialog));

            var cancelled = await _host.Run(() =>
            {
                var task = win.ConfirmAsync("Supprimer ?", "", "Supprimer");
                vm.Dialog!.CancelCommand.Execute(null);
                return task;
            });
            Assert.False(cancelled);
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void TheLogLevelChosenInTheSettingsIsSavedAndApplied()
    {
        _host.Reset();
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            _host.Run(() => vm.LogLevelIndex = 1);
            Assert.Equal("debug", _host.Document.Config.LogLevel);
            if (!vm.LogLevelLocked) Assert.Equal(Serilog.Events.LogEventLevel.Debug, AppHost.LogLevelSwitch.MinimumLevel);
            _host.Run(() => vm.LogLevelIndex = 0);
            Assert.Null(_host.Document.Config.LogLevel);
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void TheDeckAsksForAScreenWhenTheSavedOneIsGoneThenRemembersTheChoice()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Monitor = 1;
        cfg.MonitorDevice = @"\\.\DISPLAY7";
        _host.Reset(cfg);
        var displays = new[] { FakeDisplays.Screen(@"\\.\DISPLAY1", 0, 2560, 1440, primary: true), FakeDisplays.Screen(@"\\.\DISPLAY2", 2560, 1920, 1080) }
            .Select((d, i) => d with { Index = i }).ToList();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Run(() =>
        {
            Assert.True(vm.OfferScreenChoice(displays));
            Assert.True(vm.MenuOpen);
            Assert.Contains(vm.MenuEntries, e => e is MenuHeaderViewModel h && h.Text == "Sur quel écran afficher le deck ?");
            QuickEditTests.Pick(vm, displays[1].ToString());
            Assert.Equal(@"\\.\DISPLAY2", vm.Config.MonitorDevice);
            Assert.Equal(1, vm.Config.Monitor);
            Assert.False(vm.OfferScreenChoice(displays));                          // écran retrouvé : plus de question
        });
    }

    /// <summary>
    /// AUDIT-3 3.6 : matrice des touches difficiles (titre très long, image absente, sans icône, dossier, touche neutre, couleur claire, case vide)
    /// sur plusieurs grilles, en paysage, en portrait et en 4K, dans chaque thème. Aucune erreur de liaison ; les PNG restent hors du dépôt
    /// (<c>STREAMDAK_SHOTS</c>), une sélection est versée dans docs/images/audit3.
    /// </summary>
    [Theory]
    [InlineData(3, 2, 800, 480, "dark")] [InlineData(5, 3, 1920, 1080, "light")] [InlineData(8, 4, 3840, 2160, "amoled")]
    [InlineData(4, 6, 1080, 1920, "light")] [InlineData(5, 3, 1920, 1080, "dark")]
    public void ShotOfTheHardTilesOnEveryGrid(int cols, int rows, int width, int height, string theme)
    {
        static DeckButton B(string label, string? icon = "Star24", string? color = null) =>
            new() { Label = label, Icon = icon ?? "", Color = color ?? "", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = theme, Fullscreen = false };
        var profile = new DeckProfile { Name = "P", Columns = cols, Rows = rows };
        profile.Pages.Add(new DeckPage
        {
            Name = "Matrice",
            Buttons =
            {
                B("Un titre de touche vraiment très long qui ne tient pas"), new DeckButton { Label = "Image absente", ImagePath = "absente0000.png", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+v" } } },
                B("Sans icône", icon: null), DeckDocument.NewFolder("Dossier"), B("Neutre", color: null), B("Clair", color: "#F5F0E1"), new DeckButton(), B("Sombre", color: "#101418"),
            },
        });
        cfg.Profiles.Add(profile);
        _host.Reset(cfg);
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, $"lot7-touches-{cols}x{rows}-{width}x{height}-{theme}", width, height);
            System.Threading.Thread.Sleep(300);
            _host.Settle();
            Assert.True(File.Exists(_host.Render(win, $"lot7-touches-{cols}x{rows}-{width}x{height}-{theme}", width, height)));
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); _host.SetTheme("dark"); }
    }

    /// <summary>Captures du lot 7 : paramètres (navigation, recherche) et touches neutres par thème.</summary>
    [Theory]
    [InlineData("dark")] [InlineData("light")] [InlineData("amoled")]
    public void ShotOfTheSettingsWithNavigation(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try { Assert.True(File.Exists(_host.Render(win, $"lot7-parametres-{theme}", 1100, 860))); }
        finally { _host.Run(win.Close); _host.SetTheme("dark"); }
    }
}

/// <summary>Icône et titre lisibles sur la couleur de la touche : blancs, ou sombres quand le blanc n'atteint pas 4,5 : 1.</summary>
public class TileIconContrastTests
{
    [Theory]
    [InlineData("#F5F0E1", false)] [InlineData("#FFFFFF", false)] [InlineData("#3B6CF6", true)] [InlineData("#E5484D", false)] [InlineData("#BE123C", true)] [InlineData("pas une couleur", true)]
    public void TheIconIsWhiteUnlessTheTileIsTooLight(string color, bool white) =>
        Assert.Equal(white, TileFaceData.IconOn(color) == System.Windows.Media.Brushes.White);
}
