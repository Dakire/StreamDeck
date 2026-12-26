using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Quand l'accueil est proposé (ADR 0054) : seulement si le dossier de configuration n'avait jamais servi.</summary>
[Collection("config")]
public class WelcomeStartupTests
{
    [Fact]
    public void ANewFolderIsWelcomedOnceEvenIfTheApplicationIsClosedHalfway()
    {
        using var dir = new TempConfigDir();
        var first = StartupLoader.Load();
        Assert.True(first.FirstRun && first.Welcome);
        // Fermé au milieu, sans rien enregistrer de plus ni avoir fait de sauvegarde
        var second = StartupLoader.Load();
        Assert.False(second.FirstRun || second.Welcome);
        Assert.Equal(ConfigStore.Serialize(first.Config), ConfigStore.Serialize(second.Config));
    }

    [Fact]
    public void AnExistingConfigIsNeverWelcomed()
    {
        using var dir = new TempConfigDir();
        ConfigStore.Save(ConfigStore.DefaultConfig());
        Assert.False(StartupLoader.Load().Welcome);
    }

    [Fact]
    public void AMigratedConfigIsNeverWelcomed()
    {
        using var dir = new TempConfigDir();
        File.WriteAllText(ConfigStore.FilePath, Samples.LegacyJson);
        Assert.False(StartupLoader.Load().Welcome);
        File.Delete(ConfigStore.FilePath);                       // seule la copie de l'ancien fichier reste
        Assert.False(StartupLoader.Load().Welcome);
    }

    [Fact]
    public void AnUnreadableConfigIsNeverWelcomed()
    {
        using var dir = new TempConfigDir();
        File.WriteAllText(ConfigStore.FilePath, "{ pas du JSON");
        Assert.False(StartupLoader.Load().Welcome);
        File.Delete(ConfigStore.FilePath);                       // seule la copie du fichier abîmé reste
        Assert.False(StartupLoader.Load().Welcome);
    }

    [Fact]
    public void AFolderWithBackupsIsNotAFirstLaunchButStillAsksForTheScreen()
    {
        using var dir = new TempConfigDir();
        ConfigStore.CreateBackup(ConfigStore.DefaultConfig());
        var result = StartupLoader.Load();
        Assert.False(result.Welcome);
        Assert.True(result.FirstRun);                            // comme avant : la question de l'écran seule
        ConfigStore.Save(ConfigStore.LoadBackup(ConfigStore.ListBackups()[0].Path));   // restauration
        Assert.False(StartupLoader.Load().Welcome);
    }
}

/// <summary>Étapes de l'accueil dans le deck.</summary>
[Collection("ui")]
public class WelcomeTests
{
    readonly WpfHost _host;
    public WelcomeTests(WpfHost host) => _host = host;

    static readonly List<DisplayInfo> Two = new[] { FakeDisplays.Screen(@"\\.\DISPLAY1", 0, 2560, 1440, primary: true), FakeDisplays.Screen(@"\\.\DISPLAY2", 2560, 1920, 1080) }
        .Select((d, i) => d with { Index = i }).ToList();
    static readonly List<DisplayInfo> One = Two.Take(1).ToList();

    readonly FakeAppWindows _windows = new();
    readonly FakeDeckShell _shell = new();
    DeckDocument Doc => _host.Document;

    MainViewModel Deck(DeckConfig? cfg = null, bool welcome = true)
    {
        _host.Reset(cfg);
        return _host.Run(() =>
        {
            var vm = _host.Create<MainViewModel>(_shell, _windows, new StartupResult(Doc.Config, null, FirstRun: welcome, Welcome: welcome));
            vm.Resize(1600, 900);
            return vm;
        });
    }

    MainViewModel Welcomed(List<DisplayInfo> displays)
    {
        var vm = Deck();
        Assert.True(_host.Run(() => vm.OfferWelcome(() => displays)));
        return vm;
    }

    void Next(MainViewModel vm) { _host.Run(() => vm.Dialog!.ConfirmCommand.Execute(null)); _host.Settle(); }
    void Back(MainViewModel vm) { _host.Run(() => vm.Dialog!.BackCommand.Execute(null)); _host.Settle(); }
    void Quit(MainViewModel vm) { _host.Run(() => vm.Dialog!.CancelCommand.Execute(null)); _host.Settle(); }
    void Choose(MainViewModel vm, string text) { _host.Run(() => vm.Dialog!.Choices.Single(c => c.Text == text).Command.Execute(null)); _host.Settle(); }

    [Fact]
    public void SkippingEveryStepLeavesTheDefaultConfiguration()
    {
        var vm = Welcomed(Two);
        var before = ConfigStore.Serialize(Doc.Config);
        foreach (var (progress, back, button) in new[] { ("1 sur 4", false, "Passer"), ("2 sur 4", true, "Passer"), ("3 sur 4", true, "Passer"), ("4 sur 4", true, "Terminer") })
        {
            Assert.Equal((progress, back, button), (vm.Dialog!.Progress, vm.Dialog.ShowBack, vm.Dialog.ConfirmText));
            Next(vm);
        }
        Assert.False(vm.HasDialog);
        Assert.Equal(before, ConfigStore.Serialize(Doc.Config));
        Assert.False(Doc.CanUndo);
        Assert.False(vm.HasStatus);
        Assert.Empty(_windows.Settings);
        Assert.Equal(0, _shell.EditingChanges);                  // la fenêtre reste sans focus d'un bout à l'autre
        Assert.False(_host.Run(() => vm.OfferWelcome(() => Two)));
        Assert.False(_host.Run(() => vm.OfferScreenChoice(Two)));   // la question de l'écran a déjà été posée
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void EachStepCanBeLeftAtOnce(int step)
    {
        var vm = Welcomed(Two);
        var before = ConfigStore.Serialize(Doc.Config);
        for (int i = 0; i < step; i++) Next(vm);
        if (step == 2) Choose(vm, "Bureautique");                // choisi mais pas ajouté : quitter n'ajoute rien
        Quit(vm);
        Assert.False(vm.HasDialog);
        Assert.Equal(before, ConfigStore.Serialize(Doc.Config));
        Assert.False(_host.Run(() => vm.OfferWelcome(() => Two)));
    }

    [Fact]
    public void ASingleScreenSkipsTheScreenStepAndASecondOneStillAsks()
    {
        var vm = Welcomed(One);
        Assert.Equal(("1 sur 3", "Quel thème préfères-tu ?", false), (vm.Dialog!.Progress, vm.Dialog.Title, vm.Dialog.ShowBack));
        Assert.False(_host.Run(() => vm.OfferScreenChoice(Two)));   // écran branché pendant l'accueil : pas de menu par-dessus
        Quit(vm);
        Assert.True(_host.Run(() => vm.OfferScreenChoice(Two)));    // comme avant l'accueil
    }

    [Fact]
    public void TheScreenAndTheThemeApplyRightAwayAndBackKeepsThem()
    {
        var vm = Welcomed(Two);
        Assert.True(vm.Dialog!.Choices[1].IsSelected);              // automatique : l'écran secondaire
        Choose(vm, Two[0].ToString());
        Assert.Equal((0, Two[0].Device), (Doc.Config.Monitor, Doc.Config.MonitorDevice));
        Assert.Equal(1, _shell.Placements);
        Assert.Equal("Suivant", vm.Dialog!.ConfirmText);
        Next(vm);
        Assert.Equal("Sombre", vm.Dialog!.Choices.Single(c => c.IsSelected).Text);
        foreach (var (text, key) in new[] { ("Clair", "light"), ("AMOLED", "amoled"), ("Suivre Windows", "system") })
        {
            Choose(vm, text);
            Assert.Equal(key, Doc.Config.Theme);
            Assert.Equal(text, vm.Dialog!.Choices.Single(c => c.IsSelected).Text);
        }
        Next(vm);
        Back(vm);
        Assert.Equal("Suivre Windows", vm.Dialog!.Choices.Single(c => c.IsSelected).Text);
        Assert.Equal("Passer", vm.Dialog.ConfirmText);
        Back(vm);
        Assert.Equal(Two[0].ToString(), vm.Dialog!.Choices.Single(c => c.IsSelected).Text);
        Quit(vm);
        Assert.Equal("system", Doc.Config.Theme);
    }

    [Fact]
    public void ThePageIsAddedOnceShownAndCanBeUndone()
    {
        var vm = Welcomed(One);
        var before = ConfigStore.Serialize(Doc.Config);
        Next(vm);
        Choose(vm, "Multimédia");
        Assert.Equal(before, ConfigStore.Serialize(Doc.Config));    // rien avant « Ajouter la page »
        Assert.Equal("Ajouter la page", vm.Dialog!.ConfirmText);
        Assert.NotEmpty(vm.Dialog.Detail);
        Choose(vm, "Multimédia");                                   // touché de nouveau : renoncé
        Assert.Equal(("Passer", ""), (vm.Dialog!.ConfirmText, vm.Dialog.Detail));
        Choose(vm, "Bureautique");
        Next(vm);
        Assert.Equal(new[] { "Média", "Outils", "Bureautique" }, Doc.Config.Profiles[0].Pages.Select(p => p.Name));
        Assert.Equal("Copier", ((DeckTileViewModel)vm.Tiles[0]).Label);
        Back(vm);
        Assert.Equal("Bureautique", vm.Dialog!.Choices.Single(c => c.IsSelected).Text);
        Choose(vm, "Bureautique");                                  // déjà ajoutée : pas de seconde page
        Assert.Equal("Suivant", vm.Dialog!.ConfirmText);
        Next(vm);
        Next(vm);
        Assert.Equal(3, Doc.Config.Profiles[0].Pages.Count);
        Assert.Contains("Bureautique", vm.Status);
        _host.Run(() => vm.RunStatusActionCommand.Execute(null));   // « Annuler »
        Assert.Equal(before, ConfigStore.Serialize(Doc.Config));
    }

    [Fact]
    public void ThePhoneStepOpensTheSettingsAndNeverTurnsTheRemoteOn()
    {
        var vm = Welcomed(One);
        Next(vm);
        Next(vm);
        Choose(vm, "Ouvrir Paramètres › Téléphone");
        Assert.False(vm.HasDialog);
        Assert.Equal(new[] { "phone" }, _windows.Settings);
        Assert.False(Doc.Config.RemoteEnabled);
    }

    [Fact]
    public void WithoutANewConfigTheMissingScreenQuestionIsUnchanged()
    {
        var cfg = ConfigStore.DefaultConfig();
        (cfg.Monitor, cfg.MonitorDevice) = (1, @"\\.\DISPLAY7");
        var vm = Deck(cfg, welcome: false);
        _host.Run(() =>
        {
            Assert.False(vm.OfferWelcome(() => Two));
            Assert.True(vm.OfferScreenChoice(Two));
            Assert.True(vm.MenuOpen);
            Assert.False(vm.HasDialog);
        });
    }

    [Fact]
    public void ReviewingTheWelcomeDeletesNothingAndAddsAPageWithItsOwnName()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Pages.Add(new DeckPage { Name = "Bureautique", Buttons = { Samples.Btn("À moi") } });
        var vm = Deck(cfg, welcome: false);
        var before = ConfigStore.Serialize(Doc.Config);
        _host.Run(() => { vm.IsEdit = true; vm.ShowWelcome(() => One); vm.ShowWelcome(() => One); });   // demandé deux fois : un seul
        Assert.False(vm.IsEdit);
        Next(vm);
        Choose(vm, "Bureautique");
        Next(vm);
        Quit(vm);
        var pages = Doc.Config.Profiles[0].Pages;
        Assert.Equal(4, pages.Count);
        Assert.Equal("À moi", pages[2].Buttons[0].Label);
        Assert.Equal("Bureautique (2)", pages[3].Name);
        _host.Run(() => Doc.Undo());
        Assert.Equal(before, ConfigStore.Serialize(Doc.Config));
    }

    [Fact]
    public void TheSettingsButtonAsksForTheWelcome()
    {
        _host.Reset();
        var win = _host.Run(() => { var w = new SettingsWindow(new Overridden(_host.Services, _windows)); w.ShowSection("about"); return w; });
        try
        {
            _host.Render(win, "accueil-parametres", 1000, 700);
            _host.Run(() => ((SettingsViewModel)win.DataContext).ReviewWelcomeCommand.Execute(null));
            Assert.Equal(1, _windows.Welcomes);
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void EveryPageTemplateWorksWithoutAnyIntegrationExceptStreaming()
    {
        _ = _host.Services;
        var cfg = ConfigStore.DefaultConfig();
        Assert.Equal(new[] { "office", "media", "streaming", PageTemplates.Blank }, PageTemplates.All.Select(t => t.Id));
        foreach (var template in PageTemplates.All)
        {
            var page = PageTemplates.Build(template);
            Assert.Equal((template.Name, template.Slots.Count), (page.Name, page.Buttons.Count));
            foreach (var button in page.Buttons)
            {
                Assert.False(button.Blank, template.Id);
                Assert.DoesNotContain(ActionValidator.Validate(button, cfg, cfg.Profiles[0]), i => i.Severity == Severity.Error);
                Assert.All(button.Actions, a => Assert.True(ActionTypes.All.Contains(a.Type) || (template.Id == "streaming" && a.Type == "obs"), $"{template.Id} : {a.Type}"));
                Assert.DoesNotContain(button.Actions, a => a.Type == ActionTypes.Script);
            }
        }
    }

    [Fact]
    public void TheStartPageHasATimerInsteadOfAScript()
    {
        var buttons = ConfigStore.DefaultConfig().Profiles[0].Pages.SelectMany(p => p.Buttons).ToList();
        Assert.DoesNotContain(buttons, b => b.Actions.Any(a => a.Type == ActionTypes.Script));
        var timer = Assert.Single(buttons, b => b.Actions.Any(a => a.Type == ActionTypes.Timer));
        Assert.Equal(("Minuteur 5 min", "300"), (timer.Label, timer.Actions[0].Value));
    }

    /// <summary>Services du harnais, avec quelques remplacements.</summary>
    sealed class Overridden(IServiceProvider inner, params object[] own) : IServiceProvider
    {
        public object? GetService(Type type) => own.FirstOrDefault(type.IsInstanceOfType) ?? inner.GetService(type);
    }

    /// <summary>Le premier rendu (où App confirme la mise à jour) passe d'abord ; l'accueil vient au premier moment calme.</summary>
    [Fact]
    public void TheWelcomeWaitsForTheEndOfTheFirstRender()
    {
        _host.Reset();
        var win = _host.Run(() => new MainWindow(new Overridden(_host.Services, new StartupResult(Doc.Config, null, true, true), _windows)));
        try
        {
            _host.Run(() =>
            {
                bool confirmed = false;
                win.ContentRendered += (_, _) => confirmed = !win.Deck.HasDialog;   // abonné après la fenêtre, comme App
                typeof(Window).GetMethod("OnContentRendered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(win, new object[] { EventArgs.Empty });
                Assert.True(confirmed);
            });
            _host.Settle();
            Assert.True(win.Deck.Dialog?.IsStep);
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void FourScreensStillFitInTheSmallestWindow()
    {
        _host.Reset();
        _host.Run(() => Doc.UpdateSettings(c => c.ReduceMotion = true));
        var four = Two.Concat(Two).Select((d, i) => d with { Index = i, Device = $@"\\.\DISPLAY{i + 1}" }).ToList();
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "accueil", 640, 420);
            _host.Run(() => win.Deck.ShowWelcome(() => four));
            _host.Settle();
            _host.Render(win, "accueil-quatre-ecrans", 640, 420);
            _host.Run(() =>
            {
                var root = (FrameworkElement)win.Content;
                var skip = WpfHost.Descendants<ButtonBase>(root).Single(b => b.Name == "DialogOk");
                Assert.True(skip.TransformToAncestor(root).TransformBounds(new Rect(skip.RenderSize)).Bottom <= 420);
            });
        }
        finally { _host.Run(win.Close); }
    }

    /// <summary>Chaque étape tient dans la plus petite fenêtre, en grandes cibles, atteignable au clavier, sans erreur de liaison.</summary>
    [Theory]
    [InlineData(1280, 800, "light")] [InlineData(1280, 800, "dark")] [InlineData(640, 420, "dark")] [InlineData(640, 420, "light")] [InlineData(720, 1280, "amoled")]
    public void EveryStepFitsWithTouchTargetsAndKeyboard(int width, int height, string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        _host.Run(() => Doc.UpdateSettings(c => c.ReduceMotion = true));   // captures de l'état final, pas du fondu d'ouverture
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "accueil", width, height);
            _host.Run(() => win.Deck.ShowWelcome(() => Two));
            for (int step = 1; step <= 4; step++)
            {
                if (step == 3) Choose(win.Deck, Loc.T("Streaming OBS"));
                _host.Settle();
                _host.Render(win, $"accueil-{Loc.Current}-{theme}-{width}x{height}-{step}", width, height);
                _host.Run(() =>
                {
                    var root = (FrameworkElement)win.Content;
                    var card = WpfHost.Descendants<FrameworkElement>(root).Single(e => e.Name == "DialogCard");
                    var buttons = WpfHost.Descendants<ButtonBase>(card).Where(b => b.TemplatedParent is null or ContentPresenter && b.ActualHeight > 0 && b.Visibility == Visibility.Visible).ToList();
                    Assert.True(buttons.Count >= 3, $"étape {step} : {buttons.Count} boutons");
                    foreach (var b in buttons)
                    {
                        var at = b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize));
                        Assert.True(b.ActualHeight >= 48 && b.ActualWidth >= 48, $"étape {step} : {b.ActualWidth} × {b.ActualHeight}");
                        Assert.True(at.Top >= 0 && at.Left >= 0 && at.Bottom <= height && at.Right <= width, $"étape {step} hors de la fenêtre : {at}");
                        Assert.True(b.Focusable && KeyboardNavigation.GetIsTabStop(b), $"étape {step} : inatteignable au clavier");
                    }
                    var texts = WpfHost.Descendants<TextBlock>(card).Where(t => t.ActualHeight > 0);
                    Assert.All(texts, t => Assert.True(t.TransformToAncestor(root).TransformBounds(new Rect(t.RenderSize)) is var r && r.Top >= 0 && r.Bottom <= height, $"étape {step} : « {t.Text} » coupé"));
                });
                if (step < 4) Next(win.Deck);
            }
            Quit(win.Deck);
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
        }
        finally { _host.Run(win.Close); }
    }
}
