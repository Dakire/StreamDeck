using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Panneaux du mode édition : étapes réduites à une ligne, « Annuler / Enregistrer » seulement s'il y a une modification, raccourcis lisibles.</summary>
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
    public void CancelAndSaveAreOfferedOnlyWhileTheCellDiffersFromItsOriginalState()
    {
        var p = Show(Macro(), out var editor);
        _host.Run(() =>
        {
            Assert.False(p.HasPendingChanges);
            p.Title = "Autre";
            Assert.True(p.HasPendingChanges);                          // dès la frappe
            p.Title = "Macro";
            Assert.False(p.HasPendingChanges);                         // revenu au texte d'origine
            p.Title = "Autre";
            p.Flush();
            Assert.True(p.HasPendingChanges);                          // validé mais encore annulable
            editor.CancelButtonCommand.Execute(null);
            Assert.False(p.HasPendingChanges);
            Assert.Equal("Macro", Doc.Get(Root, 12)!.Label);

            p.ShowTitle = false;                                       // choix immédiat
            Assert.True(p.HasPendingChanges);
            editor.SaveButtonCommand.Execute(null);
            Assert.False(p.HasPendingChanges);

            p.Color = "pas une couleur";                               // saisie refusée : « Annuler » permet d'en sortir
            Assert.True(p.HasPendingChanges);
            editor.CancelButtonCommand.Execute(null);
            Assert.False(p.HasPendingChanges);
            Assert.Equal("", p.ColorError);

            editor.GoTo(Root, 13);
            Assert.False(p.HasPendingChanges);
            editor.AddCatalogActionById("media.playpause", 13);
            Assert.True(p.HasPendingChanges);                          // bouton créé dans la case : « Annuler » la vide
        });
    }

    /// <summary>Rendu réel du mode édition : lignes de 36 px, paire masquée puis affichée, raccourci lisible par-dessus le champ. Captures gardées avec STREAMDAK_SHOTS.</summary>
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
                vm.Editor.SaveButtonCommand.Execute(null);
            });
            _host.Settle();
            _host.Render(win, $"edition-macro-{theme}", 1600, 900);
            // Barre qui porte « Annuler / Enregistrer » (bouton › rangée › bordure)
            Visibility SaveBar() => ((FrameworkElement)((FrameworkElement)WpfHost.Descendants<Button>(win.DeckProps)
                .Single(b => ReferenceEquals(b.Command, vm.Editor!.SaveButtonCommand)).Parent).Parent).Visibility;
            _host.Run(() =>
            {
                Assert.Equal(Visibility.Collapsed, SaveBar());
                foreach (var step in vm.Editor!.Properties.Steps)
                {
                    var line = WpfHost.Descendants<Button>(win.DeckProps).Single(b => ReferenceEquals(b.Command, step.ExpandCommand));
                    Assert.Equal(step.IsExpanded ? Visibility.Collapsed : Visibility.Visible, line.Visibility);
                    if (!step.IsExpanded) Assert.InRange(line.ActualHeight, 36, 40);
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
                Assert.Equal(Visibility.Visible, SaveBar());
                foreach (var s in vm.Editor!.Catalog.Sections.Where(s => s.Groups.Count > 0)) s.IsExpanded = true;
                var scroll = WpfHost.Descendants<ScrollViewer>(win.DeckCatalog).First(s => s.ScrollableHeight > 0 || s.Name.Length == 0);
                scroll.ScrollToEnd();
            });
            System.Threading.Thread.Sleep(400);                         // fin de l'animation d'ouverture de la section
            _host.Settle();
            _host.Render(win, $"edition-catalogue-{theme}", 1600, 900);
            _host.Run(() => { vm.Editor!.CancelButtonCommand.Execute(null); _ = vm.QuitEditCommand.ExecuteAsync(null); });
            _host.Settle();
            _host.Render(win, $"edition-tout-annuler-{theme}", 1600, 900);
            _host.Run(() => vm.Dialog?.CancelCommand.Execute(null));
            _host.Render(win, $"edition-etroit-{theme}", 1100, 700);
        }
        finally { _host.Run(win.Close); }
    }
}
