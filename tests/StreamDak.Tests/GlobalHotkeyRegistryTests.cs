using System.Linq;
using StreamDak.Hotkeys;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Accord entre la configuration et les raccourcis enregistrés auprès du système, sans deck ni interface.</summary>
public class GlobalHotkeyRegistryTests
{
    readonly SimulatedHotkeyService _service = new();
    readonly GlobalHotkeyRegistry _registry;
    public GlobalHotkeyRegistryTests() => _registry = new GlobalHotkeyRegistry(_service);

    static DeckConfig With(params DeckButton[] buttons)
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles.ForEach(p => p.Pages.ForEach(page => page.Buttons.Clear()));
        cfg.Profiles[0].Pages[0].Buttons.AddRange(buttons);
        return cfg;
    }

    static DeckButton Btn(string label, string? hotkey) => new() { Label = label, GlobalHotkey = hotkey };

    [Fact]
    public void RefusalsAreCountedOnceAndExplainedPerButton()
    {
        _service.Taken.Add("ctrl+alt+f9");
        var (ok, taken, twin) = (Btn("Un", "ctrl+alt+f1"), Btn("Deux", "ctrl+alt+f9"), Btn("Un", "ctrl+alt+f1"));
        var cfg = With(ok, taken, twin);

        Assert.Equal(2, _registry.Sync(cfg));
        Assert.Equal(0, _registry.Sync(cfg));                       // rien n'a changé : rien à annoncer de nouveau
        Assert.Null(_registry.ProblemOf(ok));
        Assert.Equal("Déjà utilisé par une autre application", _registry.ProblemOf(taken));
        Assert.Equal("Déjà utilisé par « Un »", _registry.ProblemOf(twin));
        Assert.Same(ok, _registry.ButtonFor(_service.Registered.Single().Key));
    }

    [Fact]
    public void ARemovedHotkeyIsReleasedInTheSystem()
    {
        var button = Btn("Un", "ctrl+alt+f1");
        var cfg = With(button);
        _registry.Sync(cfg);
        int id = _service.Registered.Single().Key;

        button.GlobalHotkey = null;
        Assert.Equal(0, _registry.Sync(cfg));
        Assert.Empty(_service.Registered);
        Assert.Null(_registry.ButtonFor(id));
    }

    [Fact]
    public void AReloadedConfigurationTargetsTheNewButtons()
    {
        _registry.Sync(With(Btn("Un", "ctrl+alt+f1")));
        var reloaded = Btn("Un", "ctrl+alt+f1");                    // même contenu, autre objet (annuler, rechargement)
        _registry.Sync(With(reloaded));
        Assert.Same(reloaded, _registry.ButtonFor(_service.Registered.Single().Key));
    }
}
