using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Bascule à deux états, clé facultative <c>States</c> (lot 9, ADR 0042) : format, normalisation, état affiché. Logique pure.</summary>
public class ToggleStatesTests
{
    static DeckButton Mic() => new()
    {
        Label = "Micro", Icon = "Mic24", Color = "#047857", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+shift+m" } },
        States = new DeckButtonStates { Id = "mic1", Alternate = new DeckButtonState { Label = "Micro coupé", Icon = "MicOff24", Color = "#BE123C" } },
    };

    [Fact]
    public void RenamingAPageAlsoUpdatesTheActionsOfTheSecondState()
    {
        var target = new DeckAction { Type = "page", Value = "Jeux" };
        var button = new DeckButton { Label = "Aller", Actions = { new DeckAction { Type = "hotkey", Value = "F1" } }, States = new DeckButtonStates { Id = "aller", Alternate = new DeckButtonState { Actions = [target] } } };
        var cfg = new DeckConfig { Profiles = { new DeckProfile { Name = "P", Pages = { new DeckPage { Name = "Jeux", Buttons = { button } } } } }, ActiveProfile = "P" };
        var doc = new DeckDocument(cfg);
        Assert.True(doc.RenamePage("P", 0, "Accueil").Ok);
        Assert.Equal("Accueil", doc.Config.Profiles[0].Pages[0].Buttons[0].States!.Alternate.Actions![0].Value);
    }

    [Fact]
    public void AnOldConfigWithoutStatesIsUnchangedAndTheKeyIsWrittenOnlyWhenUsed()
    {
        var cfg = ConfigStore.DefaultConfig();
        Assert.DoesNotContain("States", ConfigStore.Serialize(cfg), StringComparison.Ordinal);
        cfg.Profiles[0].Pages[0].Buttons.Add(Mic());
        var json = ConfigStore.Serialize(cfg);
        Assert.Contains("\"States\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Alternate\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Source\"", json, StringComparison.Ordinal);          // absent tant qu'aucune valeur n'est suivie
        var back = ConfigStore.Parse(json, out _);
        Assert.Equal("Micro coupé", back.Profiles[0].Pages[0].Buttons.Last().States!.Alternate.Label);
    }

    [Fact]
    public void TheNormalizerGivesEachToggleItsOwnIdAndDropsItFromFoldersAndWidgets()
    {
        var cfg = ConfigStore.DefaultConfig();
        var page = cfg.Profiles[0].Pages[0];
        var a = Mic();
        var b = Mic();                                                               // copié : même identifiant
        var folder = DeckDocument.NewFolder("Dossier");
        folder.States = new DeckButtonStates();
        var noId = Mic();
        noId.States!.Id = "";
        noId.States.Source = "  ";
        page.Buttons.AddRange(new[] { a, b, folder, noId });
        ConfigNormalizer.Normalize(cfg);
        Assert.NotEqual(a.States!.Id, b.States!.Id);
        Assert.Null(folder.States);
        Assert.False(string.IsNullOrEmpty(noId.States!.Id));
        Assert.Null(noId.States.Source);
    }

    [Fact]
    public void TheAlternateStateReplacesOnlyWhatItSets()
    {
        var b = Mic();
        Assert.Same(b, ToggleStates.Effective(b, alternate: false));
        var alt = ToggleStates.Effective(b, alternate: true);
        Assert.Equal(("Micro coupé", "MicOff24", "#BE123C"), (alt.Label, alt.Icon, alt.Color));
        Assert.Equal("ctrl+shift+m", alt.Actions.Single().Value);                    // mêmes actions par défaut
        b.States!.Alternate.Actions = new() { new DeckAction { Type = "hotkey", Value = "ctrl+shift+u" } };
        Assert.Equal("ctrl+shift+u", ToggleStates.Effective(b, true).Actions.Single().Value);
        Assert.Equal("Micro", b.Label);                                              // l'original n'est jamais modifié
    }

    [Theory]
    [InlineData("true", null, true)] [InlineData("1", null, true)] [InlineData("ON", null, true)] [InlineData("false", null, false)]
    [InlineData("recording", "recording", true)] [InlineData("idle", "recording", false)] [InlineData(null, null, false)]
    public void ASourceValueGivesTheAlternateState(string? value, string? onValue, bool expected) => Assert.Equal(expected, ToggleStates.IsOn(value, onValue));

    [Fact]
    public void AFollowedValueWinsOverTheRememberedState()
    {
        var b = Mic();
        b.States!.Source = "discord.mute";
        Assert.True(ToggleStates.IsAlternate(b, k => k == "discord.mute" ? "true" : null, null));
        Assert.False(ToggleStates.IsAlternate(b, _ => null, null));                    // valeur absente : état A
        Assert.False(ToggleStates.IsAlternate(new DeckButton(), _ => "true", null));    // pas de bascule
    }

    [Fact]
    public async Task TheStoreKeepsOnlyAlternateStatesInStateJsonAndSurvivesACorruptFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sd-toggles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new ToggleStateStore(dir);
            store.Set("mic1", true);
            store.Set("cam", false);
            Assert.True(new ToggleStateStore(dir).Get("mic1"));
            Assert.Equal("{\"mic1\":true}", File.ReadAllText(Path.Combine(dir, ToggleStateStore.FileName)));
            store.Set("mic1", false);
            Assert.False(new ToggleStateStore(dir).Get("mic1"));
            store.Set("mic1", true);
            var held = new FileStream(Path.Combine(dir, ToggleStateStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None);
            // Fichier tenu un instant au démarrage (antivirus) ; thread dédié : la lecture bloque, elle ne doit pas occuper le pool
            var reader = Task.Factory.StartNew(() => new ToggleStateStore(dir), System.Threading.CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await Task.Delay(60);
            await held.DisposeAsync();
            Assert.True((await reader).Get("mic1"));
            File.WriteAllText(Path.Combine(dir, ToggleStateStore.FileName), "{ pas du json");
            Assert.False(new ToggleStateStore(dir).Get("mic1"));
        }
        finally { Directory.Delete(dir, true); }
    }
}

/// <summary>Bascule dans le deck : un appui change l'aspect, sans écrire config.json ni l'historique d'annulation.</summary>
[Collection("ui")]
public class ToggleStatesUiTests
{
    readonly WpfHost _host;
    public ToggleStatesUiTests(WpfHost host) => _host = host;

    [Fact]
    public async Task APressSwitchesToTheOtherStateAndBack()
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark", Fullscreen = false };
        var profile = new DeckProfile { Name = "P", Columns = 3, Rows = 2 };
        profile.Pages.Add(new DeckPage { Name = "A", Buttons =
        {
            new DeckButton
            {
                Label = "Micro", Icon = "Mic24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+shift+m" } },
                States = new DeckButtonStates { Id = "t" + Guid.NewGuid().ToString("N")[..8], Alternate = new DeckButtonState { Label = "Micro coupé", Icon = "MicOff24" } },
            },
        } });
        cfg.Profiles.Add(profile);
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        DeckTileViewModel Tile() => vm.Tiles.OfType<DeckTileViewModel>().First();
        var before = _host.Run(() => _host.Document.Checkpoint());
        Assert.Equal("Micro", _host.Run(() => Tile().Face.Label));

        await _host.Run(() => vm.RunTileAsync(Tile()));
        Assert.Equal("Micro coupé", _host.Run(() => Tile().Face.Label));
        Assert.Contains("actif", _host.Run(() => Tile().AccessibleName));
        Assert.False(_host.Run(() => _host.Document.HasChangesSince(before)));           // config.json et l'historique ne bougent pas
        Assert.False(_host.Run(() => _host.Document.CanUndo));

        await Task.Delay(Math.Max(MainViewModel.RepeatGuardMs, 200));
        await _host.Run(() => vm.RunTileAsync(Tile()));
        Assert.Equal("Micro", _host.Run(() => Tile().Face.Label));
    }
}
