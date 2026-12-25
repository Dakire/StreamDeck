using System.Collections.Generic;
using System.Linq;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Menu décrit affiché dans la feuille du deck, sans fenêtre ni deck.</summary>
public class SheetMenuTests
{
    readonly List<object> _entries = new();
    readonly List<string> _log = new();
    readonly SheetMenu _menu;

    public SheetMenuTests() { _menu = new SheetMenu(_entries, () => _log.Add("fermée")); }

    MenuEntryViewModel Entry(string text) => _entries.OfType<MenuEntryViewModel>().Single(e => e.Text == text);

    [Fact]
    public void AnEntryClosesTheSheetBeforeRunning()
    {
        _menu.Open("Titre", new MenuItemSpec[] { new("Agir", () => _log.Add("action")) });
        Entry("Agir").Command.Execute(null);
        Assert.Equal(new[] { "fermée", "action" }, _log);
    }

    [Fact]
    public void DisabledCheckedAndDangerousEntriesAreShownAsSuch()
    {
        _menu.Open("Titre", new MenuItemSpec[]
        {
            new("Grisée", () => { }, Enabled: false), new("Sans action"), new("Cochée", () => { }, Checked: true), new("Supprimer", () => { }, Danger: true),
        });
        Assert.False(Entry("Grisée").Command.CanExecute(null));
        Assert.False(Entry("Sans action").Command.CanExecute(null));
        Assert.Equal("✓", Entry("Cochée").Trailing);
        Assert.True(Entry("Supprimer").IsDanger);
    }

    [Fact]
    public void SeparatorsNeverStartEndOrRepeat()
    {
        var line = MenuItemSpec.Separator;
        _menu.Open("Titre", new[] { line, new MenuItemSpec("A", () => { }), line, line, new MenuItemSpec("B", () => { }), line });
        Assert.Equal(new[] { typeof(MenuHeaderViewModel), typeof(MenuEntryViewModel), typeof(MenuSeparatorViewModel), typeof(MenuEntryViewModel) },
            _entries.Select(e => e.GetType()));
    }

    [Fact]
    public void AClosedMenuIsNotRenderedAgain()
    {
        _menu.Open("Titre", new MenuItemSpec[] { new("A", () => { }) });
        _menu.Close();
        _entries.Clear();
        _menu.Render();
        Assert.False(_menu.IsOpen);
        Assert.Empty(_entries);
    }
}
