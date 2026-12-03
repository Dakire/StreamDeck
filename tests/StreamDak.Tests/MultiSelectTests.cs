using System.Linq;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Opérations groupées du document (AUDIT-3 2.1) : une étape d'annulation chacune, libellée avec le nombre de boutons. Logique pure.</summary>
public class GroupOperationTests
{
    static DeckButton B(string label) => new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };

    static (DeckDocument Doc, Place Here) Doc()
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P" };
        var profile = new DeckProfile { Name = "P", Columns = 4, Rows = 2 };
        profile.Pages.Add(new DeckPage { Name = "A", Buttons = { B("a0"), B("a1"), B("a2"), DeckDocument.NewFolder("Jeux"), B("a4") } });
        profile.Pages.Add(new DeckPage { Name = "B", Buttons = { B("b0") } });
        cfg.Profiles.Add(profile);
        return (new DeckDocument(cfg), new Place("P", 0));
    }

    [Fact]
    public void DeletingSeveralButtonsIsOneUndoStepNamedWithTheCount()
    {
        var (doc, here) = Doc();
        Assert.True(doc.ClearButtons(here, new[] { 0, 2, 4 }).Ok);
        Assert.Equal("Supprimer 3 boutons", doc.UndoLabel);
        Assert.Null(doc.Get(here, 0));
        Assert.Equal("a1", doc.Get(here, 1)!.Label);                 // les voisines gardent leur place
        Assert.True(doc.Undo());
        Assert.Equal(new[] { "a0", "a1", "a2", "Jeux", "a4" }, doc.Container(here)!.Select(b => b.Label));
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void RecoloringAndDuplicatingAreSingleStepsToo()
    {
        var (doc, here) = Doc();
        doc.RecolorButtons(here, new[] { 0, 1 }, "#2563EB");
        Assert.Equal("Couleur de 2 boutons", doc.UndoLabel);
        Assert.All(new[] { 0, 1 }, i => Assert.Equal("#2563EB", doc.Get(here, i)!.Color));
        var r = doc.DuplicateButtons(here, new[] { 0, 1 });
        Assert.Equal("Dupliquer 2 boutons", doc.UndoLabel);
        Assert.Equal(5, r.Index);                                       // après le dernier bouton de la grille
        Assert.Equal(new[] { "a0", "a1" }, new[] { doc.Get(here, 5)!.Label, doc.Get(here, 6)!.Label });
        doc.Undo(); doc.Undo();
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void MovingSendsTheButtonsToTheFirstFreeSlotsOfTheDestination()
    {
        var (doc, here) = Doc();
        var pageB = new Place("P", 1);
        Assert.True(doc.MoveButtonsTo(here, new[] { 1, 2 }, pageB).Ok);
        Assert.Equal("Déplacer 2 boutons", doc.UndoLabel);
        Assert.Equal(new[] { "b0", "a1", "a2" }, doc.Container(pageB)!.Select(b => b.Label));
        Assert.Null(doc.Get(here, 1));
        doc.Undo();
        Assert.Equal("a1", doc.Get(here, 1)!.Label);
    }

    [Fact]
    public void AFolderCannotBeMovedIntoItself()
    {
        var (doc, here) = Doc();
        var r = doc.MoveButtonsTo(here, new[] { 0, 3 }, here.Enter(3));
        Assert.False(r.Ok);
        Assert.False(doc.CanUndo);
        Assert.True(doc.MoveButtonsTo(here, new[] { 0 }, here.Enter(3)).Ok);   // un bouton dans le dossier : permis
        Assert.Equal("a0", doc.FolderAt(here.Enter(3))!.Children![0].Label);
    }

    [Fact]
    public void CopiedButtonsArePastedTogetherFromTheChosenSlot()
    {
        var (doc, here) = Doc();
        Assert.True(doc.CopyButtons(here, new[] { 4, 0 }));
        var pageB = new Place("P", 1);
        Assert.True(doc.Paste(pageB, 1).Ok);
        Assert.Equal("Coller 2 boutons", doc.UndoLabel);
        Assert.Equal(new[] { "b0", "a0", "a4" }, doc.Container(pageB)!.Select(b => b.Label));   // dans l'ordre de la grille
        doc.Copy(here, 1);                                                                        // une copie simple remplace le groupe
        Assert.Null(doc.ClipboardGroup);
    }

    [Fact]
    public void EmptySlotsAreIgnoredAndNothingToDoIsRefused()
    {
        var (doc, here) = Doc();
        Assert.False(doc.ClearButtons(here, new[] { 9, 12 }).Ok);
        Assert.False(doc.CanUndo);
        Assert.Equal("Supprimer 1 bouton", doc.ClearButtons(here, new[] { 0, 9 }).Ok ? doc.UndoLabel : null);
    }
}

/// <summary>Sélection multiple dans le deck en mode édition (décision Q5), dans le harnais.</summary>
[Collection("ui")]
public class MultiSelectUiTests
{
    readonly WpfHost _host;
    public MultiSelectUiTests(WpfHost host) => _host = host;

    static DeckButton B(string label) => new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };

    MainViewModel EditDeck()
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark", Fullscreen = false };
        var profile = new DeckProfile { Name = "P", Columns = 4, Rows = 2 };
        profile.Pages.Add(new DeckPage { Name = "A", Buttons = { B("a0"), B("a1"), B("a2"), B("a3") } });
        profile.Pages.Add(new DeckPage { Name = "Autre", Buttons = { B("b0") } });
        cfg.Profiles.Add(profile);
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        _host.Run(() => { vm.OpenMenuCommand.Execute(null); QuickEditTests.Pick(vm, "Modifier le deck"); });
        _host.Settle();
        return vm;
    }

    static DeckTileViewModel Tile(MainViewModel vm, string label) => vm.Tiles.OfType<DeckTileViewModel>().First(t => t.Label == label);

    [Fact]
    public void InSelectModeEachTapAddsOrRemovesAButtonAndTheTilesShowIt()
    {
        var vm = EditDeck();
        _host.Run(() =>
        {
            var editor = vm.Editor!;
            editor.ToggleMultiSelectCommand.Execute(null);
            Assert.Equal("Fin de la sélection", editor.MultiSelectLabel);
            Tile(vm, "a0").Click.Execute(null);
            Tile(vm, "a2").Click.Execute(null);
            Tile(vm, "a3").Click.Execute(null);
            Tile(vm, "a3").Click.Execute(null);                                  // second toucher : retiré
            Assert.Equal(new[] { 0, 2 }, editor.MultiSelection);
            Assert.Equal("2 boutons sélectionnés", editor.MultiSelectionText);
            Assert.True(Tile(vm, "a0").IsSelected && Tile(vm, "a2").IsSelected && !Tile(vm, "a1").IsSelected);
            editor.ToggleMultiSelectCommand.Execute(null);                       // fin de la sélection : tout est vidé
            Assert.False(editor.HasMultiSelection);
        });
    }

    [Fact]
    public void DeletingTheSelectionIsUndoneInOneStep()
    {
        var vm = EditDeck();
        _host.Run(() =>
        {
            var editor = vm.Editor!;
            editor.IsMultiSelect = true;
            Tile(vm, "a1").Click.Execute(null);
            Tile(vm, "a3").Click.Execute(null);
            editor.DeleteMultiCommand.Execute(null);
            Assert.Equal(new[] { "a0", "a2" }, vm.Tiles.OfType<DeckTileViewModel>().Select(t => t.Label));
            Assert.False(editor.HasMultiSelection);
            editor.UndoCommand.Execute(null);
        });
        _host.Settle();
        _host.Run(() => Assert.Equal(new[] { "a0", "a1", "a2", "a3" }, vm.Tiles.OfType<DeckTileViewModel>().Select(t => t.Label)));
    }

    [Fact]
    public void TheColourAndMoveMenusOpenInTheDeckAndActOnTheWholeSelection()
    {
        var vm = EditDeck();
        _host.Run(() =>
        {
            var editor = vm.Editor!;
            editor.IsMultiSelect = true;
            Tile(vm, "a0").Click.Execute(null);
            Tile(vm, "a1").Click.Execute(null);
            vm.ColorSelectionCommand.Execute(null);
            Assert.Contains(vm.MenuEntries, e => e is MenuHeaderViewModel h && h.Text == "Couleur de 2 boutons");
            QuickEditTests.Pick(vm, "Bleu");
            Assert.All(new[] { 0, 1 }, i => Assert.Equal("#2563EB", _host.Document.Get(editor.Place, i)!.Color));
            Assert.Equal("Couleur de 2 boutons", _host.Document.UndoLabel);

            Assert.Equal(new[] { 0, 1 }, editor.MultiSelection);                  // la sélection reste pour enchaîner
            vm.MoveSelectionCommand.Execute(null);
            QuickEditTests.Pick(vm, "Page « Autre »");
            Assert.Equal(new[] { "b0", "a0", "a1" }, _host.Document.Container(new Place("P", 1))!.Select(b => b.Label));
            Assert.Equal("Déplacer 2 boutons", _host.Document.UndoLabel);
        });
    }

    [Fact]
    public void ANormalTapOutsideSelectModeClearsTheSelection()
    {
        var vm = EditDeck();
        _host.Run(() =>
        {
            var editor = vm.Editor!;
            editor.ToggleInSelection(0);
            editor.ToggleInSelection(1);
            Assert.Equal(2, editor.MultiCount);
            Tile(vm, "a2").Click.Execute(null);                                  // toucher simple, sans mode ni Ctrl
            Assert.False(editor.HasMultiSelection);
            Assert.Equal(2, editor.SelectedIndex);
        });
    }

    /// <summary>Capture du lot 5 : barre de sélection dans le dock, touches sélectionnées surlignées.</summary>
    [Theory]
    [InlineData("dark")] [InlineData("light")]
    public void ShotOfTheMultiSelection(string theme)
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = theme, Fullscreen = false };
        var profile = new DeckProfile { Name = "P", Columns = 4, Rows = 2 };
        profile.Pages.Add(new DeckPage { Name = "A", Buttons = { B("Copier"), B("Coller"), B("Capture"), B("Muet"), B("Volume +") } });
        cfg.Profiles.Add(profile);
        _host.Reset(cfg);
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"lot5-selection-{theme}", 1600, 900);
            _host.Run(() =>
            {
                vm.OpenMenuCommand.Execute(null);
                QuickEditTests.Pick(vm, "Modifier le deck");
                vm.Editor!.IsMultiSelect = true;
                Tile(vm, "Copier").Click.Execute(null);
                Tile(vm, "Capture").Click.Execute(null);
                Tile(vm, "Muet").Click.Execute(null);
            });
            _host.Render(win, $"lot5-selection-{theme}", 1600, 900);
            System.Threading.Thread.Sleep(400);
            _host.Settle();
            Assert.True(System.IO.File.Exists(_host.Render(win, $"lot5-selection-{theme}", 1600, 900)));
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); _host.SetTheme("dark"); }
    }
}
