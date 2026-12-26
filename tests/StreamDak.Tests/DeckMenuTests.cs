using System.Linq;
using System.Windows;
using System.Windows.Controls;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Menu des cases du deck : création en un clic, modèles, duplication, annulation, case occupée et affichage tactile.</summary>
[Collection("ui")]
public class DeckMenuTests
{
    readonly WpfHost _host;
    public DeckMenuTests(WpfHost host) { _host = host; }

    DeckDocument Doc => _host.Document;
    static readonly Place Root = new("P", 0);

    static DeckButton Btn(string label) =>
        new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };

    /// <summary>Profil « P » en 3×2 : page A avec 5 boutons (la case 5 est libre), page B vide.</summary>
    static DeckConfig Config() => new()
    {
        Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark",
        Profiles =
        {
            new DeckProfile
            {
                Name = "P", Columns = 3, Rows = 2,
                Pages =
                {
                    new DeckPage { Name = "A", Buttons = { Btn("Un"), Btn("Deux"), Btn("Trois"), Btn("Quatre"), Btn("Cinq") } },
                    new DeckPage { Name = "B" },
                },
            },
        },
    };

    (MainViewModel Vm, FakeAppWindows Windows) NewDeck(DeckConfig? cfg = null)
    {
        _host.Reset(cfg ?? Config());
        var windows = new FakeAppWindows();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), windows); v.Resize(1600, 900); return v; });
        _host.Settle();
        return (vm, windows);
    }

    static string[] Texts(MainViewModel vm) => QuickEditTests.Entries(vm).Select(e => e.Text).ToArray();
    static TileMenuTitleViewModel TitleOf(MainViewModel vm) => vm.MenuEntries.OfType<TileMenuTitleViewModel>().Single();
    static TileMenuSearchViewModel SearchOf(MainViewModel vm) => vm.MenuEntries.OfType<TileMenuSearchViewModel>().Single();
    static void Pick(MainViewModel vm, string text) => QuickEditTests.Pick(vm, text);
    static string Header(MainViewModel vm) => vm.MenuEntries.OfType<MenuHeaderViewModel>().First().Text;
    static void OpenFreeSlotMenu(MainViewModel vm) => vm.Tiles.OfType<SpacerTileViewModel>().First().Edit!.Execute(null);
    static void OpenMenuOf(MainViewModel vm, string label) => vm.Tiles.OfType<DeckTileViewModel>().First(t => t.Label == label).Edit!.Execute(null);

    // ---------- contenu des menus ----------

    [Fact]
    public void AnEmptySlotMenuOffersASearchThreeActionsTheWholeCatalogAFolderAndPaste()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            Assert.True(vm.MenuOpen);
            Assert.Equal(new[] { "Toutes les actions", "Dossier", "Coller" }, Texts(vm));
            var search = SearchOf(vm);
            Assert.Equal(3, search.Items.Count);                                 // rien d'utilisé encore : des suggestions
            Assert.Equal("Suggestions", search.Caption);
            search.Search = "volume";
            Assert.InRange(search.Items.Count, 1, 3);
            Assert.Equal("Meilleurs résultats", search.Caption);
            search.Search = "zzzzzz";
            Assert.Empty(search.Items);
            search.AcceptCommand.Execute(null);                                  // Entrée sans résultat : rien
            search.Search = "";
            search.AcceptCommand.Execute(null);                                  // Entrée sans saisie : rien non plus
            Assert.True(vm.MenuOpen);
            Assert.Null(Doc.Get(Root, 5));

            foreach (var id in new[] { "key.copy", "sys.desktop", "audio.mute" }) Doc.AddRecent(id);
            vm.CloseMenuCommand.Execute(null);
            OpenFreeSlotMenu(vm);
            Assert.Equal("Récemment utilisées", SearchOf(vm).Caption);
            Assert.Equal("audio.mute", SearchOf(vm).Items[0].Action.Id);
            Assert.Equal(3, SearchOf(vm).Items.Count);
            SearchOf(vm).Search = "muet";
            SearchOf(vm).AcceptCommand.Execute(null);                            // Entrée : la première action, menu fermé
            Assert.False(vm.MenuOpen);
            Assert.NotNull(Doc.Get(Root, 5));
        });
    }

    [Fact]
    public void TheTitleAndColorAreChangedInTheMenuEachInOneUndoableStep()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Trois");
            var head = TitleOf(vm);
            Assert.Equal(TileMenuTitleViewModel.ColorCount, head.Swatches.Count);
            head.Swatches[1].Command.Execute(null);
            Assert.True(vm.MenuOpen);                                            // on peut essayer plusieurs couleurs
            Assert.Equal(PropertiesViewModel.Palette[1], Doc.Get(Root, 2)!.Color);
            Assert.True(head.Swatches[1].IsSelected);
            head.Title = "Nouveau";
            Assert.Equal("Trois", Doc.Get(Root, 2)!.Label);                      // rien pendant la frappe
            vm.CloseMenuCommand.Execute(null);                                   // toucher à côté garde le titre
            Assert.Equal("Nouveau", Doc.Get(Root, 2)!.Label);
            Doc.Undo();
            Assert.Equal("Trois", Doc.Get(Root, 2)!.Label);
            Assert.Equal(PropertiesViewModel.Palette[1], Doc.Get(Root, 2)!.Color);
            Doc.Undo();
            Assert.False(Doc.CanUndo);

            OpenMenuOf(vm, "Trois");
            TitleOf(vm).Title = "Abandonné";
            TitleOf(vm).CancelCommand.Execute(null);                             // Échap
            Assert.False(vm.MenuOpen);
            Assert.False(Doc.CanUndo);

            OpenMenuOf(vm, "Trois");
            var late = TitleOf(vm);
            Doc.PutButton(Root, 2, Btn("Remplacé"), "test");                     // la touche a changé sous le menu : il n'écrit pas sur une autre
            late.Title = "Trop tard";
            vm.CloseMenuCommand.Execute(null);
            Assert.Equal("Remplacé", Doc.Get(Root, 2)!.Label);
        });
    }

    [Fact]
    public void RenamingThenPickingACommandKeepsBoth()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Deux");
            TitleOf(vm).Title = "Second";
            Pick(vm, "Dupliquer");
            Assert.Equal("Second", Doc.Get(Root, 1)!.Label);
            Assert.Equal("Second", Doc.Get(Root, 5)!.Label);
        });
    }

    [Fact]
    public void TheWindowTakesTheKeyboardOnlyWhenAMenuFieldIsTouchedAndGivesItBack()
    {
        _host.Reset(Config());
        var shell = new FakeDeckShell();
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(shell, new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Trois");
            Assert.Equal(0, shell.EditingChanges);                               // ouvrir le menu ne retire pas le clavier à l'application en cours
            Pick(vm, "Copier");
            Assert.Equal(0, shell.EditingChanges);

            OpenMenuOf(vm, "Trois");
            vm.BeginMenuTyping(); vm.BeginMenuTyping();
            Assert.True(shell.Editing);
            Assert.Equal(1, shell.EditingChanges);
            vm.CloseMenuCommand.Execute(null);
            Assert.False(shell.Editing);
            Assert.Equal(2, shell.EditingChanges);

            OpenMenuOf(vm, "Trois");
            vm.BeginMenuTyping();
            Pick(vm, "Modifier l'action");                                       // le mode édition garde le clavier
            Assert.True(shell.Editing);
            OpenMenuOf(vm, "Trois");
            vm.CloseMenuCommand.Execute(null);
            Assert.True(shell.Editing);
        });
    }

    [Fact]
    public void TheTileWhoseMenuIsOpenIsOutlined()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Trois");
            Assert.True(vm.IsMenuAnchored);
            Assert.Equal("Trois", ((DeckTileViewModel)vm.MenuTile!).Label);
            Assert.Equal("Trois", vm.Tiles.OfType<DeckTileViewModel>().Single(t => t.IsSelected).Label);
            vm.CloseMenuCommand.Execute(null);
            Assert.DoesNotContain(vm.Tiles.OfType<DeckTileViewModel>(), t => t.IsSelected);
            OpenFreeSlotMenu(vm);
            Assert.True(vm.Tiles.OfType<SpacerTileViewModel>().First().IsSelected);
            vm.OpenMenuCommand.Execute(null);                                    // menu général : au-dessus du dock
            Assert.False(vm.IsMenuAnchored);
        });
    }

    [Theory]
    [InlineData(100, 100, 210, 100)]     // à gauche de l'écran : menu à droite, aligné sur le haut
    [InlineData(800, 100, 450, 100)]     // à droite : menu à gauche
    [InlineData(100, 700, 210, 390)]     // tout en bas : remonté pour tenir
    [InlineData(100, 10, 210, 50)]       // tout en haut : jamais sur la barre du haut
    public void TheMenuSitsBesideItsTile(double x, double y, double left, double top)
    {
        var at = MenuPlacement.Near(new Rect(x, y, 100, 100), new Size(340, 400), new Rect(10, 50, 980, 740), 10);
        Assert.Equal(new Point(left, top), at);
    }

    [Fact]
    public void InANarrowWindowTheMenuStaysInside()
    {
        var area = new Rect(10, 48, 620, 362);
        for (double x = 0; x <= 540; x += 60)
            for (double y = 48; y <= 320; y += 60)
                Assert.True(area.Contains(new Rect(MenuPlacement.Near(new Rect(x, y, 90, 90), new Size(340, 362), area, 10), new Size(340, 362))), $"case en {x},{y}");
        Assert.Equal(area.Left, MenuPlacement.Near(new Rect(20, 60, 90, 90), new Size(800, 100), area, 10).X);   // plus large que la place : bord gauche
    }

    [Fact]
    public void PasteIsEnabledOnlyWithSomethingInTheClipboard()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            Assert.False(QuickEditTests.Entries(vm).Single(e => e.Text == "Coller").Command.CanExecute(null));
            vm.CloseMenuCommand.Execute(null);
            Doc.Copy(Root, 0);
            OpenFreeSlotMenu(vm);
            Pick(vm, "Coller");
            Assert.Equal("Un", Doc.Get(Root, 5)!.Label);
            Assert.Equal("Coller le bouton", Doc.UndoLabel);
        });
    }

    [Fact]
    public void AButtonMenuOffersEditRenameIconDuplicateCopyCutMoveReplaceAndDelete()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Trois");
            Assert.Equal("Trois", TitleOf(vm).Title);
            Assert.Empty(vm.MenuEntries.OfType<MenuHeaderViewModel>());           // le titre modifiable tient lieu d'en-tête
            Assert.Equal(new[] { "Copier", "Couper", "Dupliquer", "Supprimer", "Modifier l'action", "Changer l'icône", "Déplacer", "Remplacer par une autre action" }, Texts(vm));
            Assert.True(QuickEditTests.Entries(vm).First(e => e.Text == "Supprimer").IsDanger);
        });
    }

    // ---------- création : une écriture, un pas d'annulation ----------

    [Fact]
    public void ATemplateCreatesTheButtonInOneUndoableStepWithATouchableUndo()
    {
        var (vm, windows) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            QuickEditTests.Find(vm, "lecture", "Lecture / Pause");
            Assert.False(vm.MenuOpen);
            var created = Doc.Get(Root, 5)!;
            Assert.Equal("Lecture / Pause", created.Label);
            Assert.Equal(ActionTypes.Media, created.Actions.Single().Type);
            Assert.Equal("Ajouter « Lecture / Pause »", Doc.UndoLabel);
            Assert.Empty(windows.Opened);                                   // aucune fenêtre : rien à compléter
            Assert.True(vm.HasStatus);
            Assert.True(vm.HasStatusAction);
            Assert.Equal("Annuler", vm.StatusActionText);
            Assert.Contains("media.playpause", Doc.Config.Recents);

            vm.RunStatusActionCommand.Execute(null);                        // le bouton « Annuler » du bandeau
            Assert.Null(Doc.Get(Root, 5));
            Assert.False(Doc.CanUndo);
            Assert.False(vm.HasStatusAction);
        });
    }

    [Fact]
    public void ATemplateThatNeedsSettingsOpensTheDeckPropertiesPanelOnTheNewButton()
    {
        var (vm, windows) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            QuickEditTests.Find(vm, "raccourci clavier", "Raccourci clavier");
            Assert.Empty(windows.Opened);                                    // aucune fenêtre séparée
            Assert.True(vm.IsEdit);
            Assert.Equal((Root, 5), (vm.Editor!.Place, vm.Editor.SelectedIndex));
            Assert.Equal("Raccourci clavier", Doc.Get(Root, 5)!.Label);      // posé par le mode édition, à compléter dans le panneau de droite
            Assert.Equal("Ajouter « Raccourci clavier »", Doc.UndoLabel);

            vm.Editor.UndoCommand.Execute(null);                             // la case redevient vide
            Assert.Null(Doc.Get(Root, 5));
        });
    }

    [Fact]
    public void BrowsingTheCatalogByCategoryCreatesWithOneTouchEach()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            Pick(vm, "Toutes les actions");
            Assert.Equal("Toutes les actions", Header(vm));
            Assert.Contains("Retour", Texts(vm));
            Assert.Contains(ActionCatalog.Multimedia, Texts(vm));

            Pick(vm, ActionCatalog.Multimedia);
            Assert.Equal(ActionCatalog.Multimedia, Header(vm));
            Pick(vm, "Retour");                                              // revient aux catégories
            Assert.Equal("Toutes les actions", Header(vm));

            Pick(vm, ActionCatalog.Multimedia);
            Pick(vm, "Stop");
            Assert.Equal("Stop", Doc.Get(Root, 5)!.Label);
            Assert.False(vm.MenuOpen);
        });
    }

    [Fact]
    public void ClosingTheMenuForgetsTheOpenedCategory()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            Pick(vm, "Toutes les actions");
            vm.CloseMenuCommand.Execute(null);
            vm.OpenMenuCommand.Execute(null);                                // menu général
            Assert.Contains("Paramètres", Texts(vm));
            Assert.DoesNotContain("Retour", Texts(vm));
        });
    }

    [Fact]
    public void AnOccupiedSlotRefusesTheCreationAndWritesNothing()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);                                            // menu bâti quand la case 5 était libre
            Doc.AddButton(Root, 5, Btn("Arrivé entre-temps"));
            var undoSteps = Doc.UndoLabel;
            QuickEditTests.Find(vm, "suivant", "Suivant");
            Assert.Equal("Arrivé entre-temps", Doc.Get(Root, 5)!.Label);
            Assert.Equal(undoSteps, Doc.UndoLabel);
            Assert.True(vm.HasStatus);
            Assert.True(vm.StatusIsError);
            Assert.Equal("La case n'est pas vide", vm.Status);
        });
    }

    // ---------- duplication, copie, coupe, suppression ----------

    [Fact]
    public void DuplicateGoesToTheNextFreeSlotInOneUndoableStep()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Deux");
            Pick(vm, "Dupliquer");
            Assert.Equal("Deux", Doc.Get(Root, 5)!.Label);
            Assert.Equal("Dupliquer le bouton", Doc.UndoLabel);
            Assert.True(vm.HasStatusAction);
            vm.RunStatusActionCommand.Execute(null);
            Assert.Null(Doc.Get(Root, 5));
            Assert.Equal("Deux", Doc.Get(Root, 1)!.Label);                   // l'original reste
        });
    }

    [Fact]
    public void DuplicatingOnAFullPageContinuesOnTheNextSubPage()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Un"); Pick(vm, "Dupliquer");                     // remplit la 6e case : la grille 3×2 est pleine
            OpenMenuOf(vm, "Un"); Pick(vm, "Dupliquer");                     // 7e bouton : sous-page 2
            Assert.Equal("Un", Doc.Get(Root, 6)!.Label);
            Assert.True(vm.HasSubs);
            Assert.Equal("1 / 2", vm.SubText);
        });
    }

    [Fact]
    public void CopyThenPasteCutAndDeleteAreUndoable()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Cinq"); Pick(vm, "Copier");
            Assert.Equal("Cinq", Doc.Clipboard!.Label);
            Assert.False(Doc.CanUndo);                                       // copier ne modifie pas le document

            OpenMenuOf(vm, "Quatre"); Pick(vm, "Couper");
            Assert.Null(Doc.Get(Root, 3));
            Assert.True(Doc.Undo());
            Assert.Equal("Quatre", Doc.Get(Root, 3)!.Label);

            OpenMenuOf(vm, "Trois"); Pick(vm, "Supprimer");
            Assert.Null(Doc.Get(Root, 2));
            Assert.Equal("Supprimer le bouton", Doc.UndoLabel);
            vm.RunStatusActionCommand.Execute(null);
            Assert.Equal("Trois", Doc.Get(Root, 2)!.Label);
        });
    }

    [Fact]
    public void DeletingAFolderRemovesItsContentAndUndoBringsItBack()
    {
        var cfg = Config();
        var folder = DeckDocument.NewFolder("Outils");
        folder.Children!.Add(Btn("Marteau"));
        cfg.Profiles[0].Pages[0].Buttons[4] = folder;
        var (vm, _) = NewDeck(cfg);
        _host.Run(() =>
        {
            OpenMenuOf(vm, "Outils");
            Pick(vm, "Supprimer");
            Assert.Null(Doc.Get(Root, 4));
            Assert.True(Doc.Undo());
            Assert.Equal("Marteau", Doc.Get(Root, 4)!.Children![0].Label);
        });
    }

    // ---------- éditeur : le mode « Modifier le deck » garde son comportement ----------

    [Fact]
    public void ATapOnTheAddTileInEditModeOpensTheCreationMenu()
    {
        var (vm, _) = NewDeck();
        _host.Run(() =>
        {
            vm.OpenMenuCommand.Execute(null);
            Pick(vm, "Modifier le deck");
            var add = vm.Tiles.OfType<AddTileViewModel>().First();
            add.Click.Execute(null);                                                  // un toucher sélectionne la case : propriétés à droite
            Assert.False(vm.MenuOpen);
            Assert.Equal(5, vm.Editor!.SelectedIndex);
            add.Edit!.Execute(null);                                                  // un appui long ouvre le menu de création
            Assert.Equal("Case vide", Header(vm));
            Assert.Contains("Créer un dossier", Texts(vm));                           // en édition : menu à plat (le catalogue est à droite)
            Assert.DoesNotContain("Ajouter une action", Texts(vm));
        });
    }

    // ---------- annuler / rétablir, exécution, focus ----------

    [Fact]
    public void EveryKindOfCreationUndoesAndRedoesFromTheEditorButtonsAndShortcuts()
    {
        var (vm, _) = NewDeck();
        var editor = _host.Run(() => _host.Create<EditorViewModel>(new FakeShell()));
        _host.Run(() =>
        {
            OpenFreeSlotMenu(vm);
            QuickEditTests.Find(vm, "suivant", "Suivant");
            Assert.True(Doc.AddButton(Root, 6, ActionCatalog.Find("media.playpause")!.CreateButton(), "Ajouter « Lecture / pause »").Ok);   // seconde création
            Assert.NotNull(Doc.Get(Root, 5));
            Assert.NotNull(Doc.Get(Root, 6));

            Assert.True(editor.CanUndo);
            editor.UndoCommand.Execute(null);                                // le bouton « Annuler » de l'éditeur (Ctrl+Z)
            Assert.Null(Doc.Get(Root, 6));
            editor.UndoCommand.Execute(null);
            Assert.Null(Doc.Get(Root, 5));
            Assert.True(editor.CanRedo);
            editor.RedoCommand.Execute(null);                                // Ctrl+Y
            editor.RedoCommand.Execute(null);
            Assert.NotNull(Doc.Get(Root, 5));
            Assert.NotNull(Doc.Get(Root, 6));
            Assert.False(editor.CanRedo);
        });
    }

    [Fact]
    public async System.Threading.Tasks.Task ACreatedButtonRunsLikeAnyOtherOnTheSimulatedPlatform()
    {
        var (vm, _) = NewDeck();
        _host.Run(() => { OpenFreeSlotMenu(vm); Pick(vm, "Toutes les actions"); Pick(vm, ActionCatalog.Apps); Pick(vm, "Bloc-notes"); });
        var tile = _host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().First(t => t.Label == "Bloc-notes"));
        await _host.Run(() => vm.RunTileAsync(tile));                        // plateforme simulée : rien n'est lancé sur le bureau
        _host.Settle();
        _host.Run(() =>
        {
            Assert.Equal(TileRunState.Idle, tile.RunState);
            Assert.Contains("notepad.exe", vm.Status);
            Assert.False(vm.StatusIsError);
        });
    }

    [Fact]
    public void TheDeckStillNeverTakesTheFocus()
    {
        var t = typeof(MainWindow);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        Assert.Equal(0x08000000, (int)t.GetField("WS_EX_NOACTIVATE", flags)!.GetRawConstantValue()!);
        Assert.Equal(0x0021, (int)t.GetField("WM_MOUSEACTIVATE", flags)!.GetRawConstantValue()!);
        Assert.Equal(3, (int)t.GetField("MA_NOACTIVATE", flags)!.GetRawConstantValue()!);
        _host.Reset(Config());
        var win = _host.Run(() => new MainWindow(_host.Services));
        try { Assert.False(_host.Run(() => win.ShowActivated)); }
        finally { _host.Run(win.Close); }
    }

    // ---------- affichage : cibles tactiles et liaisons ----------

    [Fact]
    public void TheMenuSheetRendersWithTouchSizedRowsAndNoBindingError()
    {
        _host.Reset(Config());
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "deck-menu-case-vide", 1400, 800);
            var main = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Run(() => main.Tiles.OfType<SpacerTileViewModel>().First().Edit!.Execute(null));
            _host.Render(win, "deck-menu-case-vide", 1400, 800);
            _host.Run(() =>
            {
                var rows = WpfHost.Descendants<Button>((DependencyObject)win.Content)
                    .Where(b => b.DataContext is MenuEntryViewModel && b.ActualHeight > 0).ToList();   // IsVisible est faux hors écran
                Assert.NotEmpty(rows);
                Assert.All(rows, b => Assert.True(b.ActualHeight >= 36, $"« {((MenuEntryViewModel)b.DataContext).Text} » : {b.ActualHeight} px"));
                Assert.Contains(WpfHost.Descendants<TextBlock>((DependencyObject)win.Content), t => t.DataContext is TileMenuSearchViewModel);
            });
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("amoled")]
    [InlineData("tixia")]
    public void ShotOfTheMainMenuInEveryTheme(string theme)
    {
        _host.Reset(Config());
        _host.SetTheme(theme);
        _host.Run(() => _host.Document.UpdateSettings(c => c.ReduceMotion = true));   // état final, pas le fondu d'ouverture
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "deck-menu-" + theme, 1400, 800);
            _host.Run(() => ((MainViewModel)win.DataContext).OpenMenuCommand.Execute(null));
            _host.Render(win, "deck-menu-" + theme, 1400, 800);
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void TheUndoButtonOfTheStatusBarIsTouchSizedAndFindable()
    {
        _host.Reset(Config());
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "deck-annuler", 1400, 800);
            var main = (MainViewModel)_host.Run(() => win.DataContext);
            _host.Run(() =>
            {
                main.Tiles.OfType<SpacerTileViewModel>().First().Edit!.Execute(null);
                QuickEditTests.Find(main, "suivant", "Suivant");
            });
            _host.Render(win, "deck-annuler", 1400, 800);
            _host.Run(() =>
            {
                var undo = WpfHost.Descendants<Button>((DependencyObject)win.Content).Single(b => Equals(b.Content, "Annuler") && b.DataContext is MainViewModel);
                Assert.Equal(Visibility.Visible, undo.Visibility);
                Assert.True(undo.ActualHeight >= 48, $"{undo.ActualHeight} px");
                Assert.Equal("Annuler", System.Windows.Automation.AutomationProperties.GetName(undo));
            });
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }
}
