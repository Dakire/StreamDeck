using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>
/// Accueil du premier lancement (ADR 0054) : écran, thème, modèle de page, téléphone, une boîte du deck par étape. Tout passer ne modifie rien ;
/// la télécommande n'est jamais allumée d'ici.
/// </summary>
public partial class MainViewModel
{
    const string PhoneResult = "telephone";

    /// <summary>true tant que l'accueil du tout premier lancement n'a pas été proposé.</summary>
    bool _welcome;
    bool _welcomeOpen;

    /// <summary>
    /// Propose l'accueil si config.json vient d'être créé, une seule fois : quitter ou relancer ne le ramène pas. true s'il est ouvert (il pose alors lui-même la
    /// question de l'écran).
    /// </summary>
    /// <param name="displays">Écrans branchés, relus à chaque étape.</param>
    public bool OfferWelcome(Func<IReadOnlyList<DisplayInfo>> displays)
    {
        if (!_welcome) return false;
        _welcome = false;
        if (MenuOpen || IsEdit || Dialog != null) return false;
        if (displays().Count > 1) { _firstRun = false; _screenAsked = true; }
        FireAndForget.Run(RunWelcomeAsync(displays), Loc.T("Accueil"));
        return true;
    }

    /// <summary>Revoit l'accueil à la demande (paramètres) : rien n'est effacé, le modèle choisi devient une page de plus.</summary>
    public void ShowWelcome(Func<IReadOnlyList<DisplayInfo>> displays)
    {
        if (_welcomeOpen) return;
        MenuOpen = false;
        if (IsEdit) EndEdit();
        FireAndForget.Run(RunWelcomeAsync(displays), Loc.T("Accueil"));
    }

    async Task RunWelcomeAsync(Func<IReadOnlyList<DisplayInfo>> displays)
    {
        var steps = new List<Func<string, bool, DeckDialogViewModel>> { ThemeStep, PageStep, PhoneStep };
        if (displays().Count > 1) steps.Insert(0, (progress, _) => ScreenStep(progress, displays()));
        _pickedTemplate = null;
        _addedTemplate = _addedPage = null;
        _welcomeOpen = true;
        string? answer = null;
        try
        {
            for (int at = 0; at < steps.Count;)
            {
                var box = steps[at](Loc.F($"{at + 1} sur {steps.Count}"), at > 0);
                box.IsContinued = answer != null;
                answer = await ShowDialogAsync(box);
                if (answer is null or PhoneResult) break;   // quitté, ou parti vers les réglages du téléphone
                if (answer == DeckDialogViewModel.BackResult) { at--; continue; }
                AddPickedPage();
                at++;
            }
        }
        finally { _welcomeOpen = false; }
        if (_addedPage != null) SetStatus(Loc.F($"Page « {_addedPage} » ajoutée"), error: false, Loc.T("Annuler"), () => _doc.Undo());
        if (answer == PhoneResult) _windows.OpenSettings("phone");
    }

    DeckDialogViewModel ScreenStep(string progress, IReadOnlyList<DisplayInfo> screens)
    {
        var box = DeckDialogViewModel.Step(progress, Loc.T("Sur quel écran afficher le deck ?"), Loc.T("Le deck s'y place tout de suite."), Loc.T("Passer"), showBack: false, columns: screens.Count > 2 ? 2 : 1);
        box.IsPassing = true;
        var current = DisplayResolver.Resolve(screens, _doc.Config.Monitor, _doc.Config.MonitorDevice);
        box.Choices = screens.Select(s => new DialogChoiceViewModel(s.ToString(), ScreenIcon(s), s == current, c => { UseScreen(s); Chosen(box, c); })).ToList();
        return box;
    }

    DeckDialogViewModel ThemeStep(string progress, bool showBack)
    {
        var box = DeckDialogViewModel.Step(progress, Loc.T("Quel thème préfères-tu ?"), Loc.T("Il s'applique tout de suite."), Loc.T("Passer"), showBack, columns: 2);
        box.IsPassing = true;
        DialogChoiceViewModel Choice(string key, string text, SymbolRegular symbol) => new(text, symbol, _doc.Config.Theme == key, c =>
        {
            _doc.UpdateSettings(cfg => cfg.Theme = key, Loc.T("Thème"));
            Chosen(box, c);
        });
        box.Choices = new[]
        {
            Choice("light", Loc.T("Clair"), SymbolRegular.WeatherSunny24), Choice("dark", Loc.T("Sombre"), SymbolRegular.WeatherMoon24),
            Choice("amoled", "AMOLED", SymbolRegular.DarkTheme24), Choice("system", Loc.T("Suivre Windows"), SymbolRegular.Desktop24),
        };
        return box;
    }

    static void Chosen(DeckDialogViewModel box, DialogChoiceViewModel choice)
    {
        box.Select(choice);
        box.ConfirmText = Loc.T("Suivant");
        box.IsPassing = false;
    }

    ProfileTemplate? _pickedTemplate;     // modèle touché, ajouté seulement en quittant l'étape par « Ajouter la page »
    string? _addedTemplate, _addedPage;   // dernier modèle ajouté pendant cet accueil, et nom de sa page

    DeckDialogViewModel PageStep(string progress, bool _)
    {
        var box = DeckDialogViewModel.Step(progress, Loc.T("Une page prête à l'emploi ?"), Loc.T("Elle s'ajoute à celles du deck. Tout reste modifiable."), Loc.T("Passer"), showBack: true, columns: 2);
        box.IsPassing = true;
        _pickedTemplate = null;
        box.Choices = PageTemplates.All.Select(t => new DialogChoiceViewModel(t.Name, IconCatalog.TryResolve(t.Icon, out var icon) ? icon : SymbolRegular.Document24, t.Id == _addedTemplate, c =>
        {
            // Toucher de nouveau le même modèle y renonce : « Passer » redevient possible
            bool drop = c.IsSelected && t.Id != _addedTemplate;
            _pickedTemplate = drop || t.Id == _addedTemplate ? null : t;
            box.Select(drop ? null : c);
            box.Detail = drop ? "" : t.Description;
            box.ConfirmText = drop ? Loc.T("Passer") : _pickedTemplate == null ? Loc.T("Suivant") : Loc.T("Ajouter la page");
            box.IsPassing = drop;
        })).ToList();
        return box;
    }

    /// <summary>Ajoute la page du modèle retenu (une seule annulation) et l'affiche derrière la boîte.</summary>
    void AddPickedPage()
    {
        if (_pickedTemplate is not { } template) return;
        _pickedTemplate = null;
        var added = _doc.AddPage(CurrentProfile.Name, PageTemplates.Build(template));
        if (!added.Ok) { SetStatus(added.Message); return; }
        _addedTemplate = template.Id;
        _addedPage = CurrentProfile.Pages[added.Index].Name;
        GoTo(added.Index);
    }

    DeckDialogViewModel PhoneStep(string progress, bool _)
    {
        var box = DeckDialogViewModel.Step(progress, Loc.T("Et depuis ton téléphone ?"),
            Loc.T("Ton téléphone peut appuyer sur les touches du deck, sur le même Wi-Fi. C'est éteint tant que tu ne l'actives pas."), Loc.T("Terminer"), showBack: true, columns: 1);
        box.Choices = new[] { new DialogChoiceViewModel(Loc.T("Ouvrir Paramètres › Téléphone"), SymbolRegular.Phone24, false, _ => box.Finish(PhoneResult)) };
        return box;
    }
}
