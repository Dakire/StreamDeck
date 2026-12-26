using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using StreamDak.Actions;
using StreamDak.Hotkeys;
using StreamDak.Remote;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Options d'une étape dans l'inspecteur (ADR 0049) : répéter, conditionner, et valeurs chiffrées illisibles (ADR 0050).</summary>
[Collection("ui")]
public class StepOptionsTests
{
    readonly WpfHost _host;
    public StepOptionsTests(WpfHost host) { _host = host; }
    DeckDocument Doc => _host.Document;
    Place Root => new(Doc.ActiveProfile.Name, 0);

    static readonly string Cipher = ConfigSecrets.Prefix + "AAAAchiffre";

    static string Json(DeckButton b) => JsonSerializer.Serialize(b, ConfigStore.Options);

    static DeckButton Button(params DeckAction[] steps) => new() { Label = "Macro", Icon = "Flash24", Actions = steps.ToList() };

    static DeckButton Full() => Button(
        new DeckAction { Type = "hotkey", Value = "ctrl+z", Repeat = 5, RepeatDelay = 200, Condition = new DeckCondition { Type = "foreground", Value = "photoshop" } },
        new DeckAction { Type = "discord", Value = "mute", Condition = new DeckCondition { Type = "data", Value = "discord.mute", Expected = "false", Not = true } },
        new DeckAction { Type = "hotkey", Value = "f13", Condition = new DeckCondition { Type = "toggle" } },
        new DeckAction { Type = "hotkey", Value = "f14", Condition = new DeckCondition { Type = "lune", Value = "pleine", Expected = "oui" } },
        new DeckAction { Type = "launch", Value = "notepad.exe", Repeat = 4 },
        new DeckAction { Type = "http", Value = Cipher, Headers = Cipher + "2", Args = Cipher + "3" });

    PropertiesViewModel Show(DeckButton button, out EditorViewModel editor)
    {
        _host.Reset();
        var vm = _host.Run(() => _host.Create<EditorViewModel>(new FakeShell()));
        _host.Run(() => { Doc.PutButton(Root, 12, button, "test"); vm.GoTo(Root, 12); });
        editor = vm;
        return vm.Properties;
    }

    DeckAction Saved(int step = 0) => Doc.Get(Root, 12)!.Actions[step];

    [Fact]
    public void OpeningAndSavingAButtonChangesNothing()
    {
        var p = Show(Full(), out _);
        _host.Run(() =>
        {
            var before = Json(Doc.Get(Root, 12)!);
            foreach (var s in p.Steps.ToList()) { s.ExpandCommand.Execute(null); s.IsOptionsOpen = !s.IsOptionsOpen; }
            Assert.False(p.HasDraft);
            foreach (var (step, i) in p.Steps.Select((s, i) => (s, i)))
                Assert.Equal(JsonSerializer.Serialize(Saved(i), ConfigStore.Options), JsonSerializer.Serialize(step.ToDeckAction(), ConfigStore.Options));
            p.Flush();
            Assert.Equal(before, Json(Doc.Get(Root, 12)!));

            p.Steps[1].ConditionNot = false;                              // une étape modifiée ne touche pas aux autres
            p.Flush();
            var other = Json(Button(Doc.Get(Root, 12)!.Actions.Where((_, i) => i != 1).ToArray()));
            Assert.Equal(Json(Button(Full().Actions.Where((_, i) => i != 1).ToArray())), other);
            Assert.False(Saved(1).Condition!.Not);
        });
    }

    [Fact]
    public void TheOptionsAreFoldedUntilOneIsSet()
    {
        var p = Show(Full(), out _);
        _host.Run(() => Assert.Equal(new[] { true, true, true, true, false, false }, p.Steps.Select(s => s.IsOptionsOpen)));
    }

    [Fact]
    public void RepeatingIsBoundedSavedAndDroppedWithATypeThatForbidsIt()
    {
        var p = Show(Button(new DeckAction { Type = "hotkey", Value = "ctrl+z" }), out _);
        _host.Run(() =>
        {
            var s = p.Steps[0];
            Assert.True(s.CanRepeat);
            Assert.False(s.ShowRepeatDelay);
            s.RepeatText = "5x";
            Assert.Equal("5", s.RepeatText);
            Assert.True(s.ShowRepeatDelay);
            Assert.True(p.HasDraft);
            s.RepeatDelayText = "99999";
            Assert.Equal("10000", s.RepeatDelayText);
            p.Flush();
            Assert.Equal((5, 10_000), (Saved().Repeat, Saved().RepeatDelay));
            Assert.EndsWith("· × 5", s.Summary);
            s.RepeatText = "2500";
            Assert.Equal("100", s.RepeatText);

            s.ConditionChoices[2].Command.Execute(null);
            s.ConditionValue = "obs64";
            s.TypeChoices[3].Command.Execute(null);                       // « Programme »
            Assert.Equal("launch", s.Type);
            Assert.False(s.CanRepeat);
            p.Flush();
            Assert.Equal((0, 0), (Saved().Repeat, Saved().RepeatDelay));
            Assert.Equal("obs64", Saved().Condition!.Value);              // la condition, elle, vaut pour tous les types

            s.TypeChoices[0].Command.Execute(null);
            s.RepeatText = "1";
            s.RepeatDelayText = "300";
            p.Flush();
            Assert.Equal((0, 0), (Saved().Repeat, Saved().RepeatDelay));  // une seule fois : rien à écrire
        });
    }

    [Fact]
    public void AConditionIsChosenDescribedAndRemoved()
    {
        var p = Show(Button(new DeckAction { Type = "hotkey", Value = "ctrl+z" }), out _);
        _host.Run(() =>
        {
            var s = p.Steps[0];
            Assert.True(s.ConditionChoices[0].IsSelected);
            s.ConditionChoices[2].Command.Execute(null);
            Assert.True(s.ShowConditionValue);
            Assert.True(s.HasErrors);                                     // programme à indiquer
            Assert.Equal("", s.ConditionText);
            Assert.EndsWith("condition à compléter", s.Summary);
            s.ConditionValue = " OBS ";
            Assert.False(s.HasErrors);
            Assert.Equal("Si OBS est lancé", s.ConditionText);
            Assert.EndsWith("· si OBS est lancé", s.Summary);
            Assert.Contains("si OBS est lancé", s.LineName);
            s.ConditionNot = true;
            Assert.Equal("Si OBS n'est pas lancé", s.ConditionText);
            p.Flush();
            Assert.Equal(("running", "OBS", true), (Saved().Condition!.Type, Saved().Condition!.Value, Saved().Condition!.Not));
            s.ConditionChoices[1].Command.Execute(null);
            Assert.Equal(" OBS ", s.ConditionValue);                      // même programme, autre question

            s.ConditionChoices[3].Command.Execute(null);
            Assert.True(s.ShowExpected);
            Assert.Equal("", s.ConditionValue);
            s.ConditionValue = "discord.mute";
            s.ConditionExpected = "false";
            p.Flush();
            Assert.Equal(("data", "discord.mute", "false"), (Saved().Condition!.Type, Saved().Condition!.Value, Saved().Condition!.Expected));

            s.ConditionChoices[0].Command.Execute(null);
            p.Flush();
            Assert.Null(Saved().Condition);
            Assert.DoesNotContain("si ", s.Summary);
        });
    }

    [Fact]
    public void TogglesAreChosenByNameAndTheListFollowsTheDocument()
    {
        var p = Show(Button(new DeckAction { Type = "hotkey", Value = "ctrl+z" }), out _);
        _host.Run(() =>
        {
            var s = p.Steps[0];
            s.ConditionChoices[4].Command.Execute(null);
            Assert.True(s.ShowConditionToggles);
            Assert.Empty(s.ToggleChoices);
            Assert.True(s.HasErrors);                                     // cette touche n'est pas une bascule
            Assert.Equal("", s.ConditionText);
            p.IsToggle = true;
            Assert.Equal("Cette touche", Assert.Single(s.ToggleChoices).Text);
            Assert.True(s.ToggleChoices[0].IsSelected);
            Assert.False(s.HasErrors);
            Assert.Equal("Si cette bascule est dans l'état B", s.ConditionText);

            Doc.PutButton(Root, 13, new DeckButton { Label = "Micro", States = new DeckButtonStates { Id = "mic1", Alternate = new DeckButtonState() } }, "test");
            s = p.Steps[0];
            s.Revalidate();
            Assert.Equal(new[] { "Cette touche", "Micro" }, s.ToggleChoices.Select(t => t.Text));
            s.ToggleChoices[1].Command.Execute(null);
            p.Flush();
            Assert.Equal("mic1", Saved().Condition!.Value);
            Assert.EndsWith("si la bascule « Micro » est dans l'état B", s.Summary);
        });
    }

    [Fact]
    public void AnUnreadableSecretIsNeverShownAndSurvivesUntilRetyped()
    {
        var p = Show(Full(), out _);
        _host.Run(() =>
        {
            var s = p.Steps[5];
            Assert.True(s.IsLocked);
            Assert.Equal(("", "", ""), (s.Value, s.Args, s.Headers));
            foreach (var shown in new[] { s.Summary, s.LineName, s.ValuePlaceholder, s.ValueHint }) Assert.DoesNotContain(ConfigSecrets.Prefix, shown);
            Assert.Equal("à ressaisir", s.Summary);
            Assert.StartsWith("À ressaisir", s.ValuePlaceholder);
            Assert.True(s.HasErrors);

            s.Method = "PUT";                                             // autre champ modifié : les valeurs chiffrées restent
            p.Flush();
            Assert.Equal((Cipher, Cipher + "2", Cipher + "3"), (Saved(5).Value, Saved(5).Headers, Saved(5).Args));

            s.Value = "https://hooks.exemple.fr/neuf";
            p.Flush();
            Assert.Equal(("https://hooks.exemple.fr/neuf", Cipher + "2"), (Saved(5).Value, Saved(5).Headers));
            Assert.True(s.IsLocked);
            s.Headers = "X-Api-Key: abc";
            s.Args = "{}";
            p.Flush();
            Assert.False(s.IsLocked);
            Assert.Equal("hooks.exemple.fr", s.Summary);

            s.Headers = "";
            s.TypeChoices[0].Command.Execute(null);                       // autre type : plus rien de chiffré
            p.Flush();
            Assert.DoesNotContain(ConfigSecrets.Prefix, JsonSerializer.Serialize(Saved(5), ConfigStore.Options));
        });
    }

    /// <summary>Bloc « Conditions » de l'étape courante : celui qui porte le choix de la condition.</summary>
    static StackPanel OptionsOf(MainWindow win) => WpfHost.Descendants<StackPanel>(win.DeckProps)
        .Last(s => s.ActualHeight > 0 && s.DataContext is ActionStepViewModel { IsExpanded: true }
                   && s.Children.OfType<TextBlock>().Any(t => t.Text == Loc.T("Seulement si…")));

    /// <summary>Rendu réel de l'inspecteur, cibles de 36 px. Aussi en anglais avec STREAMDAK_LANGUAGE=en ; captures gardées avec STREAMDAK_SHOTS.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void TheOptionsAreReadableAndTouchable(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"options-debut-{theme}-{Loc.Current}", 1600, 1500);
            _host.Run(() =>
            {
                Doc.PutButton(Root, 12, Full(), "test");
                Doc.PutButton(Root, 13, new DeckButton { Label = "Micro", States = new DeckButtonStates { Id = "mic1", Alternate = new DeckButtonState() } }, "test");
                vm.IsEdit = true;
                vm.Editor!.GoTo(Root, 12);
            });
            foreach (var (step, name) in new[] { (0, "repeter"), (1, "donnee"), (2, "bascule"), (4, "repliee"), (5, "chiffree") })
            {
                _host.Run(() => { var s = vm.Editor!.Properties.Steps[step]; s.ExpandCommand.Execute(null); s.IsOptionsOpen = true; });
                _host.Settle();
                _host.Render(win, $"options-{name}-{theme}-{Loc.Current}", 1600, 1500);
                _host.Run(() =>
                {
                    var scroll = WpfHost.Descendants<ScrollViewer>(win.DeckProps).First(s => s.Name == "PropertiesScroll");
                    var options = OptionsOf(win);
                    scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + options.TransformToAncestor(scroll).Transform(new Point()).Y - (name is "chiffree" ? 330 : 40)));
                });
                _host.Render(win, $"options-{name}-{theme}-{Loc.Current}", 1600, 1500);
                _host.Run(() =>
                {
                    var options = OptionsOf(win);
                    Assert.True(options.ActualHeight >= 36);
                    foreach (var c in WpfHost.Descendants<Control>(options).Where(c => c is System.Windows.Controls.Primitives.ButtonBase or TextBox or Wpf.Ui.Controls.ToggleSwitch && c.IsVisible && c.ActualHeight > 0 && c.TemplatedParent == null))
                        Assert.True(c.ActualHeight >= 36, $"{c} : {c.ActualHeight}");
                });
            }
            lock (_host.Bindings.Messages) Assert.Empty(_host.Bindings.Messages);
        }
        finally { _host.Run(win.Close); }
    }
}

/// <summary>Macro en cours : arrêtée par un nouvel appui, jamais par un double appui. Condition non remplie : rien ne change.</summary>
[Collection("ui")]
public class StopMacroTests
{
    readonly WpfHost _host;
    public StopMacroTests(WpfHost host) { _host = host; }

    static readonly DeckAction Copy = new() { Type = "hotkey", Value = "ctrl+c" };
    static DeckAction Wait(int ms) => new() { Type = "delay", Value = ms.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    MainViewModel Deck(params DeckButton[] buttons)
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark" };
        cfg.Profiles.Add(new DeckProfile { Name = "P", Columns = 3, Rows = 2, Pages = { new DeckPage { Name = "A", Buttons = buttons.ToList() }, new DeckPage { Name = "B" } } });
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    DeckTileViewModel Tile(MainViewModel vm, int index = 0) => _host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().ElementAt(index));
    Task Press(MainViewModel vm, DeckTileViewModel tile) => _host.Run(() => vm.RunTileAsync(tile));
    int Copies() { var sim = (SimulatedPlatform)_host.Engine.Context.Platform.Keyboard; lock (sim.Log) return sim.Log.Count(l => l == "hotkey ctrl+c"); }

    async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 300 && !_host.Run(done); i++) await Task.Delay(20);
        Assert.True(_host.Run(done));
    }

    static DeckButton LongMacro(DeckButtonStates? states = null) => new() { Label = "Longue", Icon = "Flash24", Actions = { Copy, Wait(20_000), Copy }, States = states };

    [Fact]
    public async Task ASecondPressStopsALongMacroOnceTheStopMarkIsShown()
    {
        var vm = Deck(LongMacro());
        var tile = Tile(vm);
        int before = Copies();
        var run = Press(vm, tile);
        await Until(() => tile.IsRunning);
        Assert.False(_host.Run(() => tile.CanStop));
        await Until(() => tile.CanStop);
        Assert.Contains("un appui l'arrête", _host.Run(() => tile.AccessibleName));
        await Press(vm, tile);
        await Until(() => tile.IsStopped);
        _host.Run(() =>
        {
            Assert.False(tile.CanStop);
            Assert.False(vm.StatusIsError);
            Assert.Equal("Longue : macro arrêtée", vm.Status);
            Assert.DoesNotContain("un appui l'arrête", tile.AccessibleName);
        });
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(TileRunState.Idle, _host.Run(() => tile.RunState));
        Assert.Equal(before + 1, Copies());                               // la dernière étape n'est pas partie
    }

    [Fact]
    public async Task QuickPressesNeverStopAndEachOnePostponesTheStopMark()
    {
        var vm = Deck(LongMacro());
        var tile = Tile(vm);
        var run = Press(vm, tile);
        for (int i = 0; i < 6; i++) { await Task.Delay(300); await Press(vm, tile); Assert.False(_host.Run(() => tile.CanStop)); }   // 1,8 s d'appuis rapprochés
        Assert.False(run.IsCompleted);
        await Until(() => tile.CanStop);
        await Press(vm, tile);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ASingleActionIsNotStoppable()
    {
        var vm = Deck(new DeckButton { Label = "Simple", Actions = { Wait(1700) } });
        var tile = Tile(vm);
        var run = Press(vm, tile);
        await Task.Delay(1300);
        Assert.False(_host.Run(() => tile.CanStop));
        await Press(vm, tile);
        await Until(() => tile.IsSuccess);
        await run;
    }

    [Fact]
    public async Task AStoppedToggleKeepsItsStateAndAPageChangeKeepsTheMacroStoppable()
    {
        var vm = Deck(LongMacro(new DeckButtonStates { Id = "t" + Guid.NewGuid().ToString("N")[..8], Alternate = new DeckButtonState { Label = "Autre" } }));
        var tile = Tile(vm);
        var run = Press(vm, tile);
        await Until(() => tile.CanStop);
        _host.Run(() => ((INavigator)vm).GoToPage("B"));
        _host.Run(() => ((INavigator)vm).GoToPage("A"));
        var back = Tile(vm);
        Assert.True(_host.Run(() => back.IsRunning && back.CanStop));
        await Press(vm, back);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        _host.Run(() =>
        {
            Assert.Equal(TileRunState.Idle, back.RunState);
            Assert.False(back.CanStop);
            Assert.Equal("Longue", back.Face.Label);
        });
    }

    [Fact]
    public async Task ThePhoneFollowsTheSameRuleWithAnOrdinaryPress()
    {
        var vm = Deck(LongMacro());
        var tile = Tile(vm);
        int Id() => _host.Run(() => vm.RemoteSnapshot().Tiles[0].Id);
        string? Run() => _host.Run(() => vm.RemoteSnapshot().Tiles[0].Run);
        void Tap(int id) => Assert.True(_host.Run(() => vm.RemoteExecute(new RemoteCommand(RemoteCommandKind.Press, id, null))));
        int id = Id();
        Tap(id);
        await Task.Delay(700);
        Tap(id);                                                          // attend jusqu'à 1,1 s : ne doit pas profiter du signe d'arrêt
        await Task.Delay(600);
        Assert.Equal("running", Run());
        await Until(() => tile.CanStop);
        Assert.Equal("stoppable", Run());
        Tap(id);
        await Until(() => !tile.IsRunning);
        Assert.True(_host.Run(() => tile.IsStopped));
    }

    [Fact]
    public async Task AGlobalShortcutStopsTheMacroFromAnyPageButNotWithADoublePress()
    {
        var keys = (SimulatedHotkeyService)_host.Services.GetService(typeof(IHotkeyService))!;
        keys.Taken.Clear();
        var button = LongMacro();
        button.GlobalHotkey = "ctrl+alt+f7";
        var vm = Deck(button);
        _host.Run(() => ((INavigator)vm).GoToPage("B"));                  // touche absente de la grille
        void Shortcut() { _host.Run(() => keys.Press(keys.Registered.First(r => r.Value == "ctrl+alt+f7").Key)); _host.Settle(); }
        int before = Copies();
        Shortcut();
        await Task.Delay(300);
        Shortcut();
        Assert.Equal(before + 1, Copies());                               // ni arrêtée, ni lancée deux fois
        _host.Run(() => ((INavigator)vm).GoToPage("A"));
        var tile = Tile(vm);
        Assert.True(_host.Run(() => tile.IsRunning));
        _host.Run(() => ((INavigator)vm).GoToPage("B"));
        await Task.Delay(MainViewModel.StopGuardMs + 300);
        Shortcut();
        await Until(() => vm.Status == "Longue : macro arrêtée");
        Assert.Equal(before + 1, Copies());
    }

    [Fact]
    public async Task WhenNoConditionIsMetNothingIsAnnouncedAsDoneAndAToggleKeepsItsState()
    {
        var never = new DeckCondition { Type = "running", Value = "programme-absent" };
        var vm = Deck(new DeckButton
        {
            Label = "Micro", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c", Condition = never } },
            States = new DeckButtonStates { Id = "t" + Guid.NewGuid().ToString("N")[..8], Alternate = new DeckButtonState { Label = "Micro coupé" } },
        });
        var tile = Tile(vm);
        int before = Copies();
        await Press(vm, tile);
        _host.Run(() =>
        {
            Assert.Equal("Micro", tile.Face.Label);
            Assert.Equal(TileRunState.Idle, tile.RunState);
            Assert.False(vm.StatusIsError);
            Assert.StartsWith("Condition non remplie", vm.Status);
        });
        Assert.Equal(before, Copies());
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public async Task TheStopMarkIsDrawnOnTheTile(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Run(() => _host.Document.PutButton(new Place(_host.Document.ActiveProfile.Name, 0), 0, LongMacro(), "test"));
            _host.Render(win, $"macro-repos-{theme}-{Loc.Current}", 1200, 700);
            var tile = Tile(vm);
            var run = Press(vm, tile);
            await Until(() => tile.CanStop);
            _host.Render(win, $"macro-arretable-{theme}-{Loc.Current}", 1200, 700);
            await Press(vm, tile);
            await Until(() => tile.IsStopped);
            _host.Render(win, $"macro-arretee-{theme}-{Loc.Current}", 1200, 700);
            await run;
        }
        finally { _host.Run(win.Close); }
    }
}
