using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Integrations;

namespace StreamDak.ViewModels;

/// <summary>Ce que l'éditeur d'étape demande au panneau de propriétés qui le contient.</summary>
public interface IStepOwner
{
    /// <summary>L'étape a changé : le propriétaire l'enregistre dans le bouton (annulable).</summary>
    void StepChanged(ActionStepViewModel step);
    /// <summary>Déplace l'étape de <paramref name="delta"/> rangs.</summary>
    void MoveStep(ActionStepViewModel step, int delta);
    /// <summary>Déplie cette étape et réduit les autres à une ligne.</summary>
    void ExpandStep(ActionStepViewModel step);
    /// <summary>Supprime l'étape.</summary>
    void RemoveStep(ActionStepViewModel step);
    /// <summary>Pages du profil, proposées pour l'action « page ».</summary>
    IReadOnlyList<string> PageNames { get; }
    /// <summary>Profils, proposés pour l'action « profile ».</summary>
    IReadOnlyList<string> ProfileNames { get; }
    /// <summary>Intégrations disponibles : chacune ajoute un type d'action avec ses commandes.</summary>
    IReadOnlyList<IIntegration> Integrations { get; }
    /// <summary>Programmes qui ont une fenêtre ouverte, proposés pour l'action « fenêtre au premier plan ».</summary>
    IReadOnlyList<string> OpenPrograms { get; }
    /// <summary>Configuration, pour la validation.</summary>
    DeckConfig Config { get; }
    /// <summary>Profil du bouton, pour vérifier les noms de page (null : non vérifiés).</summary>
    DeckProfile? Profile { get; }
    /// <summary>Identifiant de la bascule du bouton édité, ou null s'il n'en est pas une : proposée comme « cette touche » dans une condition.</summary>
    string? ToggleId { get; }
}

/// <summary>Problème affiché sous une étape.</summary>
/// <param name="Severity">Gravité.</param>
/// <param name="Message">Explication.</param>
public sealed record IssueViewModel(Severity Severity, string Message)
{
    /// <summary>Le niveau est écrit en toutes lettres : la couleur ne porte jamais seule l'information.</summary>
    public string Prefix => Severity == Severity.Error ? Loc.T("Erreur : ") : Loc.T("Attention : ");
    /// <summary>Icône selon la gravité.</summary>
    public Wpf.Ui.Controls.SymbolRegular Symbol => Severity == Severity.Error
        ? Wpf.Ui.Controls.SymbolRegular.ErrorCircle24 : Wpf.Ui.Controls.SymbolRegular.Warning24;
}

/// <summary>
/// Une étape d'un bouton : type, valeur et arguments, avec les choix propres à chaque type et la validation en direct. Répétition, condition et valeurs
/// indéchiffrables : <c>ActionStepViewModel.Options.cs</c>.
/// </summary>
public partial class ActionStepViewModel : ObservableObject
{
    /// <summary>Destinations spéciales de l'action « page », proposées avant les pages du profil.</summary>
    static readonly string[] SpecialPages = { PageTargets.Home, PageTargets.Back };

    static readonly (string Key, string Label)[] Types =
    {
        (ActionTypes.Hotkey, Loc.T("Raccourci")), (ActionTypes.Text, Loc.T("Texte")), (ActionTypes.Media, Loc.T("Média")),
        (ActionTypes.Launch, Loc.T("Programme")), (ActionTypes.Script, Loc.T("Script")), (ActionTypes.Url, Loc.T("Lien web")),
        (ActionTypes.Page, Loc.T("Page")), (ActionTypes.Profile, Loc.T("Profil")), (ActionTypes.Focus, Loc.T("Fenêtre")), (ActionTypes.Delay, Loc.T("Pause")),
        (ActionTypes.Http, Loc.T("Requête web")), (ActionTypes.Audio, Loc.T("Audio")), (ActionTypes.AudioDevice, Loc.T("Audio : périphérique")), (ActionTypes.Timer, Loc.T("Minuteur")),
    };

    static readonly (string Key, string Label)[] AudioOptions =
    {
        (AudioCommands.MicToggle, Loc.T("Micro : couper / rétablir")), (AudioCommands.MicMute, Loc.T("Couper le micro")), (AudioCommands.MicUnmute, Loc.T("Rétablir le micro")),
        (AudioCommands.OutToggle, Loc.T("Son : couper / rétablir")), (AudioCommands.Volume, Loc.T("Régler le volume")),
    };

    static readonly (string Key, string Label)[] AudioDeviceOptions =
    {
        (AudioDeviceCommands.Toggle, Loc.T("Couper / rétablir")), (AudioDeviceCommands.Mute, Loc.T("Couper")), (AudioDeviceCommands.Unmute, Loc.T("Rétablir")),
        (AudioDeviceCommands.Volume, Loc.T("Régler le niveau")), (AudioDeviceCommands.List, Loc.T("Lister les périphériques")),
    };

    static readonly (string Key, string Label)[] MediaKeys =
    {
        ("playpause", Loc.T("Lecture / Pause")), ("prev", Loc.T("Précédent")), ("next", Loc.T("Suivant")), ("stop", Loc.T("Stop")),
        ("mute", Loc.T("Muet")), ("voldown", Loc.T("Volume -")), ("volup", Loc.T("Volume +")),
    };

    static string ProgramFilter => Loc.T("Programmes|*.exe;*.lnk;*.bat;*.cmd|Tous les fichiers|*.*");
    static string ScriptFilter => Loc.T("Scripts|*.ps1;*.bat;*.cmd|Tous les fichiers|*.*");

    readonly IStepOwner _owner;
    readonly DeckAction _source;   // champs que l'éditeur ne connaît pas : gardés tels quels
    readonly List<(string Key, string Label)> _types = new(Types);
    readonly List<string> _commandKeys = new();
    readonly List<string> _pageKeys = new();
    readonly List<string> _profileKeys = new();
    bool _loading = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowValue), nameof(ShowCommand), nameof(ShowMedia), nameof(ShowAudio), nameof(ShowAudioDevice), nameof(ShowPage), nameof(ShowProfile), nameof(ShowProcesses),
        nameof(ShowBrowseValue), nameof(ShowBrowseArgs), nameof(ShowArgs), nameof(ValueCaption), nameof(ValueHint),
        nameof(ShowValueHint), nameof(ArgsCaption), nameof(ArgsHint), nameof(ShowArgsHint), nameof(TypeLabel), nameof(TypeSymbol), nameof(ShowHttpExtras), nameof(CanRepeat), nameof(ShowRepeatDelay), nameof(HotkeyText), nameof(Summary), nameof(LineName))]
    string _type;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HotkeyText), nameof(Summary), nameof(LineName))] string _value;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary), nameof(LineName))] string _args;
    [ObservableProperty] string _headers = "";
    [ObservableProperty] string _method = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LineName), nameof(MoveUpName), nameof(MoveDownName), nameof(RemoveName))] string _title = "";
    /// <summary>true pour l'étape courante, affichée avec ses réglages ; les autres tiennent sur une ligne.</summary>
    [ObservableProperty] bool _isExpanded = true;
    /// <summary>true : toutes les pastilles de type sont affichées ; sinon seul le type choisi (plus de place pour les réglages).</summary>
    [ObservableProperty] bool _isTypePickerOpen;
    /// <summary>true : les réglages de l'étape courante (valeur, arguments, ordre) sont affichés ; « Régler » les ouvre et les referme.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SettingsLabel))] bool _isSettingsOpen;
    [ObservableProperty] bool _canMoveUp;
    [ObservableProperty] bool _canMoveDown;
    [ObservableProperty] bool _canRemove;

    /// <summary>Types d'action proposés.</summary>
    public ObservableCollection<ChoiceViewModel> TypeChoices { get; } = new();
    /// <summary>Touches média proposées.</summary>
    public ObservableCollection<ChoiceViewModel> MediaChoices { get; } = new();
    /// <summary>Commandes de l'intégration choisie (OBS, Hue…).</summary>
    public ObservableCollection<ChoiceViewModel> CommandChoices { get; } = new();
    /// <summary>Commandes audio proposées.</summary>
    public ObservableCollection<ChoiceViewModel> AudioChoices { get; } = new();
    /// <summary>Commandes proposées pour un périphérique audio choisi par son nom.</summary>
    public ObservableCollection<ChoiceViewModel> AudioDeviceChoices { get; } = new();
    /// <summary>Pages proposées (accueil, retour, puis pages du profil).</summary>
    public ObservableCollection<ChoiceViewModel> PageChoices { get; } = new();
    /// <summary>Profils proposés.</summary>
    public ObservableCollection<ChoiceViewModel> ProfileChoices { get; } = new();
    /// <summary>Programmes ouverts, proposés pour la fenêtre au premier plan.</summary>
    public ObservableCollection<ChoiceViewModel> ProcessChoices { get; } = new();
    /// <summary>Problèmes de l'étape.</summary>
    public ObservableCollection<IssueViewModel> Issues { get; } = new();

    /// <summary>true si l'étape a au moins un problème.</summary>
    public bool HasIssues => Issues.Count > 0;
    /// <summary>true si l'étape ne peut pas s'exécuter telle quelle (à compléter ou à corriger).</summary>
    public bool HasErrors => Issues.Any(i => i.Severity == Severity.Error);
    /// <summary>Icône du problème le plus grave, sur la ligne d'une étape réduite.</summary>
    public Wpf.Ui.Controls.SymbolRegular IssueSymbol => (Issues.FirstOrDefault(i => i.Severity == Severity.Error) ?? Issues.FirstOrDefault())?.Symbol ?? Wpf.Ui.Controls.SymbolRegular.Warning24;
    /// <summary>Ce que fait l'étape, en une ligne, sans son type : « Ctrl + C », « 500 ms · × 3 », « notepad.exe · si chrome est lancé ».</summary>
    public string Summary
    {
        get
        {
            var text = IsLocked ? "" : Describe().ReplaceLineEndings(" ").Trim();
            if (text.Length == 0) text = IsLocked ? Loc.T("à ressaisir") : Loc.T("à compléter");
            return text + DescribeOptions();
        }
    }
    /// <summary>Nom accessible de la ligne d'une étape réduite : rang, type, résumé et problème éventuel.</summary>
    public string LineName => Loc.F($"{Title + ", " + TypeLabel} : {Summary}") + (Issues.Count > 0 ? ". " + Issues[0].Prefix + Issues[0].Message : "");
    /// <summary>Nom accessible de « monter ».</summary>
    public string MoveUpName => Loc.F($"{Title} : monter");
    /// <summary>Nom accessible de « descendre ».</summary>
    public string MoveDownName => Loc.F($"{Title} : descendre");
    /// <summary>Nom accessible de « supprimer ».</summary>
    public string RemoveName => Loc.F($"{Title} : supprimer");

    string Describe()
    {
        if (IsIntegration) return Join(Command?.Label ?? Value, Args);
        return Type switch
        {
            ActionTypes.Hotkey => HotkeyText.Length > 0 ? HotkeyText : Value,
            ActionTypes.Media => Label(MediaKeys, Value),
            ActionTypes.Audio => Join(Label(AudioOptions, Value), Value == AudioCommands.Volume && Args.Length > 0 ? Args + " %" : ""),
            ActionTypes.AudioDevice => Join(Label(AudioDeviceOptions, Value), Value == AudioDeviceCommands.List ? "" : Args),
            ActionTypes.Page => Value == PageTargets.Home ? Loc.T("Accueil") : Value == PageTargets.Back ? Loc.T("Retour") : Value,
            ActionTypes.Delay => Value.Length > 0 ? Value + " ms" : "",
            ActionTypes.Timer => Value.Length > 0 ? Value + " s" : "",
            // Adresse d'un webhook : le site suffit, le reste est souvent un secret
            ActionTypes.Http => Uri.TryCreate(Value, UriKind.Absolute, out var uri) ? uri.Host : Value,
            ActionTypes.Launch or ActionTypes.Script => Join(Value, Args),
            _ => Value,
        };

        static string Join(string what, string? detail) => string.IsNullOrWhiteSpace(detail) ? what : $"{what} · {detail}";
        static string Label((string Key, string Label)[] options, string key) => options.FirstOrDefault(o => o.Key == key).Label ?? key;
    }

    /// <summary>Icône du type, en tête de la ligne de l'étape.</summary>
    public Wpf.Ui.Controls.SymbolRegular TypeSymbol => IsIntegration ? Wpf.Ui.Controls.SymbolRegular.PlugConnected24 : Type switch
    {
        ActionTypes.Hotkey => Wpf.Ui.Controls.SymbolRegular.Keyboard24, ActionTypes.Text => Wpf.Ui.Controls.SymbolRegular.TextT24,
        ActionTypes.Media => Wpf.Ui.Controls.SymbolRegular.Play24, ActionTypes.Launch => Wpf.Ui.Controls.SymbolRegular.Apps24,
        ActionTypes.Script => Wpf.Ui.Controls.SymbolRegular.Code24, ActionTypes.Url => Wpf.Ui.Controls.SymbolRegular.Globe24,
        ActionTypes.Page => Wpf.Ui.Controls.SymbolRegular.Document24, ActionTypes.Profile => Wpf.Ui.Controls.SymbolRegular.Person24,
        ActionTypes.Focus => Wpf.Ui.Controls.SymbolRegular.Window24, ActionTypes.Delay or ActionTypes.Timer => Wpf.Ui.Controls.SymbolRegular.Clock24,
        ActionTypes.Http => Wpf.Ui.Controls.SymbolRegular.Cloud24, ActionTypes.Audio or ActionTypes.AudioDevice => Wpf.Ui.Controls.SymbolRegular.Speaker224,
        _ => Wpf.Ui.Controls.SymbolRegular.Flash24,
    };

    /// <summary>Nom du type affiché (« Raccourci », « Requête web »…).</summary>
    public string TypeLabel => _types.FirstOrDefault(t => t.Key == Type).Label ?? Type;

    /// <summary>Étape éditable, copie de <paramref name="source"/> ; les changements remontent à <paramref name="owner"/>.</summary>
    public ActionStepViewModel(DeckAction source, IStepOwner owner)
    {
        _owner = owner;
        _source = ConfigStore.Clone(source);
        _type = source.Type;
        bool locked = ConfigSecrets.IsLocked(source);
        _value = Hide(locked, source.Value, ref _lockedValue);
        _args = Hide(locked, source.Args, ref _lockedArgs);
        _headers = Hide(locked, source.Headers, ref _lockedHeaders);
        _method = source.Method ?? "";
        LoadOptions(source);

        foreach (var integration in owner.Integrations) _types.Add((integration.Id, integration.Name));
        foreach (var t in _types) TypeChoices.Add(new ChoiceViewModel(t.Label, () => SetType(t.Key)));
        foreach (var m in MediaKeys) MediaChoices.Add(new ChoiceViewModel(m.Label, () => Value = m.Key));
        foreach (var c in AudioOptions) AudioChoices.Add(new ChoiceViewModel(c.Label, () => Value = c.Key));
        foreach (var c in AudioDeviceOptions) AudioDeviceChoices.Add(new ChoiceViewModel(c.Label, () => Value = c.Key));
        foreach (var name in SpecialPages.Concat(owner.PageNames))
        {
            var n = name;
            PageChoices.Add(new ChoiceViewModel(n == PageTargets.Home ? Loc.T("Accueil") : n == PageTargets.Back ? Loc.T("Retour") : n, () => Value = n));
            _pageKeys.Add(n);
        }
        foreach (var name in owner.ProfileNames)
        {
            var n = name;
            ProfileChoices.Add(new ChoiceViewModel(n, () => Value = n));
            _profileKeys.Add(n);
        }
        LoadProcesses();
        LoadCommands();
        RefreshSelection();
        Revalidate();
        _loading = false;
    }

    // ---------- affichage selon le type ----------

    /// <summary>true si la valeur se saisit au clavier (sinon elle se choisit dans une liste).</summary>
    public bool ShowValue => !IsIntegration && Type is not (ActionTypes.Media or ActionTypes.Audio or ActionTypes.AudioDevice or ActionTypes.Page or ActionTypes.Profile);
    /// <summary>true pour choisir une commande d'intégration.</summary>
    public bool ShowCommand => IsIntegration;
    bool IsIntegration => Integration != null;
    IIntegration? Integration => _owner.Integrations.FirstOrDefault(i => i.Id == Type);
    IntegrationCommand? Command => Integration?.Commands.FirstOrDefault(c => c.Name.Equals(Value, StringComparison.OrdinalIgnoreCase));
    /// <summary>true pour choisir une touche média.</summary>
    public bool ShowMedia => Type == ActionTypes.Media;
    /// <summary>true pour choisir une commande audio.</summary>
    public bool ShowAudio => Type == ActionTypes.Audio;
    /// <summary>true pour choisir une commande sur un périphérique audio désigné par son nom.</summary>
    public bool ShowAudioDevice => Type == ActionTypes.AudioDevice;
    /// <summary>true pour choisir une page.</summary>
    public bool ShowPage => Type == ActionTypes.Page;
    /// <summary>true pour choisir un profil.</summary>
    public bool ShowProfile => Type == ActionTypes.Profile;
    /// <summary>true pour proposer les programmes ouverts (fenêtre au premier plan).</summary>
    public bool ShowProcesses => Type == ActionTypes.Focus;
    /// <summary>true pour proposer « Parcourir » sur la valeur (programme, script).</summary>
    public bool ShowBrowseValue => Type is ActionTypes.Launch or ActionTypes.Script;
    /// <summary>true pour proposer « Parcourir » sur les arguments (programme à lancer si la fenêtre manque).</summary>
    public bool ShowBrowseArgs => Type == ActionTypes.Focus;
    /// <summary>true si le type utilise les arguments (le volume n'en a que pour la commande « volume »).</summary>
    public bool ShowArgs => IsIntegration || Type is ActionTypes.Launch or ActionTypes.Script or ActionTypes.Focus or ActionTypes.Http || (Type == ActionTypes.Audio && Value == AudioCommands.Volume) || (Type == ActionTypes.AudioDevice && Value != AudioDeviceCommands.List);

    /// <summary>Raccourci lisible (« Ctrl + Maj + Échap »), affiché à la place de « ctrl+shift+esc » tant que le champ n'est pas en saisie ; vide si la valeur n'est pas un raccourci valide.</summary>
    public string HotkeyText => Type == ActionTypes.Hotkey ? HotkeyConflicts.DisplayIfValid(Value) : "";

    /// <summary>Libellé du champ de valeur selon le type.</summary>
    public string ValueCaption => Type switch
    {
        ActionTypes.Hotkey => Loc.T("Combinaison"),
        ActionTypes.Text => Loc.T("Texte à saisir"),
        ActionTypes.Launch => Loc.T("Programme ou dossier"),
        ActionTypes.Script => Loc.T("Commande PowerShell ou fichier .ps1 / .bat / .cmd"),
        ActionTypes.Url => Loc.T("Adresse"),
        ActionTypes.Focus => Loc.T("Programme ou titre de la fenêtre"),
        ActionTypes.Delay => Loc.T("Durée (millisecondes)"),
        ActionTypes.Http => Loc.T("Adresse à appeler (https://…)"),
        ActionTypes.Timer => Loc.T("Durée (secondes)"),
        _ => "",
    };

    /// <summary>Aide affichée sous le champ de valeur, selon le type.</summary>
    public string ValueHint => IsIntegration ? (Command?.Description ?? "") + (Integration!.State == ConnectionState.Connected ? "" : Loc.F($"  ({Integration.Name} n'est pas connecté : réglages dans Paramètres › Intégrations.)")) : Type switch
    {
        ActionTypes.Hotkey => Loc.T("Clique dans le champ puis appuie sur ta combinaison (ex. Ctrl+Maj+M, F13). Pour la touche Windows, tape-la : win+d, win+shift+s."),
        ActionTypes.Focus => Loc.T("Nom du programme (chrome, 3CXDesktopApp…) ou texte présent dans le titre de la fenêtre. Fenêtres ouvertes en ce moment :"),
        ActionTypes.Http => Loc.T("Webhook, domotique, API locale… Sans corps : requête GET ; avec un corps : POST. Délai maximal 10 s."),
        ActionTypes.Timer => Loc.T("Toucher le bouton lance le compte à rebours, le toucher à nouveau l'arrête. Le temps restant remplace le titre (ou s'insère à la place de {timer})."),
        _ => "",
    };
    /// <summary>true si une aide est disponible pour la valeur.</summary>
    public bool ShowValueHint => ValueHint.Length > 0;

    /// <summary>Libellé du champ d'arguments selon le type.</summary>
    public string ArgsCaption => IsIntegration ? (Command?.ArgHint is { } hint ? Capitalize(hint) + (Command.ArgRequired ? "" : Loc.T(" (facultatif)")) : Loc.T("Argument (facultatif)")) : Type switch
    {
        ActionTypes.Focus => Loc.T("Si absente, lancer (facultatif)"),
        ActionTypes.Script => Loc.T("Arguments (fichiers uniquement, facultatif)"),
        ActionTypes.Http => Loc.T("Corps de la requête (facultatif, JSON ou texte)"),
        ActionTypes.Audio => Loc.T("Volume (0 à 100)"),
        ActionTypes.AudioDevice => Value == AudioDeviceCommands.Volume ? Loc.T("Périphérique=niveau (ex. Focusrite=60, Arctis=+5)") : Loc.T("Nom du périphérique (ex. Focusrite, capture:Focusrite)"),
        _ => Loc.T("Arguments (facultatif)"),
    };
    /// <summary>Conseil d'enchaînement pour la fenêtre au premier plan.</summary>
    public string ArgsHint => Type == ActionTypes.Focus
        ? Loc.T("Astuce : place cette étape en premier, puis une Pause (≈150 ms), puis un Raccourci : il sera envoyé à cette fenêtre.")
        : Type == ActionTypes.AudioDevice
            ? Loc.T("Une partie du nom suffit, sans tenir compte des majuscules ; « capture: » (micro) ou « render: » (sortie) lève un doute. Le périphérique par défaut de Windows n'est pas changé. « Lister les périphériques » affiche les noms.")
            : "";
    /// <summary>true si un conseil est disponible pour les arguments.</summary>
    public bool ShowArgsHint => ArgsHint.Length > 0;

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], System.Globalization.CultureInfo.CurrentCulture) + s[1..];

    // ---------- état ----------

    void SetType(string key)
    {
        IsTypePickerOpen = false;
        if (Type == key) return;
        _loading = true;
        Type = key;
        Value = _owner.Integrations.FirstOrDefault(i => i.Id == key) is { } integration ? (integration.Commands.Count > 0 ? integration.Commands[0].Name : "")
            : key switch { ActionTypes.Delay => "500", ActionTypes.Url or ActionTypes.Http => "https://", ActionTypes.Page => PageTargets.Home, ActionTypes.Audio => AudioCommands.MicToggle, ActionTypes.AudioDevice => AudioDeviceCommands.Toggle, ActionTypes.Timer => "300", _ => "" };
        Args = "";
        Headers = "";
        Method = "";
        _lockedValue = _lockedArgs = _lockedHeaders = null;   // autre type : ces valeurs n'ont plus de sens
        RefreshLocked();
        if (!CanRepeat) RepeatText = RepeatDelayText = "";
        _loading = false;
        LoadProcesses();
        LoadCommands();
        RefreshSelection();
        IsSettingsOpen = true;   // un autre type est presque toujours à compléter
        Changed();
    }

    partial void OnValueChanged(string value)
    {
        if (Type is ActionTypes.Delay or ActionTypes.Timer && value.Any(c => !char.IsDigit(c)))
        {
            Value = new string(value.Where(char.IsDigit).ToArray());   // la durée n'accepte que des chiffres
            return;
        }
        OnPropertyChanged(nameof(ShowArgs));   // « volume » est la seule commande audio avec un niveau
        OnPropertyChanged(nameof(ArgsCaption));
        RefreshSelection();
        Changed();
    }

    partial void OnArgsChanged(string value) => Changed();
    partial void OnHeadersChanged(string value) => Changed();
    partial void OnMethodChanged(string value) => Changed();

    /// <summary>Méthode et en-têtes personnalisés : seulement pour une requête web.</summary>
    public bool ShowHttpExtras => Type == ActionTypes.Http;

    void Changed()
    {
        if (_loading) return;
        _edited = true;
        RefreshLocked();
        Revalidate();
        _owner.StepChanged(this);
    }

    /// <summary>Recalcule les problèmes de l'étape (validation en direct).</summary>
    public void Revalidate()
    {
        RefreshToggles();
        Issues.Clear();
        foreach (var i in ActionValidator.Validate(ToDeckAction(), _owner.Config, _owner.Profile))
            Issues.Add(new IssueViewModel(i.Severity, i.Message));
        if (IsOwnToggle && _owner.ToggleId == null) Issues.Add(new IssueViewModel(Severity.Error, Loc.T("Condition : cette touche n'est pas une bascule, choisis-en une autre")));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IssueSymbol));
        OnPropertyChanged(nameof(LineName));
    }

    void LoadProcesses()
    {
        ProcessChoices.Clear();
        if (Type != ActionTypes.Focus) return;
        foreach (var proc in _owner.OpenPrograms)
        {
            var pn = proc;
            ProcessChoices.Add(new ChoiceViewModel(pn, () => Value = pn));
        }
    }

    void LoadCommands()
    {
        CommandChoices.Clear();
        _commandKeys.Clear();
        if (Integration is not { } integration) return;
        foreach (var command in integration.Commands)
        {
            var name = command.Name;
            CommandChoices.Add(new ChoiceViewModel(command.Label, () => Value = name));
            _commandKeys.Add(name);
        }
    }

    void RefreshSelection()
    {
        for (int i = 0; i < _types.Count; i++) TypeChoices[i].IsSelected = _types[i].Key == Type;
        for (int i = 0; i < CommandChoices.Count; i++) CommandChoices[i].IsSelected = string.Equals(_commandKeys[i], Value, StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < MediaKeys.Length; i++) MediaChoices[i].IsSelected = MediaKeys[i].Key == Value;
        for (int i = 0; i < AudioOptions.Length; i++) AudioChoices[i].IsSelected = AudioOptions[i].Key == Value;
        for (int i = 0; i < AudioDeviceOptions.Length; i++) AudioDeviceChoices[i].IsSelected = AudioDeviceOptions[i].Key == Value;
        for (int i = 0; i < PageChoices.Count; i++)
            PageChoices[i].IsSelected = string.Equals(_pageKeys[i], Value, StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < ProfileChoices.Count; i++)
            ProfileChoices[i].IsSelected = string.Equals(_profileKeys[i], Value, StringComparison.OrdinalIgnoreCase);
        foreach (var p in ProcessChoices) p.IsSelected = string.Equals(p.Text, Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Étape telle qu'elle sera enregistrée (arguments vides omis).</summary>
    public DeckAction ToDeckAction()
    {
        var action = ConfigStore.Clone(_source);
        action.Type = Type;
        // Valeur indéchiffrable et non ressaisie : la forme chiffrée d'origine est gardée
        action.Value = Value.Length == 0 && _lockedValue != null ? _lockedValue : Value;
        action.Args = string.IsNullOrEmpty(Args) ? _lockedArgs : Args;
        action.Headers = Type != ActionTypes.Http ? null : string.IsNullOrWhiteSpace(Headers) ? _lockedHeaders : Headers;
        action.Method = Type == ActionTypes.Http && !string.IsNullOrWhiteSpace(Method) ? Method.Trim().ToUpperInvariant() : null;
        WriteOptions(action);
        return action;
    }

    // ---------- commandes ----------

    [RelayCommand] void ToggleTypePicker() => IsTypePickerOpen = !IsTypePickerOpen;
    partial void OnIsExpandedChanged(bool value) { if (!value) IsTypePickerOpen = IsSettingsOpen = false; }

    /// <summary>Libellé du bouton d'une étape : ouvrir ou refermer ses réglages.</summary>
    public string SettingsLabel => IsSettingsOpen ? Loc.T("Fermer") : Loc.T("Régler");

    [RelayCommand] void Expand() { _owner.ExpandStep(this); IsSettingsOpen = true; }

    /// <summary>Toucher de la ligne d'une étape : ses réglages s'ouvrent (la précédente se referme) ou se referment.</summary>
    [RelayCommand]
    void ToggleSettings()
    {
        if (!IsExpanded) Expand();
        else IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand] void ToggleOptions() => IsOptionsOpen = !IsOptionsOpen;
    [RelayCommand] void MoveUp() => _owner.MoveStep(this, -1);
    [RelayCommand] void MoveDown() => _owner.MoveStep(this, 1);
    [RelayCommand] void Remove() => _owner.RemoveStep(this);

    [RelayCommand]
    void BrowseValue()
    {
        var path = PickFile(Type == ActionTypes.Script ? ScriptFilter : ProgramFilter);
        if (path != null) Value = path;
    }

    [RelayCommand]
    void BrowseArgs()
    {
        var path = PickFile(ProgramFilter);
        if (path != null) Args = path;
    }

    static string? PickFile(string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
