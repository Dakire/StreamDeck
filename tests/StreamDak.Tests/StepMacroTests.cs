using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using StreamDak.Actions;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Répétitions et conditions des étapes (ADR 0049) : moteur sur plateforme simulée, validation, normalisation, format.</summary>
public class StepMacroTests
{
    sealed class Nav : INavigator
    {
        public List<string> Calls { get; } = new();
        public void GoToPage(string name) => Calls.Add("page " + name);
        public void SwitchProfile(string name) => Calls.Add("profile " + name);
    }

    /// <summary>Action de test : compte ses passages et fait ce qu'on lui dit.</summary>
    sealed class Probe(Func<int, CancellationToken, Task> run, TimeSpan? timeout = null) : IActionHandler
    {
        public int Runs;
        public string Type => "probe";
        public TimeSpan? Timeout => timeout;
        public async Task<string?> ExecuteAsync(DeckAction action, StepContext context, CancellationToken cancellation) { await run(++Runs, cancellation); return null; }
    }

    readonly SimulatedPlatform _sim = new();
    readonly Nav _nav = new();
    readonly List<TimeSpan> _delays = new();
    readonly Dictionary<string, string> _data = new();
    readonly Dictionary<string, bool> _toggles = new();

    ActionEngine Engine(params IActionHandler[] handlers) => new(new ActionContext
    {
        Platform = _sim.Services, Http = new HttpClient(),
        Delay = (t, ct) => { ct.ThrowIfCancellationRequested(); _delays.Add(t); return Task.CompletedTask; },
        ReadData = k => _data.GetValueOrDefault(k),
        ReadToggle = id => _toggles.TryGetValue(id, out var on) ? on : null,
    }, handlers.Length == 0 ? null : handlers);

    static DeckButton Button(params DeckAction[] steps) => new() { Label = "Macro", Actions = steps.ToList() };
    static DeckAction Key(string value, DeckCondition? condition = null, int repeat = 0) => new() { Type = "hotkey", Value = value, Condition = condition, Repeat = repeat };

    // ---------- répétitions ----------

    [Fact]
    public async Task AStepRepeatsWithAPauseBetweenPassesOnly()
    {
        var step = Key("ctrl+z", repeat: 3);
        Assert.True((await Engine().RunAsync(Button(step, Key("ctrl+s")), _nav)).Ok);
        Assert.Equal(new[] { "hotkey ctrl+z", "hotkey ctrl+z", "hotkey ctrl+z", "hotkey ctrl+s" }, _sim.Log);
        Assert.Equal(new[] { 50.0, 50.0 }, _delays.Select(d => d.TotalMilliseconds));

        _delays.Clear();
        step.RepeatDelay = 400;
        await Engine().RunAsync(Button(step), _nav);
        Assert.Equal(new[] { 400.0, 400.0 }, _delays.Select(d => d.TotalMilliseconds));
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(1_000_000, StepRepeat.Max)]
    public async Task TheEngineBoundsRepetitionsEvenWithoutNormalization(int repeat, int expected)
    {
        await Engine().RunAsync(Button(Key("a", repeat: repeat)), _nav);
        Assert.Equal(expected, _sim.Log.Count);
    }

    [Theory]
    [InlineData("launch", "notepad.exe")]
    [InlineData("script", "Get-Date")]
    [InlineData("url", "https://example.org")]
    public async Task ProgramsAreNeverLaunchedTwice(string type, string value)
    {
        var action = new DeckAction { Type = type, Value = value, Repeat = 50 };
        await Engine().RunAsync(Button(action), _nav);
        Assert.Single(_sim.Log);
        Assert.Contains(ActionValidator.Validate(action, new DeckConfig(), null), i => i.Severity == Severity.Warning);
    }

    [Fact]
    public async Task CancellingStopsBetweenTwoPasses()
    {
        using var cts = new CancellationTokenSource();
        var probe = new Probe((n, _) => { if (n == 3) cts.Cancel(); return Task.CompletedTask; });
        var r = await Engine(probe).RunAsync(Button(new DeckAction { Type = "probe", Repeat = 100 }), _nav, cts.Token);
        Assert.Equal(ActionOutcome.Cancelled, r.Outcome);
        Assert.Equal(3, probe.Runs);
    }

    [Fact]
    public async Task CancelAllInterruptsTheRealPauseAtOnce()
    {
        var started = new TaskCompletionSource();
        var probe = new Probe((_, _) => { started.TrySetResult(); return Task.CompletedTask; });
        using var engine = new ActionEngine(new ActionContext { Platform = _sim.Services, Http = new HttpClient() }, new[] { probe });
        var run = engine.RunAsync(Button(new DeckAction { Type = "probe", Repeat = 100, RepeatDelay = 10_000 }), _nav);
        await started.Task;
        engine.CancelAll();
        Assert.Equal(ActionOutcome.Cancelled, (await run.WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        Assert.Equal(1, probe.Runs);
    }

    [Fact]
    public async Task EachPassKeepsItsOwnTimeoutAndAFailureStopsTheRest()
    {
        var slow = new Probe((n, ct) => n == 2 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask, TimeSpan.FromMilliseconds(100));
        var r = await Engine(slow).RunAsync(Button(new DeckAction { Type = "probe", Repeat = 5 }), _nav);
        Assert.Equal((ActionOutcome.TimedOut, 2), (r.Outcome, slow.Runs));

        var broken = new Probe((n, _) => n == 2 ? throw new InvalidOperationException("cassé") : Task.CompletedTask);
        r = await Engine(broken).RunAsync(Button(new DeckAction { Type = "probe", Repeat = 5 }), _nav);
        Assert.Equal((ActionOutcome.Failed, "cassé", 2), (r.Outcome, r.Message, broken.Runs));
    }

    // ---------- conditions ----------

    async Task<bool> Runs(DeckCondition condition, DeckButton? owner = null)
    {
        _sim.Log.Clear();
        var button = Button(Key("f13", condition));
        button.States = owner?.States;
        var r = await Engine().RunAsync(button, _nav);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(_sim.Log.Count == 0, r.NothingRan);
        return _sim.Log.Count == 1;
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("Chrome.exe")]
    [InlineData(@"C:\Program Files\Google\chrome.exe")]
    public async Task TheForegroundProgramIsRecognizedByItsName(string value)
    {
        _sim.Foreground = "chrome";
        Assert.True(await Runs(new() { Type = "foreground", Value = value }));
        Assert.False(await Runs(new() { Type = "foreground", Value = value, Not = true }));
        _sim.Foreground = null;
        Assert.False(await Runs(new() { Type = "foreground", Value = value }));
        Assert.True(await Runs(new() { Type = "foreground", Value = value, Not = true }));
    }

    [Fact]
    public async Task ARunningProgramNeedsNoWindow()
    {
        var condition = new DeckCondition { Type = "running", Value = "obs64" };
        Assert.False(await Runs(condition));
        _sim.BackgroundPrograms.Add("obs64");
        Assert.True(await Runs(condition));
    }

    [Fact]
    public async Task UnknownDataNeverRunsTheStepEvenNegated()
    {
        var on = new DeckCondition { Type = "data", Value = "discord.mute" };
        var off = new DeckCondition { Type = "data", Value = "discord.mute", Not = true };
        Assert.False(await Runs(on));
        Assert.False(await Runs(off));       // Discord fermé : on ne sait pas, on ne fait rien
        _data["discord.mute"] = "true";
        Assert.True(await Runs(on));
        Assert.False(await Runs(off));
        _data["obs.scene"] = "Jeu";
        Assert.True(await Runs(new() { Type = "data", Value = "obs.scene", Expected = "jeu" }));
        Assert.False(await Runs(new() { Type = "data", Value = "obs.scene", Expected = "Pause" }));
    }

    [Fact]
    public async Task AToggleIsReadByItsIdOrFromTheButtonItself()
    {
        _toggles["abc"] = true;
        Assert.True(await Runs(new() { Type = "toggle", Value = "abc" }));
        Assert.False(await Runs(new() { Type = "toggle", Value = "disparue", Not = true }));
        Assert.True(await Runs(new() { Type = "toggle" }, new DeckButton { States = new() { Id = "abc" } }));
        Assert.False(await Runs(new() { Type = "toggle" }));     // pas une bascule
    }

    [Fact]
    public async Task ASkippedStepLetsTheFollowingOnesRun()
    {
        var r = await Engine().RunAsync(Button(Key("a", new() { Type = "running", Value = "x" }), Key("b")), _nav);
        Assert.True(r.Ok);
        Assert.False(r.NothingRan);
        Assert.Equal(new[] { "hotkey b" }, _sim.Log);
    }

    [Theory]
    [InlineData("weather", "pluie")]      // version plus récente, fichier modifié à la main
    [InlineData("", null)]
    [InlineData("foreground", null)]
    [InlineData("data", "sans-point")]
    public async Task AnUnknownOrIncompleteConditionFailsInsteadOfRunning(string type, string? value)
    {
        var condition = new DeckCondition { Type = type, Value = value };
        var r = await Engine().RunAsync(Button(Key("a", condition)), _nav);
        Assert.Equal((ActionOutcome.Failed, 0), (r.Outcome, r.Step));
        Assert.Empty(_sim.Log);
        Assert.Contains(ActionValidator.Validate(Key("a", condition), new DeckConfig(), null), i => i.Severity == Severity.Error);
    }

    [Fact]
    public void ToggleReferencesAreValidatedAndDescribed()
    {
        var doc = Samples.Doc("Micro", "Autre");
        var buttons = doc.Config.Profiles[0].Pages[0].Buttons;
        buttons[0].States = new DeckButtonStates { Id = "abc" };
        Assert.Equal(new[] { ("abc", "Micro") }, StepConditions.Toggles(doc.Config));
        Assert.Contains("Micro", StepConditions.Describe(new() { Type = "toggle", Value = "abc" }, doc.Config), StringComparison.Ordinal);
        Assert.Null(StepConditions.Problem(new() { Type = "toggle", Value = "abc" }, doc.Config));
        Assert.NotNull(StepConditions.Problem(new() { Type = "toggle", Value = "zzz" }, doc.Config));

        buttons[1].Actions[0].Condition = new() { Type = "toggle" };
        Assert.Contains(ActionValidator.Validate(buttons[1], doc.Config, null), i => i.Severity == Severity.Error);
        buttons[0].Actions[0].Condition = new() { Type = "toggle" };
        Assert.DoesNotContain(ActionValidator.Validate(buttons[0], doc.Config, null), i => i.Severity == Severity.Error);
    }

    [Fact]
    public void ToggleStateFollowsTheStoreOrTheSource()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sd-macro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var doc = Samples.Doc("Micro");
            var b = doc.Config.Profiles[0].Pages[0].Buttons[0];
            b.States = new DeckButtonStates { Id = "abc" };
            var store = new ToggleStateStore(dir);
            Assert.False(StepConditions.ToggleState(doc.Config, "abc", _ => null, store));
            store.Set("abc", true);
            Assert.True(StepConditions.ToggleState(doc.Config, "abc", _ => null, store));
            Assert.Null(StepConditions.ToggleState(doc.Config, "zzz", _ => null, store));
            b.States.Source = "discord.mute";
            Assert.False(StepConditions.ToggleState(doc.Config, "abc", _ => "false", store));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------- format ----------

    [Fact]
    public void AnOldConfigurationIsWrittenBackWithoutAnyNewKey()
    {
        var json = ConfigStore.Serialize(ConfigStore.DefaultConfig());
        Assert.Equal(json, ConfigStore.Serialize(ConfigStore.Parse(json)));
        foreach (var key in new[] { "\"Repeat\"", "\"RepeatDelay\"", "\"Condition\"" }) Assert.DoesNotContain(key, json, StringComparison.Ordinal);
    }

    [Fact]
    public void NewKeysRoundTripAndAreRepaired()
    {
        const string steps = """
            [ { "Type": "hotkey", "Value": "a", "Repeat": 500, "RepeatDelay": 99999, "Condition": { "Type": " FOREGROUND ", "Value": " chrome ", "Expected": " " } },
              { "Type": "hotkey", "Value": "b", "Repeat": 1, "RepeatDelay": 300 },
              { "Type": "hotkey", "Value": "c", "Condition": { "Type": "weather", "Value": "pluie", "Not": true } } ]
            """;
        var cfg = ConfigStore.Parse("{ \"Version\": 2, \"Profiles\": [ { \"Name\": \"P\", \"Pages\": [ { \"Name\": \"A\", \"Buttons\": [ { \"Label\": \"x\", \"Actions\": " + steps
            + ", \"States\": { \"Alternate\": { \"Actions\": " + steps + " } } } ] } ] } ] }");
        cfg = ConfigStore.Parse(ConfigStore.Serialize(cfg));
        var button = cfg.Profiles[0].Pages[0].Buttons[0];
        foreach (var actions in new[] { button.Actions, button.States!.Alternate.Actions! })
        {
            Assert.Equal((100, 10_000), (actions[0].Repeat, actions[0].RepeatDelay));
            Assert.Equal(("foreground", "chrome", null, false), (actions[0].Condition!.Type, actions[0].Condition!.Value, actions[0].Condition!.Expected, actions[0].Condition!.Not));
            Assert.Equal((0, 0), (actions[1].Repeat, actions[1].RepeatDelay));
            Assert.Equal(("weather", true), (actions[2].Condition!.Type, actions[2].Condition!.Not));   // gardée : la retirer ferait exécuter l'étape
        }
    }

    [Fact]
    public void AConditionNeverHidesARiskyAction() =>
        Assert.True(ActionValidator.IsRisky(new DeckAction { Type = "script", Value = "x", Repeat = 3, Condition = new() { Type = "running", Value = "x" } }));

    [Fact]
    public void ConditionIdentifiersAreFrozen() =>
        Assert.Equal(new[] { "foreground", "running", "data", "toggle" }, StepConditions.All.Select(c => c.Type));

    [Fact]
    public void WindowsFindsARunningProcess()
    {
        var windows = StreamDak.Platform.Windows.WindowsPlatform.Create().Windows;
        Assert.True(windows.IsRunning(System.Diagnostics.Process.GetCurrentProcess().ProcessName));
        Assert.False(windows.IsRunning("programme-qui-n-existe-pas"));
    }
}

/// <summary>Le conteneur réel branche les données et les bascules sur les conditions du moteur.</summary>
[Collection("ui")]
public class StepMacroCompositionTests(WpfHost host)
{
    [Fact]
    public void TheEngineReadsTheTogglesOfTheOpenConfiguration()
    {
        var cfg = Samples.Doc("Micro").Config;
        cfg.Profiles[0].Pages[0].Buttons[0].States = new DeckButtonStates { Id = "macro-test" };
        host.Reset(cfg);
        var toggles = (ToggleStateStore)host.Services.GetService(typeof(ToggleStateStore))!;
        var context = host.Engine.Context;
        Assert.False(context.ReadToggle("macro-test"));
        toggles.Set("macro-test", true);
        Assert.True(context.ReadToggle("macro-test"));
        toggles.Set("macro-test", false);
        Assert.Null(context.ReadToggle("inconnue"));
        Assert.Null(context.ReadData("inconnue.cle"));
    }
}
