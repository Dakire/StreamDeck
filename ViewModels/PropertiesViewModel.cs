using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Actions;
using StreamDak.Integrations;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>Contenu du panneau de propriétés selon la sélection.</summary>
public enum PropertiesMode
{
    /// <summary>Aucune case sélectionnée.</summary>
    None,
    /// <summary>Case vide : propositions pour la remplir.</summary>
    Empty,
    /// <summary>Bouton : apparence et étapes.</summary>
    Button,
    /// <summary>Dossier : apparence seulement.</summary>
    Folder,
}

/// <summary>
/// Panneau de propriétés du bouton sélectionné. Les champs de saisie (titre, icône, couleurs, valeurs des étapes) forment un
/// brouillon : l'aperçu se met à jour à chaque frappe sur une copie du bouton, et le document (historique, sauvegarde, deck,
/// grille de l'éditeur) n'est modifié qu'à la validation (<see cref="Flush"/> : Entrée, perte du focus, autre case, fermeture).
/// Les choix par pastille ou bascule s'appliquent tout de suite. Chaque application est annulable.
/// </summary>
public sealed partial class PropertiesViewModel : ObservableObject, IStepOwner
{
    /// <summary>Couleurs proposées pour les boutons (texte blanc lisible sur chacune, testé).</summary>
    public static readonly string[] Palette =
        { "#2563EB", "#047857", "#BE123C", "#7C3AED", "#B45309", "#334155", "#0E7490", "#C2410C", "#BE185D", "#4F46E5", "#4D7C0F", "#7C4A2D" };
    /// <summary>Noms des couleurs de <see cref="Palette"/> (info-bulle, lecteur d'écran, menu « Couleur »).</summary>
    public static readonly string[] PaletteNames =
        { Loc.T("Bleu"), Loc.T("Vert"), Loc.T("Rouge"), Loc.T("Violet"), Loc.T("Ambre"), Loc.T("Ardoise"), Loc.T("Cyan"), Loc.T("Orange"), Loc.T("Rose"), Loc.T("Indigo"), Loc.T("Olive"), Loc.T("Brun") };
    static readonly string[] TextPalette = { "#FFFFFF", "#000000", "#FFD166", "#9FB1FF", "#7CF2C1", "#FF8A97" };

    const string DefaultColor = "#334155";

    readonly DeckDocument _doc;
    readonly IWindowService _windows;
    readonly IntegrationManager _integrations;
    readonly EditorViewModel _editor;
    readonly IEditorShell _shell;
    Place? _place;
    int _index = -1;
    bool _loading;
    int _expandedStep = -1;               // étape dépliée, gardée quand la même case est rechargée ; -1 : à choisir
    List<SymbolRegular>? _allSymbols;

    // brouillon : saisies pas encore écrites dans le document (clé = champ, la dernière frappe remplace la précédente)
    readonly Dictionary<string, (string Label, Action<DeckButton> Edit)> _draft = new();
    DeckButton? _target;                  // bouton du document auquel le brouillon s'applique
    Place? _shownPlace;                   // case affichée : la recharger garde l'étape dépliée
    int _shownIndex = -1;
    bool _settingsOpen;                   // réglages de l'étape courante ouverts, gardés de même

    /// <summary>true pendant l'écriture d'une modification dans le document : l'éditeur ne recharge pas les propriétés en retour.</summary>
    public bool IsApplying { get; private set; }
    /// <summary>Raison du refus du raccourci global d'un bouton (doublon, déjà pris par une autre application), donnée par le deck ; null s'il est actif.</summary>
    public Func<DeckButton, string?>? HotkeyProblem { get; set; }
    /// <summary>true si des saisies attendent d'être validées.</summary>
    public bool HasDraft => _draft.Count > 0;

    /// <summary>Onglet affiché ; gardé d'une touche à l'autre (pour changer la couleur de plusieurs touches à la suite).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsActionTab), nameof(IsAppearanceTab), nameof(IsOptionsTab))] PropertiesTab _tab;
    /// <summary>true pour l'onglet « Action ».</summary>
    public bool IsActionTab => Tab == PropertiesTab.Action;
    /// <summary>true pour l'onglet « Apparence ».</summary>
    public bool IsAppearanceTab => Tab == PropertiesTab.Appearance;
    /// <summary>true pour l'onglet « Options ».</summary>
    public bool IsOptionsTab => Tab == PropertiesTab.Options;
    [RelayCommand] void ShowTab(PropertiesTab tab) => Tab = tab;

    /// <summary>true pendant un essai lancé par « Tester » : le bouton devient « Arrêter ».</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestLabel))] bool _isTesting;
    /// <summary>Libellé du bouton d'essai.</summary>
    public string TestLabel => IsTesting ? Loc.T("Arrêter") : Loc.T("Tester");
    /// <summary>Exécute le bouton sans quitter l'édition, ou arrête l'essai en cours ; donné par le deck.</summary>
    public Action<DeckButton>? Tester { get; set; }

    [RelayCommand]
    void Test()
    {
        Flush();   // l'essai porte sur ce qui est affiché
        if (_target is { IsFolder: false, Widget: null } button) Tester?.Invoke(button);
    }

    /// <summary>true : toutes les icônes, la recherche et la saisie libre ; sinon une courte sélection.</summary>
    [ObservableProperty] bool _showAllIcons;
    partial void OnShowAllIconsChanged(bool value) { if (!value) IconSearch = ""; RebuildIcons(); }
    [RelayCommand] void ToggleAllIcons() => ShowAllIcons = !ShowAllIcons;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNone), nameof(IsEmpty), nameof(IsButton), nameof(IsFolder), nameof(IsEditable))] PropertiesMode _mode;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _showTitle = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GlobalHotkeyText))] string _globalHotkey = "";

    // ---------- bascule à deux états (clé States, ADR 0042) ----------
    /// <summary>true : le bouton a un état B (aspect, et éventuellement valeur d'intégration suivie).</summary>
    [ObservableProperty] bool _isToggle;
    /// <summary>Titre de l'état B.</summary>
    [ObservableProperty] string _altTitle = "";
    /// <summary>Icône de l'état B (vide : celle du bouton).</summary>
    [ObservableProperty] string _altIcon = "";
    /// <summary>Couleur de l'état B (vide : celle du bouton).</summary>
    [ObservableProperty] string _altColor = "";
    /// <summary>Valeur d'intégration suivie (« discord.mute ») ; vide : chaque appui bascule.</summary>
    [ObservableProperty] string _toggleSource = "";
    /// <summary>Valeur qui donne l'état B (vide : true, 1 ou on).</summary>
    [ObservableProperty] string _toggleOnValue = "";
    [ObservableProperty] string _globalHotkeyError = "";
    [ObservableProperty] string? _titlePosition;
    [ObservableProperty] string _icon = "";
    [ObservableProperty] string _iconSearch = "";
    [ObservableProperty] string _color = DefaultColor;
    [ObservableProperty] string _textColor = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImage), nameof(CanCropImage))] string? _imageName;
    [ObservableProperty] string _imageFit = "cover";
    [ObservableProperty] string _colorError = "";
    [ObservableProperty] string _textColorError = "";
    [ObservableProperty] TileFaceData _preview = TileFaceData.Empty;
    [ObservableProperty] string _headerText = "";
    [ObservableProperty] string _subtitle = "";
    [ObservableProperty] string _folderInfo = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasButtonIssues))] int _buttonIssueCount;
    [ObservableProperty] bool _canPaste;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSteps), nameof(StepsCaption))] int _stepCount;

    /// <summary>Raccourci global lisible (« Ctrl + Alt + F1 »), affiché tant que le champ n'est pas en saisie ; vide s'il n'est pas valide.</summary>
    public string GlobalHotkeyText => HotkeyConflicts.DisplayIfValid(GlobalHotkey);
    /// <summary>true si aucune case n'est sélectionnée.</summary>
    public bool IsNone => Mode == PropertiesMode.None;
    /// <summary>true pour une case vide.</summary>
    public bool IsEmpty => Mode == PropertiesMode.Empty;
    /// <summary>true pour un bouton.</summary>
    public bool IsButton => Mode == PropertiesMode.Button;
    /// <summary>true pour un dossier.</summary>
    public bool IsFolder => Mode == PropertiesMode.Folder;
    /// <summary>true si l'apparence est modifiable (bouton ou dossier).</summary>
    public bool IsEditable => Mode is PropertiesMode.Button or PropertiesMode.Folder;
    /// <summary>true si le bouton a une image importée.</summary>
    public bool HasImage => !string.IsNullOrEmpty(ImageName);
    /// <summary>true si l'image du bouton n'est pas carrée : « Recadrer au carré » est proposé (AUDIT-3 2.3).</summary>
    public bool CanCropImage => HasImage && IconStore.IsNotSquare(ImageName);
    /// <summary>true si le bouton a des problèmes de configuration.</summary>
    public bool HasButtonIssues => ButtonIssueCount > 0;
    /// <summary>true si le bouton a au moins une étape.</summary>
    public bool HasSteps => StepCount > 0;
    /// <summary>Titre de la section des étapes (« Quand tu appuies » ou « 3 étapes, dans l'ordre »).</summary>
    public string StepsCaption => StepCount > 1 ? Loc.F($"{StepCount} étapes, dans l'ordre") : Loc.T("Quand tu appuies");

    /// <summary>Étapes éditables du bouton.</summary>
    public ObservableCollection<ActionStepViewModel> Steps { get; } = new();
    /// <summary>Problèmes du bouton lui-même (image manquante, aucune action).</summary>
    public ObservableCollection<IssueViewModel> ButtonIssues { get; } = new();
    /// <summary>Positions du titre proposées.</summary>
    public ObservableCollection<ChoiceViewModel> PositionChoices { get; } = new();
    /// <summary>Ajustements d'image proposés (remplir, contenir).</summary>
    public ObservableCollection<ChoiceViewModel> FitChoices { get; } = new();
    /// <summary>Nuancier de la couleur du bouton.</summary>
    public ObservableCollection<SwatchViewModel> Swatches { get; } = new();
    /// <summary>Nuancier de la couleur du texte.</summary>
    public ObservableCollection<SwatchViewModel> TextSwatches { get; } = new();
    /// <summary>Icônes Fluent proposées.</summary>
    public ObservableCollection<IconPickViewModel> IconChoices { get; } = new();
    /// <summary>Emoji proposés (filtrés par la recherche d'icônes, mots-clés français).</summary>
    public ObservableCollection<EmojiPickViewModel> EmojiChoices { get; } = new();

    /// <summary>Panneau de propriétés de l'éditeur.</summary>
    public PropertiesViewModel(DeckDocument doc, EditorViewModel editor, IEditorShell shell, IWindowService windows, IntegrationManager integrations, IAudioDevices? audio = null)
    {
        _doc = doc; _editor = editor; _shell = shell; _windows = windows; _integrations = integrations;
        foreach (var (key, label) in new (string?, string)[] { (null, Loc.T("Sous l'icône")), ("top", Loc.T("En haut")), ("middle", Loc.T("Au centre")), ("bottom", Loc.T("En bas")) })
        {
            var k = key;
            PositionChoices.Add(new ChoiceViewModel(label, () => SetPosition(k)));
        }
        FitChoices.Add(new ChoiceViewModel(Loc.T("Remplir"), () => ImageFit = "cover"));
        FitChoices.Add(new ChoiceViewModel(Loc.T("Image entière"), () => ImageFit = "contain"));
        for (int i = 0; i < Palette.Length; i++) Swatches.Add(new SwatchViewModel(Palette[i], v => { Color = v; Flush(); }, PaletteNames[i]));
        foreach (var c in TextPalette) TextSwatches.Add(new SwatchViewModel(c, v => { TextColor = v; Flush(); }));
        InitWidgetChoices();
        InitLevelChoices(audio);
        RebuildIcons();
    }

    // ---------- chargement ----------

    /// <summary>Désigne le bouton à éditer (ou une case vide, ou rien) et recharge les champs.</summary>
    public void Show(Place? place, int index)
    {
        Flush();   // saisies de la case précédente : validées avant de changer de case
        _place = place; _index = index;
        if (place != null && index >= 0 && !(_shownIndex == index && place.Equals(_shownPlace)))
        {
            _expandedStep = -1;
            _settingsOpen = false;
            (_shownPlace, _shownIndex) = (place, index);
        }
        else if (_expandedStep >= 0 && Steps.ElementAtOrDefault(_expandedStep) is { } open) _settingsOpen = open.IsSettingsOpen;
        Reload();
    }

    /// <summary>La prochaine sélection est une nouvelle visite de la case : ses étapes se présentent repliées.</summary>
    public void BeginSession() => _shownIndex = -1;

    /// <summary>Recharge les propriétés depuis le document (modification externe, annuler).</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            var b = _place != null && _index >= 0 ? _doc.Get(_place, _index) : null;
            _target = b;
            _draft.Clear();
            Mode = _place == null || _index < 0 ? PropertiesMode.None
                : b == null ? PropertiesMode.Empty
                : b.IsFolder ? PropertiesMode.Folder : PropertiesMode.Button;
            CanPaste = _doc.HasClipboard;
            Steps.Clear();
            LoadWidget(b);
            if (b == null) { Preview = TileFaceData.Empty; ButtonIssues.Clear(); ButtonIssueCount = 0; StepCount = 0; return; }

            Title = b.Label; ShowTitle = !b.HideTitle; TitlePosition = b.TitlePosition;
            GlobalHotkey = b.GlobalHotkey ?? ""; GlobalHotkeyError = "";
            Icon = b.Icon; Color = b.Color; TextColor = b.TextColor ?? "";
            IsToggle = b.States != null;
            AltTitle = b.States?.Alternate.Label ?? ""; AltIcon = b.States?.Alternate.Icon ?? ""; AltColor = b.States?.Alternate.Color ?? "";
            ToggleSource = b.States?.Source ?? ""; ToggleOnValue = b.States?.OnValue ?? "";
            ImageName = b.ImagePath; ImageFit = b.ImageFit ?? "cover";
            ColorError = TextColorError = "";
            if (!b.IsFolder)
                foreach (var a in b.Actions) Steps.Add(new ActionStepViewModel(a, this));
            RefreshOrder();
            // Même case rechargée : la même étape reste dépliée ; sinon la première à compléter, à défaut la première
            var current = Steps.ElementAtOrDefault(_expandedStep) ?? Steps.FirstOrDefault(s => s.HasErrors) ?? Steps.FirstOrDefault();
            if (current != null) { ExpandStep(current); current.IsSettingsOpen = _settingsOpen || current.HasErrors; }
            RefreshDerived(b);
        }
        finally { _loading = false; }
        RefreshSelection();
    }

    void RefreshOrder()
    {
        for (int i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            s.Title = Steps.Count > 1 ? Loc.F($"Étape {i + 1}") : Loc.T("Action");
            s.CanMoveUp = i > 0;
            s.CanMoveDown = i < Steps.Count - 1;
            s.CanRemove = true;
        }
        StepCount = Steps.Count;
    }

    void RefreshSelection()
    {
        for (int i = 0; i < PositionChoices.Count; i++)
            PositionChoices[i].IsSelected = (i == 0 ? null : i == 1 ? "top" : i == 2 ? "middle" : "bottom") == TitlePosition;
        FitChoices[0].IsSelected = ImageFit != "contain";
        FitChoices[1].IsSelected = ImageFit == "contain";
        foreach (var s in Swatches) s.IsSelected = string.Equals(s.Color, Color, StringComparison.OrdinalIgnoreCase);
        foreach (var s in TextSwatches) s.IsSelected = string.Equals(s.Color, TextColor, StringComparison.OrdinalIgnoreCase);
        foreach (var c in IconChoices) c.IsSelected = string.Equals(c.Symbol.ToString(), Icon?.Trim(), StringComparison.Ordinal);
        RefreshWidgetSelection(_target);
    }

    void RefreshDerived(DeckButton? b)
    {
        if (b == null) return;
        Preview = TileFaceData.From(b);
        RefreshHotkeyProblem(b);
        var cat = ActionCatalog.Identify(b);
        HeaderText = b.IsFolder ? Loc.T("Dossier") : WidgetTypes.Find(b.Widget)?.Name ?? cat?.Name ?? (b.Actions.Count == 1 ? TypeName(b.Actions[0].Type) : b.Actions.Count == 0 ? Loc.T("Bouton sans action") : Loc.T("Multi-actions"));
        Subtitle = b.IsFolder ? "" : b.Actions.Count switch { 0 => "", 1 => cat?.Description ?? "", _ => Loc.F($"{b.Actions.Count} étapes") };
        FolderInfo = b.IsFolder ? (b.Children?.Count(c => !c.Blank) ?? 0) switch { 0 => Loc.T("Dossier vide"), 1 => Loc.T("1 bouton dans ce dossier"), var n => Loc.F($"{n} boutons dans ce dossier") } : "";

        // Les problèmes d'une étape s'affichent sous l'étape ; le bouton ne garde que les siens (aucune action, image absente)
        ButtonIssues.Clear();
        if (b.Widget != null)
        {
            foreach (var issue in ActionValidator.Validate(b, _doc.Config, Profile)) ButtonIssues.Add(new IssueViewModel(issue.Severity, issue.Message));
        }
        else if (!b.IsFolder && b.Actions.Count == 0)
            ButtonIssues.Add(new IssueViewModel(Severity.Warning, Loc.T("Ce bouton n'a aucune action")));
        else if (!b.IsFolder)
            foreach (var warning in HotkeyConflicts.Warnings(b, _doc.Config, _target)) ButtonIssues.Add(new IssueViewModel(Severity.Warning, warning));
        if (TextContrastWarning(b) is { } contrast) ButtonIssues.Add(new IssueViewModel(Severity.Warning, contrast));
        if (!string.IsNullOrEmpty(b.ImagePath) && IconStore.Resolve(b.ImagePath) is { } img && !PathProbe.Exists(img))
            ButtonIssues.Add(new IssueViewModel(Severity.Warning, Loc.T("L'image du bouton est introuvable")));
        ButtonIssueCount = ButtonIssues.Count;
        foreach (var s in Steps) s.Revalidate();
    }

    /// <summary>Affiche le refus du raccourci enregistré, sauf si le champ contient une autre saisie (son erreur de syntaxe reste visible).</summary>
    void RefreshHotkeyProblem(DeckButton b)
    {
        var stored = b.GlobalHotkey ?? "";
        if (GlobalHotkey == stored || StreamDak.Hotkeys.GlobalHotkeyPlan.Normalize(GlobalHotkey) == stored)
            GlobalHotkeyError = HotkeyProblem?.Invoke(b) ?? "";
    }

    /// <summary>Contraste minimal du texte d'une touche (WCAG 1.4.3, texte normal).</summary>
    public const double MinTextContrast = 4.5;

    /// <summary>
    /// Avertissement si la couleur de texte choisie librement est trop peu contrastée avec le corps de la touche,
    /// ou null. Une touche à image, un widget ou un texte laissé par défaut (géré par le thème) n'est pas concerné.
    /// </summary>
    public static string? TextContrastWarning(DeckButton b)
    {
        if (b.Widget != null || !string.IsNullOrEmpty(b.ImagePath) || !Theme.TryBrush(b.TextColor, out _)) return null;
        try
        {
            var ratio = Theme.Contrast(b.TextColor!.Trim(), Theme.TileFillColor(string.IsNullOrWhiteSpace(b.Color) ? Theme.Accent : b.Color));
            return ratio < MinTextContrast ? Loc.F($"Le texte est peu lisible sur cette couleur (contraste {ratio:0.0} : 1, au moins {MinTextContrast:0.0} : 1 recommandé)") : null;
        }
        catch (FormatException) { return null; }   // couleur de fond invalide : signalée par ailleurs
    }

    static string TypeName(string type) => type switch
    {
        ActionTypes.Hotkey => Loc.T("Raccourci clavier"), ActionTypes.Text => Loc.T("Saisie de texte"), ActionTypes.Media => Loc.T("Touche média"), ActionTypes.Launch => Loc.T("Ouvrir un programme"),
        ActionTypes.Script => Loc.T("Script"), ActionTypes.Url => Loc.T("Ouvrir un site web"), ActionTypes.Page => Loc.T("Aller à une page"), ActionTypes.Profile => Loc.T("Changer de profil"),
        ActionTypes.Delay => Loc.T("Pause"), ActionTypes.Focus => Loc.T("Fenêtre au premier plan"), _ => Loc.T("Action"),
    };

    // ---------- application au document ----------

    /// <summary>Retient une saisie sans toucher au document : l'aperçu montre le résultat sur une copie du bouton.</summary>
    void Draft(string key, string label, Action<DeckButton> edit)
    {
        if (_loading || _place == null || _index < 0 || _target == null) return;
        _draft[key] = (label, edit);
        RefreshDraftPreview();
    }

    /// <summary>Retire un brouillon devenu invalide (le champ contient une valeur refusée).</summary>
    void DropDraft(string key)
    {
        _draft.Remove(key);
        RefreshDraftPreview();
    }

    void RefreshDraftPreview()
    {
        if (_target == null) return;
        var preview = ConfigStore.Clone(_target);
        foreach (var d in _draft.Values) d.Edit(preview);
        Preview = TileFaceData.From(preview);
    }

    /// <summary>Valide les saisies en attente : une écriture dans le document par champ modifié (titre, icône, couleurs, étapes).</summary>
    public void Flush()
    {
        if (_draft.Count == 0) return;
        var items = _draft.ToList();
        _draft.Clear();
        // La case a changé sous nos pieds (déplacée, supprimée, document rechargé) : les saisies ne visent plus ce bouton
        if (_place == null || _target == null || !ReferenceEquals(_doc.Get(_place, _index), _target)) return;
        foreach (var (key, d) in items) Apply(d.Edit, d.Label, key);
    }

    /// <summary>Abandonne les saisies en attente et réaffiche les valeurs du document (Échap dans un champ) ; faux s'il n'y en avait pas.</summary>
    public bool RevertDraft()
    {
        if (_draft.Count == 0) return false;
        _draft.Clear();
        Reload();
        return true;
    }

    /// <summary>Abandonne les saisies sans recharger (le document vient d'être remplacé).</summary>
    public void DiscardDraft() => _draft.Clear();

    /// <summary>Modification immédiate (pastille, bascule, bouton) : les saisies en attente passent d'abord, dans l'ordre.</summary>
    void ApplyNow(Action<DeckButton> edit, string label, string? coalesce = null)
    {
        Flush();
        Apply(edit, label, coalesce);
    }

    void Apply(Action<DeckButton> edit, string label, string? coalesce = null)
    {
        if (_loading || _place == null || _index < 0) return;
        IsApplying = true;
        try
        {
            var r = _doc.UpdateButton(_place, _index, edit, label, coalesce);
            if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Modification impossible")); return; }
        }
        finally { IsApplying = false; }
        _target = _doc.Get(_place, _index);
        RefreshDerived(_target);
        RefreshSelection();
    }

    partial void OnTitleChanged(string value) => Draft("title", Loc.T("Modifier le titre"), b => b.Label = value);
    partial void OnGlobalHotkeyChanged(string value)
    {
        if (_loading) return;
        if (string.IsNullOrWhiteSpace(value)) { GlobalHotkeyError = ""; Draft("hotkey", Loc.T("Retirer le raccourci global"), b => b.GlobalHotkey = null); return; }
        if (!StreamDak.Hotkeys.GlobalHotkeyPlan.TryValidate(value, out var error)) { GlobalHotkeyError = error; DropDraft("hotkey"); return; }
        GlobalHotkeyError = "";
        var combo = StreamDak.Hotkeys.GlobalHotkeyPlan.Normalize(value);
        Draft("hotkey", Loc.T("Raccourci global"), b => b.GlobalHotkey = combo);
    }

    partial void OnIsToggleChanged(bool value)
    {
        if (_loading) return;
        ApplyNow(b =>
        {
            if (!value) { b.States = null; return; }
            b.States ??= new DeckButtonStates { Id = ToggleStates.NewId(), Alternate = new DeckButtonState { Label = b.Label } };
        }, value ? Loc.T("Bascule à deux états") : Loc.T("Retirer la bascule"));
        if (value && AltTitle.Length == 0) { _loading = true; AltTitle = _target?.States?.Alternate.Label ?? ""; _loading = false; }
    }

    void DraftToggle(string key, string label, Action<DeckButtonStates> edit) =>
        Draft(key, label, b => { if (b.States != null) edit(b.States); });

    partial void OnAltTitleChanged(string value) => DraftToggle("altTitle", Loc.T("Titre de l'état B"), s => s.Alternate.Label = value);
    partial void OnAltIconChanged(string value) => DraftToggle("altIcon", Loc.T("Icône de l'état B"), s => s.Alternate.Icon = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    partial void OnAltColorChanged(string value)
    {
        if (_loading) return;
        if (value.Length > 0 && !Theme.TryBrush(value, out _)) { DropDraft("altColor"); return; }
        DraftToggle("altColor", Loc.T("Couleur de l'état B"), s => s.Alternate.Color = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }
    partial void OnToggleSourceChanged(string value) => DraftToggle("toggleSource", Loc.T("Valeur suivie"), s => s.Source = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    partial void OnToggleOnValueChanged(string value) => DraftToggle("toggleOn", Loc.T("Valeur de l'état B"), s => s.OnValue = string.IsNullOrWhiteSpace(value) ? null : value.Trim());

    partial void OnShowTitleChanged(bool value) => ApplyNow(b => b.HideTitle = !value, value ? Loc.T("Afficher le titre") : Loc.T("Masquer le titre"));

    void SetPosition(string? position)
    {
        TitlePosition = position;
        ApplyNow(b => b.TitlePosition = position, Loc.T("Position du titre"));
    }

    partial void OnIconChanged(string value)
    {
        Draft("icon", Loc.T("Modifier l'icône"), b => b.Icon = value);
        if (!_loading) RefreshIconSelection();
    }

    partial void OnIconSearchChanged(string value) => RebuildIcons();

    partial void OnColorChanged(string value)
    {
        if (_loading) return;
        if (!Theme.TryBrush(value, out _)) { ColorError = Loc.T("Couleur non valide. Exemple : #2563EB"); DropDraft("color"); return; }
        ColorError = "";
        Draft("color", Loc.T("Modifier la couleur"), b => b.Color = value.Trim());
    }

    partial void OnTextColorChanged(string value)
    {
        if (_loading) return;
        if (value.Length == 0) { TextColorError = ""; Draft("textcolor", Loc.T("Couleur du texte"), b => b.TextColor = null); return; }
        if (!Theme.TryBrush(value, out _)) { TextColorError = Loc.T("Couleur non valide. Exemple : #FFFFFF"); DropDraft("textcolor"); return; }
        TextColorError = "";
        Draft("textcolor", Loc.T("Couleur du texte"), b => b.TextColor = value.Trim());
    }

    partial void OnImageFitChanged(string value) => ApplyNow(b => b.ImageFit = value == "contain" ? "contain" : null, Loc.T("Ajustement de l'image"));

    void RebuildIcons()
    {
        IconChoices.Clear();
        IEnumerable<SymbolRegular> source;
        var q = IconSearch.Trim();
        if (q.Length == 0) source = ShowAllIcons ? IconCatalog.Picker : IconCatalog.Quick;
        else
        {
            // Toutes les icônes Fluent 24 px (noms anglais) ; un mot français est traduit (« micro » → « mic »), limité pour garder le sélecteur rapide
            _allSymbols ??= Enum.GetValues<SymbolRegular>().Where(s => IconCatalog.CanDraw(s) && s.ToString().EndsWith("24", StringComparison.Ordinal)).Distinct().ToList();
            var fragments = StreamDak.IconSearch.Fragments(q);
            source = _allSymbols.Where(s => StreamDak.IconSearch.Matches(s.ToString(), fragments)).Take(60);
        }
        EmojiChoices.Clear();
        foreach (var emoji in ShowAllIcons ? StreamDak.IconSearch.FindEmoji(q) : [])
        {
            var e = emoji;
            EmojiChoices.Add(new EmojiPickViewModel(e, () => { Icon = e; Flush(); }));
        }
        foreach (var sym in source)
        {
            var s = sym;
            IconChoices.Add(new IconPickViewModel(s, () => { Icon = s.ToString(); Flush(); }));
        }
        RefreshIconSelection();
    }

    void RefreshIconSelection()
    {
        foreach (var c in IconChoices) c.IsSelected = string.Equals(c.Symbol.ToString(), Icon?.Trim(), StringComparison.Ordinal);
        foreach (var e in EmojiChoices) e.IsSelected = string.Equals(e.Emoji, Icon?.Trim(), StringComparison.Ordinal);
    }

    // ---------- étapes (IStepOwner) ----------

    /// <inheritdoc/>
    public IReadOnlyList<string> PageNames => _place == null ? Array.Empty<string>()
        : _doc.FindProfile(_place.Profile)?.Pages.Select(p => p.Name).ToList() ?? new List<string>();
    /// <inheritdoc/>
    public IReadOnlyList<string> ProfileNames => _doc.Config.Profiles.Select(p => p.Name).ToList();
    /// <inheritdoc/>
    public IReadOnlyList<IIntegration> Integrations => _integrations.Integrations;
    /// <inheritdoc/>
    public IReadOnlyList<string> OpenPrograms => _windows.OpenProcessNames();
    /// <inheritdoc/>
    public DeckConfig Config => _doc.Config;
    /// <inheritdoc/>
    public string? ToggleId => _target?.States?.Id;
    /// <inheritdoc/>
    public DeckProfile? Profile => _place == null ? null : _doc.FindProfile(_place.Profile);

    /// <summary>Écrit les étapes : tout de suite (ajout, retrait, ordre) ou en brouillon (<paramref name="draft"/> : saisie d'une valeur).</summary>
    void CommitSteps(string label, string? coalesce, bool draft = false)
    {
        var actions = Steps.Select(s => s.ToDeckAction()).ToList();
        if (draft) Draft("steps", label, b => b.Actions = actions);
        else ApplyNow(b => b.Actions = actions, label, coalesce);
    }

    /// <inheritdoc/>
    public void StepChanged(ActionStepViewModel step) => CommitSteps(Loc.T("Modifier l'action"), "steps", draft: true);

    /// <inheritdoc/>
    public void ExpandStep(ActionStepViewModel step)
    {
        foreach (var s in Steps) s.IsExpanded = ReferenceEquals(s, step);
        _expandedStep = Steps.IndexOf(step);
    }

    /// <summary>Déplie la première étape à compléter ou à corriger, pour y amener le clavier.</summary>
    public void ExpandFirstInvalidStep()
    {
        if (Steps.FirstOrDefault(s => s.HasErrors) is not { } step) return;
        ExpandStep(step);
        step.IsSettingsOpen = true;
    }

    /// <inheritdoc/>
    public void MoveStep(ActionStepViewModel step, int delta)
    {
        int i = Steps.IndexOf(step), j = i + delta;
        if (i < 0 || j < 0 || j >= Steps.Count) return;
        Steps.Move(i, j);
        RefreshOrder();
        ExpandStep(step);
        CommitSteps(Loc.T("Réordonner les étapes"), null);
    }

    /// <inheritdoc/>
    public void RemoveStep(ActionStepViewModel step)
    {
        int at = Steps.IndexOf(step);
        if (at < 0) return;
        Steps.RemoveAt(at);
        RefreshOrder();
        // L'étape courante est supprimée : la suivante prend sa place (ou la dernière)
        if (step.IsExpanded && Steps.Count > 0) ExpandStep(Steps[Math.Min(at, Steps.Count - 1)]);
        else _expandedStep = Steps.IndexOf(Steps.FirstOrDefault(s => s.IsExpanded)!);
        CommitSteps(Loc.T("Supprimer l'étape"), null);
    }

    [RelayCommand]
    void AddStep()
    {
        Steps.Add(new ActionStepViewModel(new DeckAction { Type = ActionTypes.Hotkey }, this));
        RefreshOrder();
        ExpandStep(Steps[^1]);
        Steps[^1].IsSettingsOpen = true;
        CommitSteps(Loc.T("Ajouter une étape"), null);
    }

    // ---------- image ----------

    [RelayCommand]
    void ImportImage()
    {
        var path = _shell.PickOpenFile(Loc.T("Choisir une image pour le bouton"), IconStore.DialogFilter);
        if (path == null) return;
        try
        {
            var name = IconStore.Import(path);
            ImageName = name;
            // Montrée comme une icône au-dessus du titre (ADR 0036) ; « Remplir » reste au choix dans l'ajustement
            ApplyNow(b => { b.ImagePath = name; b.ImageFit = "contain"; }, Loc.T("Importer une image"));
            ImageFit = "contain";
            Notifier.Success(Loc.T("Image importée"));
        }
        catch (InvalidDataException ex) { Notifier.Error(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notifier.Error(Loc.T("Lecture impossible : ") + ex.Message); }
    }

    /// <summary>Recadre l'image du bouton en carré centré ; la modification est annulable (l'image d'origine reste enregistrée).</summary>
    [RelayCommand]
    void CropImage()
    {
        try
        {
            if (IconStore.CropSquare(ImageName) is not { } name) { Notifier.Info(Loc.T("L'image est déjà carrée")); return; }
            ImageName = name;
            ApplyNow(b => b.ImagePath = name, Loc.T("Recadrer l'image"));
            Notifier.Success(Loc.T("Image recadrée au carré"), Loc.T("Annuler"), () => _doc.Undo());
        }
        catch (InvalidDataException ex) { Notifier.Error(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notifier.Error(Loc.T("Lecture impossible : ") + ex.Message); }
    }

    /// <summary>Icône du site de la première étape « Lien web » (favicon), enregistrée comme image du bouton ; demandée par l'utilisateur, jamais en arrière-plan.</summary>
    [RelayCommand]
    async System.Threading.Tasks.Task FetchSiteIcon()
    {
        var step = Steps.FirstOrDefault(st => st.Type == ActionTypes.Url && SiteIcon.IsPageAddress(st.Value, out _));
        if (step == null || !SiteIcon.IsPageAddress(step.Value, out var page)) { Notifier.Info(Loc.T("Ajoute d'abord une étape « Lien web » avec l'adresse du site")); return; }
        var (place, index) = (_place, _index);
        Notifier.Info(Loc.T("Recherche de l'icône du site…"));
        try
        {
            var name = await SiteIcon.FetchAsync(page);
            if (!Equals(place, _place) || index != _index) { Notifier.Info(Loc.T("La sélection a changé : icône non appliquée")); return; }
            ImageName = name;
            ApplyNow(b => { b.ImagePath = name; b.ImageFit = "contain"; }, Loc.T("Icône du site"));
            ImageFit = "contain";
            Notifier.Success(Loc.T("Icône du site enregistrée"));
        }
        catch (InvalidDataException ex) { Notifier.Error(ex.Message); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException) { Notifier.Error(Loc.T("Le site ne répond pas")); }
    }

    /// <summary>Icône du programme de la première étape « Lancer » ou « Fenêtre » (ou d'un fichier .ico), enregistrée comme image du bouton.</summary>
    [RelayCommand]
    void UseAppIcon()
    {
        var program = AppIcon.FirstProgram(Steps.Select(st => new DeckAction { Type = st.Type, Value = st.Value, Args = st.Args }));
        if (program == null) { Notifier.Info(Loc.T("Ajoute d'abord une étape « Programme » ou « Fenêtre » qui désigne un programme existant")); return; }
        var name = AppIcon.Store(program);
        if (name == null) { Notifier.Error(Loc.T("Ce programme n'a pas d'icône lisible")); return; }
        ImageName = name;
        ApplyNow(b => { b.ImagePath = name; b.ImageFit = "contain"; }, Loc.T("Icône de l'application"));
        ImageFit = "contain";
        Notifier.Success(Loc.T("Icône de l'application enregistrée"));
    }

    [RelayCommand]
    void RemoveImage()
    {
        ImageName = null;
        ApplyNow(b => b.ImagePath = null, Loc.T("Retirer l'image"));
    }

    // ---------- réinitialisation et actions rapides ----------

    /// <summary>Remet l'apparence aux valeurs d'origine de l'action (catalogue) ou aux valeurs neutres ; les actions ne bougent pas.</summary>
    [RelayCommand]
    public void ResetAppearance()
    {
        if (_place == null) return;
        Flush();
        var current = _doc.Get(_place, _index);
        if (current == null) return;
        var cat = ActionCatalog.Identify(current);
        Apply(b =>
        {
            b.HideTitle = false; b.TitlePosition = null; b.TextColor = null; b.ImagePath = null; b.ImageFit = null;
            b.Color = cat?.Color ?? DefaultColor;
            if (cat != null) { b.Icon = cat.Icon; if (!b.IsFolder) b.Label = cat.Name; }
        }, Loc.T("Réinitialiser le bouton"));
        Reload();
        Notifier.Success(Loc.T("Apparence réinitialisée"));
    }

    [RelayCommand] void CreateFolder() => _editor.CreateFolderHere();
    [RelayCommand] void Paste() => _editor.PasteCommand.Execute(null);
    [RelayCommand] void OpenFolder() => _editor.OpenSelectedFolder();
    [RelayCommand] void Delete() => _editor.DeleteSelection();
    [RelayCommand] void BrowseCatalog() => _shell.FocusCatalogSearch();
}

/// <summary>Onglets du panneau d'une touche.</summary>
public enum PropertiesTab
{
    /// <summary>Ce que fait la touche : étapes, réglages du widget, contenu du dossier.</summary>
    Action,
    /// <summary>Couleur, icône, image, position du titre.</summary>
    Appearance,
    /// <summary>Titre affiché, bascule à deux états, raccourci global.</summary>
    Options,
}
