using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Panneaux du mode édition : une carte par étape, onglets, catalogue par catégories, raccourcis lisibles (ADR 0056).</summary>
[Collection("ui")]
public class EditPanelsTests
{
    Place Root => new(Doc.ActiveProfile.Name, 0);
    readonly WpfHost _host;
    public EditPanelsTests(WpfHost host) { _host = host; }
    DeckDocument Doc => _host.Document;

    static DeckAction Step(string type, string value, string? args = null) => new() { Type = type, Value = value, Args = args };

    static DeckButton Macro() => new()
    {
        Label = "Macro", Icon = "Flash24",
        Actions =
        {
            Step("focus", "chrome", "chrome.exe"), Step("delay", "150"), Step("hotkey", "ctrl+shift+esc"),
            Step("http", "https://hooks.exemple.fr/secret-123"), Step("media", "playpause"), Step("hotkey", ""),
        },
    };

    PropertiesViewModel Show(DeckButton button, out EditorViewModel editor)
    {
        _host.Reset();
        var vm = _host.Run(() => _host.Create<EditorViewModel>(new FakeShell()));
        _host.Run(() => { Doc.PutButton(Root, 12, button, "test"); vm.GoTo(Root, 12); });
        editor = vm;
        return vm.Properties;
    }

    static int Expanded(PropertiesViewModel p) => p.Steps.IndexOf(p.Steps.Single(s => s.IsExpanded));

    [Fact]
    public void OnlyTheCurrentStepIsExpandedAndItFollowsMovesAndRemovals()
    {
        var p = Show(Macro(), out var editor);
        _host.Run(() =>
        {
            Assert.Equal(5, Expanded(p));                              // la première étape à compléter
            p.Steps[2].ExpandCommand.Execute(null);
            Assert.Equal(2, Expanded(p));
            p.Steps[2].Value = "ctrl+c";
            p.Flush();
            Doc.UpdateSettings(c => c.Theme = "light", "test");        // panneau rechargé : la même étape reste dépliée
            Assert.Equal(2, Expanded(p));
            p.Steps[2].MoveUpCommand.Execute(null);
            Assert.Equal(1, Expanded(p));
            Assert.Equal("hotkey", p.Steps[1].Type);
            p.Steps[1].RemoveCommand.Execute(null);
            Assert.Equal(1, Expanded(p));                              // la suivante prend sa place
            p.AddStepCommand.Execute(null);
            Assert.Equal(p.Steps.Count - 1, Expanded(p));
            p.Steps[0].ExpandCommand.Execute(null);
            p.ExpandFirstInvalidStep();
            Assert.True(p.Steps.Single(s => s.IsExpanded).HasErrors);
            editor.GoTo(Root, 0);
            Assert.True(Assert.Single(p.Steps).IsExpanded);            // une seule étape : toujours ses réglages
        });
    }

    [Fact]
    public void ACollapsedStepSaysWhatItDoesWithoutShowingAWebhookPath()
    {
        var p = Show(Macro(), out _);
        _host.Run(() =>
        {
            Assert.Equal(new[] { "chrome", "150 ms", "Ctrl + Maj + Échap", "hooks.exemple.fr", "Lecture / Pause", "à compléter" }, p.Steps.Select(s => s.Summary));
            Assert.Equal("Étape 3, Raccourci : Ctrl + Maj + Échap", p.Steps[2].LineName);
            Assert.Contains("Erreur : ", p.Steps[5].LineName);
            Assert.DoesNotContain("secret", p.Steps[3].LineName);
        });
    }

    [Fact]
    public void TouchingAStepOpensAndClosesItsSettings()
    {
        var p = Show(Macro(), out var editor);
        _host.Run(() =>
        {
            Assert.Equal("6 étapes, dans l'ordre", p.StepsCaption);
            Assert.True(p.Steps[5].IsSettingsOpen);                    // à compléter : ses réglages sont là
            p.Steps[2].ToggleSettingsCommand.Execute(null);
            Assert.Equal((true, true, "Fermer"), (p.Steps[2].IsExpanded, p.Steps[2].IsSettingsOpen, p.Steps[2].SettingsLabel));
            Assert.Equal((false, false, "Régler"), (p.Steps[5].IsExpanded, p.Steps[5].IsSettingsOpen, p.Steps[5].SettingsLabel));
            Doc.UpdateSettings(c => c.Theme = "light", "test");        // panneau rechargé : les réglages restent ouverts
            Assert.True(p.Steps[2].IsSettingsOpen);
            p.Steps[2].ToggleSettingsCommand.Execute(null);
            Assert.Equal((true, false), (p.Steps[2].IsExpanded, p.Steps[2].IsSettingsOpen));

            editor.GoTo(Root, 0);                                      // une étape complète : repliée, ses deux commandes visibles
            Assert.Equal("Quand tu appuies", p.StepsCaption);
            Assert.Equal((true, false), (p.Steps[0].IsExpanded, p.Steps[0].IsSettingsOpen));
        });
    }

    [Fact]
    public void TheTabIsKeptFromOneButtonToTheNextAndAFewIconsAreShownFirst()
    {
        var p = Show(Macro(), out var editor);
        _host.Run(() =>
        {
            Assert.True(p.IsActionTab);
            p.ShowTabCommand.Execute(PropertiesTab.Appearance);
            editor.GoTo(Root, 0);                                      // changer la couleur de plusieurs touches à la suite
            Assert.True(p.IsAppearanceTab);
            Assert.Equal(12, p.Swatches.Count);
            Assert.Equal(PropertiesViewModel.Palette.Length, PropertiesViewModel.PaletteNames.Length);
            Assert.InRange(p.IconChoices.Count, 18, 24);
            Assert.Empty(p.EmojiChoices);
            p.ToggleAllIconsCommand.Execute(null);
            Assert.True(p.IconChoices.Count > 24);
            Assert.NotEmpty(p.EmojiChoices);
        });
    }

    [Fact]
    public void TheCatalogOpensACategoryAndComesBackHome()
    {
        _host.Reset();
        var vm = _host.Run(() => _host.Create<EditorViewModel>(new FakeShell()));
        _host.Run(() =>
        {
            var c = vm.Catalog;
            Assert.True(c.IsHome);
            Assert.False(c.HasRecents);
            c.OpenCommand.Execute(c.Categories.First(s => s.Title == ActionCatalog.Multimedia));
            Assert.True(c.IsSectionOpen);
            Assert.NotEmpty(c.ShownItems);
            Assert.Empty(c.Categories);
            c.Refresh();                                               // sections recréées : la catégorie reste ouverte
            Assert.Equal(ActionCatalog.Multimedia, c.OpenSection!.Title);
            c.BackCommand.Execute(null);
            Assert.True(c.IsHome);

            c.OpenCommand.Execute(c.Categories[^1]);                   // intégrations non activées : une tuile par intégration
            var group = c.Categories[0];
            c.OpenCommand.Execute(group);
            Assert.Equal(group.Title, c.OpenSection!.Title);
            Assert.NotEmpty(c.ShownItems);
            c.BackCommand.Execute(null);
            Assert.NotEmpty(c.Categories);

            vm.SelectIndex(13);                                        // une autre case : retour à l'accueil
            Assert.True(c.IsHome);
            c.OpenCommand.Execute(c.Categories.First(s => s.Title == ActionCatalog.Multimedia));
            c.ShownItems[0].AddCommand.Execute(null);
            Assert.NotNull(Doc.Get(vm.Place, 13));
            vm.SelectIndex(14);
            Assert.True(c.IsHome);
            Assert.True(c.HasRecents);
        });
    }

    /// <summary>Rendu réel du mode édition : lignes d'étape, onglets, catalogue, raccourci lisible par-dessus le champ. Captures gardées avec STREAMDAK_SHOTS.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void TheEditPanelsStayCompact(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var vm = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Render(win, $"edition-{theme}", 1600, 900);
            _host.Run(() =>
            {
                Doc.PutButton(Root, 12, Macro(), "test");
                Doc.AddRecent("key.copy"); Doc.AddRecent("audio.mute"); Doc.ToggleFavorite("sys.desktop");
                vm.IsEdit = true;
                vm.Editor!.GoTo(Root, 12);
                vm.Editor.Properties.Steps[2].ExpandCommand.Execute(null);
                vm.Editor.Properties.GlobalHotkey = "ctrl+alt+f9";
                vm.Editor.Properties.Flush();
            });
            _host.Settle();
            _host.Render(win, $"edition-macro-{theme}", 1600, 900);
            _host.Run(() =>
            {
                foreach (var step in vm.Editor!.Properties.Steps)
                {
                    var line = WpfHost.Descendants<Button>(win.DeckProps).Single(b => ReferenceEquals(b.Command, step.ToggleSettingsCommand));
                    Assert.InRange(line.ActualHeight, 44, 64);
                    Assert.Equal(step.LineName, AutomationProperties.GetName(line));
                }
                var box = WpfHost.Descendants<Wpf.Ui.Controls.TextBox>(win.DeckProps).Single(b => b.Text == "ctrl+shift+esc");
                Assert.Equal(vm.Editor.Properties.Steps[2].HotkeyText, box.Tag);
                Assert.Equal(Colors.Transparent, ((SolidColorBrush)box.Foreground).Color);     // le texte tapé reste la valeur, seul l'affichage change
                Assert.Equal("ctrl+shift+esc", Doc.Get(Root, 12)!.Actions[2].Value);
                vm.Editor.Properties.Steps[2].Value = "ctrl+blabla";
                Assert.NotEqual(Colors.Transparent, ((SolidColorBrush)box.Foreground).Color);  // saisie non valide : montrée telle quelle
            });
            _host.Settle();
            var path = _host.Render(win, $"edition-modif-{theme}", 1600, 900);
            Assert.True(File.Exists(path));
            _host.Run(() =>
            {
                vm.Editor!.Properties.Tab = PropertiesTab.Appearance;
            });
            _host.Render(win, $"edition-apparence-{theme}", 1600, 900);
            _host.Run(() =>
            {
                foreach (var b in WpfHost.Descendants<Button>(win.DeckProps).Where(b => b.DataContext is SwatchViewModel or IconPickViewModel && b.ActualHeight > 0))
                    Assert.True(b.ActualHeight >= 36 && b.ActualWidth >= 36);
                vm.Editor!.Properties.Tab = PropertiesTab.Options;
            });
            _host.Render(win, $"edition-options-{theme}", 1600, 900);
            _host.Run(() =>
            {
                vm.Editor!.Properties.Steps[2].Value = "ctrl+c";
                vm.Editor.Properties.Tab = PropertiesTab.Action;
                vm.Editor.GoTo(Root, 13);
            });
            _host.Settle();
            _host.Render(win, $"edition-case-vide-{theme}", 1600, 900);
            _host.Run(() =>
            {
                foreach (var b in WpfHost.Descendants<Button>(win.DeckCatalog).Where(b => b.DataContext is CatalogSectionViewModel && b.ActualHeight > 0))
                    Assert.True(b.ActualHeight >= 44, $"{b.DataContext} : {b.ActualHeight}");
                vm.Editor!.Catalog.OpenCommand.Execute(vm.Editor.Catalog.Categories.First(s => s.Title == ActionCatalog.Multimedia));
            });
            _host.Settle();
            _host.Render(win, $"edition-catalogue-{theme}", 1600, 900);
            _host.Run(() => _ = vm.QuitEditCommand.ExecuteAsync(null));
            _host.Settle();
            _host.Render(win, $"edition-tout-annuler-{theme}", 1600, 900);
            _host.Run(() => vm.Dialog?.CancelCommand.Execute(null));
            _host.Render(win, $"edition-etroit-{theme}", 1100, 700);
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }
}
