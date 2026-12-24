using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.Hotkeys;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Raccourcis clavier globaux branchés au deck : enregistrement, exécution du bouton et raison d'un refus dans l'inspecteur.</summary>
[Collection("ui")]
public sealed class GlobalHotkeyDeckTests : IDisposable
{
    readonly WpfHost _host;
    readonly SimulatedHotkeyService _hotkeys;

    public GlobalHotkeyDeckTests(WpfHost host)
    {
        _host = host;
        _hotkeys = (SimulatedHotkeyService)host.Services.GetRequiredService<IHotkeyService>();
        _hotkeys.Taken.Clear();
    }

    /// <summary>Le service est partagé par toute la collection : les refus simulés ne débordent pas sur les autres tests.</summary>
    public void Dispose() => _hotkeys.Taken.Clear();

    static DeckButton Btn(string label, string? hotkey, string page = "B") =>
        new() { Label = label, Icon = "Star24", GlobalHotkey = hotkey, Actions = { new DeckAction { Type = "page", Value = page } } };

    MainViewModel NewDeck(params DeckButton[] buttons)
    {
        var first = new DeckPage { Name = "A" };
        first.Buttons.AddRange(buttons);
        _host.Reset(new DeckConfig
        {
            Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark",
            Profiles =
            {
                new DeckProfile
                {
                    Name = "P", Columns = 3, Rows = 2,
                    Pages = { first, new DeckPage { Name = "B", Buttons = { Btn("Sur B", "ctrl+alt+f8", "A") } } },
                },
            },
        });
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    static PropertiesViewModel Inspect(MainViewModel vm, int index)
    {
        if (!vm.IsEdit) vm.IsEdit = true;
        vm.Editor!.SelectIndex(index);
        return vm.Editor.Properties;
    }

    [Fact]
    public void AHotkeyOwnedByAnotherApplicationIsExplainedInTheInspectorUntilItIsChanged()
    {
        _hotkeys.Taken.Add("ctrl+alt+f9");
        var vm = NewDeck(Btn("Pris", "ctrl+alt+f9"), Btn("Libre", "ctrl+alt+f1"));
        _host.Run(() =>
        {
            Assert.Equal("", Inspect(vm, 1).GlobalHotkeyError);
            var p = Inspect(vm, 0);
            Assert.Equal("Déjà utilisé par une autre application", p.GlobalHotkeyError);

            p.Title = "Renommé";
            p.Flush();
            Assert.Equal("Déjà utilisé par une autre application", p.GlobalHotkeyError);   // le refus suit le bouton, pas son titre

            p.GlobalHotkey = "ctrl+alt+f2";
            p.Flush();
            Assert.Equal("", p.GlobalHotkeyError);
            Assert.Contains("ctrl+alt+f2", _hotkeys.Registered.Values);

            p.GlobalHotkey = "Ctrl + Alt + F9";
            p.Flush();
            Assert.Equal("Déjà utilisé par une autre application", p.GlobalHotkeyError);   // dès la validation, sans changer de case
        });
    }

    [Fact]
    public void ADuplicateIsExplainedOnTheRefusedButtonOnlyEvenWithTheSameTitle()
    {
        var vm = NewDeck(Btn("Micro", "ctrl+alt+f1"), Btn("Micro", "ctrl+alt+f1"));
        _host.Run(() =>
        {
            Assert.Equal("", Inspect(vm, 0).GlobalHotkeyError);
            Assert.Equal("Déjà utilisé par « Micro »", Inspect(vm, 1).GlobalHotkeyError);

            var owner = Inspect(vm, 0);
            owner.Title = "Casque";
            owner.Flush();
            Assert.Equal("Déjà utilisé par « Casque »", Inspect(vm, 1).GlobalHotkeyError);

            Inspect(vm, 0).GlobalHotkey = "";
            Assert.Equal("", Inspect(vm, 1).GlobalHotkeyError);                             // la combinaison est libérée
        });
    }

    [Fact]
    public void ASyntaxErrorBeingTypedSurvivesAnotherChange()
    {
        var vm = NewDeck(Btn("Un", "ctrl+alt+f1"));
        _host.Run(() =>
        {
            var p = Inspect(vm, 0);
            p.GlobalHotkey = "f1";
            var error = p.GlobalHotkeyError;
            Assert.NotEqual("", error);
            p.Title = "Autre";
            p.Flush();
            Assert.Equal(error, p.GlobalHotkeyError);
        });
    }

    [Fact]
    public void PressingAHotkeyRunsItsButtonFromAnyPageButNotWhileEditing()
    {
        var vm = NewDeck(Btn("Vers B", "ctrl+alt+f1"));
        void Press(string combo)
        {
            _host.Run(() => _hotkeys.Press(_hotkeys.Registered.First(r => r.Value == combo).Key));
            _host.Settle();
        }
        bool Shows(string label) => _host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().Any(t => t.Label == label));

        Press("ctrl+alt+f8");                                                               // bouton de la page B, absent de la grille
        Assert.True(Shows("Vers B"));
        Press("ctrl+alt+f1");
        Assert.True(Shows("Sur B"));
        Press("ctrl+alt+f8");
        Assert.True(Shows("Vers B"));

        _host.Run(() => vm.IsEdit = true);
        Press("ctrl+alt+f1");
        Assert.True(Shows("Vers B"));
    }
}
