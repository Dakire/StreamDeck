using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamDak.Actions;

namespace StreamDak.ViewModels;

// Options d'une étape (ADR 0049) : la répéter, ne l'exécuter que sous condition. Et valeurs chiffrées illisibles sur ce compte (ADR 0050), jamais affichées.
public partial class ActionStepViewModel
{
    bool _edited;   // l'utilisateur a modifié l'étape : sans cela, elle est réécrite telle qu'elle a été lue

    /// <summary>true si le bloc « Options de l'étape » est déplié ; il l'est d'emblée quand une option est réglée.</summary>
    [ObservableProperty] bool _isOptionsOpen;

    // ---------- répétition ----------

    /// <summary>Nombre d'exécutions saisi ; vide ou 1 : une seule.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowRepeatDelay), nameof(Summary), nameof(LineName))] string _repeatText = "";
    /// <summary>Pause entre deux exécutions saisie (ms) ; vide : <see cref="StepRepeat.DefaultDelayMs"/>.</summary>
    [ObservableProperty] string _repeatDelayText = "";

    /// <summary>true si ce type d'étape peut se répéter (ni programme, ni lien, ni minuteur).</summary>
    public bool CanRepeat => StepRepeat.IsAllowed(Type);
    /// <summary>true si l'étape est répétée : la pause entre deux fois a alors un sens.</summary>
    public bool ShowRepeatDelay => RepeatCount > 1;
    /// <summary>Aide du nombre de répétitions.</summary>
    public string RepeatHint => Loc.F($"Vide : une seule fois. {StepRepeat.Max} fois au plus.");
    /// <summary>Aide de la pause entre deux répétitions.</summary>
    public string RepeatDelayHint => Loc.F($"Vide ou 0 : {StepRepeat.DefaultDelayMs} ms. 1000 ms = 1 seconde, {StepRepeat.MaxDelayMs} au plus.");
    /// <summary>Pause par défaut, montrée dans le champ vide.</summary>
    public string DefaultRepeatDelay => StepRepeat.DefaultDelayMs.ToString(CultureInfo.InvariantCulture);

    int RepeatCount => CanRepeat ? Number(RepeatText) : 0;

    static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Garde les chiffres et ramène le nombre à son maximum : ce qui est affiché est ce qui sera exécuté.</summary>
    static string Bounded(string text, int max)
    {
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray()).TrimStart('0');
        if (digits.Length == 0) return text.Contains('0', StringComparison.Ordinal) ? "0" : "";
        return digits.Length > 9 || Number(digits) > max ? max.ToString(CultureInfo.InvariantCulture) : digits;
    }

    partial void OnRepeatTextChanged(string value)
    {
        if (Bounded(value, StepRepeat.Max) is var text && text != value) RepeatText = text; else Changed();
    }

    partial void OnRepeatDelayTextChanged(string value)
    {
        if (Bounded(value, StepRepeat.MaxDelayMs) is var text && text != value) RepeatDelayText = text; else Changed();
    }

    // ---------- condition ----------

    readonly List<string> _conditionKeys = new();
    readonly List<string?> _toggleKeys = new();

    /// <summary>Type de la condition (<see cref="ConditionTypes"/>) ; vide : l'étape s'exécute toujours.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCondition), nameof(ShowConditionValue), nameof(ShowConditionToggles), nameof(ShowConditionPrograms), nameof(ShowExpected),
        nameof(ConditionCaption), nameof(ConditionHint), nameof(ConditionText), nameof(Summary), nameof(LineName))]
    string _conditionType = "";
    /// <summary>Programme, donnée d'intégration ou identifiant de bascule.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConditionText), nameof(Summary), nameof(LineName))] string _conditionValue = "";
    /// <summary>Valeur attendue d'une donnée ; vide : active (true, 1 ou on).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConditionText), nameof(Summary), nameof(LineName))] string _conditionExpected = "";
    /// <summary>true : l'étape s'exécute quand la condition n'est pas remplie.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConditionText), nameof(Summary), nameof(LineName))] bool _conditionNot;

    /// <summary>Conditions proposées, « Sans condition » d'abord.</summary>
    public ObservableCollection<ChoiceViewModel> ConditionChoices { get; } = new();
    /// <summary>Bascules proposées : celle de la touche, puis les autres.</summary>
    public ObservableCollection<ChoiceViewModel> ToggleChoices { get; } = new();
    /// <summary>Programmes ouverts, proposés pour une condition sur un programme.</summary>
    public ObservableCollection<ChoiceViewModel> ConditionPrograms { get; } = new();

    ConditionInfo? Info => StepConditions.Find(ConditionType);
    /// <summary>true si l'étape a une condition.</summary>
    public bool HasCondition => ConditionType.Length > 0;
    /// <summary>true pour choisir une bascule dans la liste.</summary>
    public bool ShowConditionToggles => Info?.Type == ConditionTypes.Toggle;
    /// <summary>true si la valeur de la condition se saisit.</summary>
    public bool ShowConditionValue => Info != null && !ShowConditionToggles;
    /// <summary>true pour proposer les programmes ouverts.</summary>
    public bool ShowConditionPrograms => Info?.Type is ConditionTypes.Foreground or ConditionTypes.Running;
    /// <summary>true si la condition compare une valeur.</summary>
    public bool ShowExpected => Info?.HasExpected == true;
    /// <summary>Libellé de la valeur de la condition.</summary>
    public string ConditionCaption => Info?.ValueCaption ?? "";
    /// <summary>Aide de la valeur de la condition.</summary>
    public string ConditionHint => !ShowConditionToggles ? Info?.ValueHint ?? ""
        : ToggleChoices.Count == 0 ? Loc.T("Aucune touche n'est encore une bascule : active « Bascule à deux états » sur l'une d'elles.")
        : Loc.T("La condition est vraie quand la bascule est dans l'état B.");
    /// <summary>La condition en une phrase (« Si chrome est au premier plan ») ; vide tant qu'elle n'est pas complète.</summary>
    public string ConditionText => Condition() is { } c && !IsIncomplete(c) ? StepConditions.Describe(c, _owner.Config) : "";
    /// <summary>true si la condition vise la bascule de la touche elle-même.</summary>
    bool IsOwnToggle => ShowConditionToggles && string.IsNullOrWhiteSpace(ConditionValue);

    bool IsIncomplete(DeckCondition c) => string.IsNullOrWhiteSpace(c.Value) && (StepConditions.Find(c.Type) is { ValueRequired: true } || IsOwnToggle && _owner.ToggleId == null);

    static string? Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    DeckCondition? Condition() => !HasCondition ? null : new DeckCondition
    {
        Type = ConditionType, Value = Clean(ConditionValue), Expected = Info is null or { HasExpected: true } ? Clean(ConditionExpected) : null, Not = ConditionNot,
    };

    void SetCondition(string type)
    {
        if (ConditionType == type) return;
        _loading = true;
        // Le nom du programme vaut pour « au premier plan » comme pour « lancé » ; sinon la valeur ne veut plus rien dire
        bool keep = ShowConditionPrograms && type is ConditionTypes.Foreground or ConditionTypes.Running && ConditionValue.Length > 0;
        ConditionType = type;
        if (!keep) ConditionValue = "";
        ConditionExpected = "";
        ConditionNot = false;
        _loading = false;
        LoadPrograms();
        RefreshToggles();
        RefreshCondition();
        Changed();
    }

    partial void OnConditionValueChanged(string value) { RefreshCondition(); Changed(); }
    partial void OnConditionExpectedChanged(string value) => Changed();
    partial void OnConditionNotChanged(bool value) => Changed();

    // ---------- lecture, écriture, affichage ----------

    void LoadOptions(DeckAction source)
    {
        if (StepRepeat.IsAllowed(source.Type) && source.Repeat > 1)
        {
            RepeatText = source.Repeat.ToString(CultureInfo.InvariantCulture);
            if (source.RepeatDelay > 0) RepeatDelayText = source.RepeatDelay.ToString(CultureInfo.InvariantCulture);
        }
        if (source.Condition is { } c)
        {
            ConditionType = StepConditions.Find(c.Type)?.Type ?? c.Type;
            ConditionValue = c.Value ?? "";
            ConditionExpected = c.Expected ?? "";
            ConditionNot = c.Not;
        }
        IsOptionsOpen = RepeatText.Length > 0 || source.Condition != null;

        AddCondition("", Loc.T("Sans condition"));
        foreach (var info in StepConditions.All) AddCondition(info.Type, info.Label);
        // Condition écrite par une version plus récente : montrée et gardée tant que l'utilisateur n'en choisit pas une autre
        if (HasCondition && Info == null) AddCondition(ConditionType, ConditionType);
        LoadPrograms();
        RefreshToggles();
        RefreshCondition();

        void AddCondition(string type, string label)
        {
            _conditionKeys.Add(type);
            ConditionChoices.Add(new ChoiceViewModel(label, () => SetCondition(type)));
        }
    }

    void WriteOptions(DeckAction action)
    {
        if (!_edited) return;   // la copie de l'étape lue a déjà ses options
        action.Repeat = RepeatCount > 1 ? RepeatCount : 0;
        action.RepeatDelay = action.Repeat > 1 ? Number(RepeatDelayText) : 0;
        action.Condition = Condition();
    }

    string DescribeOptions()
    {
        var text = RepeatCount > 1 ? $" · × {RepeatCount}" : "";
        if (Condition() is not { } c) return text;
        var phrase = IsIncomplete(c) ? Loc.T("condition à compléter") : StepConditions.Describe(c, _owner.Config).ReplaceLineEndings(" ");
        return $"{text} · {char.ToLower(phrase[0], CultureInfo.CurrentCulture)}{phrase[1..]}";
    }

    void LoadPrograms()
    {
        ConditionPrograms.Clear();
        if (!ShowConditionPrograms) return;
        foreach (var program in _owner.OpenPrograms) ConditionPrograms.Add(new ChoiceViewModel(program, () => ConditionValue = program));
    }

    /// <summary>Relit les bascules : la liste suit le document (touche devenue bascule, bascule renommée).</summary>
    void RefreshToggles()
    {
        if (!ShowConditionToggles) { ToggleChoices.Clear(); _toggleKeys.Clear(); return; }
        var own = _owner.ToggleId;
        var wanted = StepConditions.Toggles(_owner.Config).Where(t => t.Id != own).Select(t => (Id: (string?)t.Id, Label: t.Label.ReplaceLineEndings(" "))).ToList();
        if (own != null) wanted.Insert(0, (null, Loc.T("Cette touche")));
        if (!wanted.Select(t => t.Id).SequenceEqual(_toggleKeys) || !wanted.Select(t => t.Label).SequenceEqual(ToggleChoices.Select(t => t.Text)))
        {
            ToggleChoices.Clear();
            _toggleKeys.Clear();
            foreach (var (id, label) in wanted)
            {
                _toggleKeys.Add(id);
                ToggleChoices.Add(new ChoiceViewModel(label, () => ConditionValue = id ?? ""));
            }
            OnPropertyChanged(nameof(ConditionHint));
            OnPropertyChanged(nameof(ConditionText));
            OnPropertyChanged(nameof(Summary));
        }
        RefreshCondition();
    }

    void RefreshCondition()
    {
        for (int i = 0; i < ConditionChoices.Count; i++) ConditionChoices[i].IsSelected = _conditionKeys[i] == ConditionType;
        for (int i = 0; i < ToggleChoices.Count; i++)
            ToggleChoices[i].IsSelected = _toggleKeys[i] is { } id ? id == ConditionValue : IsOwnToggle || ConditionValue == _owner.ToggleId;
        foreach (var p in ConditionPrograms) p.IsSelected = string.Equals(p.Text, ConditionValue.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // ---------- valeurs indéchiffrables (ADR 0050) ----------

    string? _lockedValue, _lockedArgs, _lockedHeaders;   // formes chiffrées d'origine, gardées tant que le champ n'est pas ressaisi

    /// <summary>Texte à montrer : vide pour une valeur illisible, retenue dans <paramref name="kept"/>.</summary>
    static string Hide(bool locked, string? text, ref string? kept)
    {
        if (!locked || !ConfigSecrets.IsProtected(text)) return text ?? "";
        kept = text;
        return "";
    }

    static string Placeholder(string? locked) => locked != null ? Loc.T("À ressaisir : chiffré pour un autre compte ou un autre PC") : "";

    /// <summary>Texte du champ d'adresse vide quand sa valeur est illisible.</summary>
    public string ValuePlaceholder => Placeholder(_lockedValue);
    /// <summary>Texte du champ de corps vide quand sa valeur est illisible.</summary>
    public string ArgsPlaceholder => Placeholder(_lockedArgs);
    /// <summary>Texte du champ d'en-têtes vide quand sa valeur est illisible.</summary>
    public string HeadersPlaceholder => Placeholder(_lockedHeaders);
    /// <summary>true tant qu'une valeur illisible n'a pas été ressaisie.</summary>
    public bool IsLocked => _lockedValue != null && Value.Length == 0 || _lockedArgs != null && Args.Length == 0 || _lockedHeaders != null && string.IsNullOrWhiteSpace(Headers);

    void RefreshLocked()
    {
        OnPropertyChanged(nameof(ValuePlaceholder));
        OnPropertyChanged(nameof(ArgsPlaceholder));
        OnPropertyChanged(nameof(HeadersPlaceholder));
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(LineName));
    }
}
