using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StreamDak.ViewModels;

// Réglages d'un widget (horloge, agenda, page web) et de sa taille en cases, dans le panneau de propriétés
public sealed partial class PropertiesViewModel
{
    static readonly (int Cols, int Rows)[] DefaultSizes = { (1, 1), (2, 1), (3, 1), (4, 1), (2, 2), (3, 2), (4, 2), (3, 3), (4, 3), (5, 3) };
    (int Cols, int Rows)[] _sizes = DefaultSizes;
    static readonly int[] AgendaCounts = { 3, 4, 6, 8 };
    static readonly int[] AgendaDayChoices = { 1, 3, 7, 14 };

    string? _widgetId;

    /// <summary>Tailles proposées (largeur × hauteur en cases).</summary>
    public ObservableCollection<ChoiceViewModel> SizeChoices { get; } = new();
    /// <summary>Réglages du widget de données sélectionné (hôtes, ville, adresse…), plus l'intervalle de rafraîchissement.</summary>
    public ObservableCollection<WidgetFieldViewModel> WidgetFields { get; } = new();
    /// <summary>Nombre d'événements affichés par l'agenda.</summary>
    public ObservableCollection<ChoiceViewModel> AgendaCountChoices { get; } = new();
    /// <summary>Nombre de jours à venir affichés par l'agenda.</summary>
    public ObservableCollection<ChoiceViewModel> AgendaDaysChoices { get; } = new();
    /// <summary>Interaction de la page web avec la souris et le doigt : toucher direct (défaut), toucher pour activer, passive.</summary>
    public ObservableCollection<ChoiceViewModel> WebInputChoices { get; } = new();
    /// <summary>Explication du mode d'interaction choisi.</summary>
    [ObservableProperty] string _webInputHint = "";

    [ObservableProperty] bool _clockSeconds;
    [ObservableProperty] bool _clockDate = true;
    [ObservableProperty] bool _clockHour12;
    [ObservableProperty] string _widgetUrl = "";
    [ObservableProperty] string _widgetUrlError = "";
    [ObservableProperty] string _widgetName = "";
    [ObservableProperty] string _widgetDescription = "";

    /// <summary>true si le bouton sélectionné est un widget.</summary>
    public bool IsWidget => _widgetId != null;
    /// <summary>true pour un bouton ordinaire (étapes d'action) : ni dossier, ni widget.</summary>
    public bool IsPlainButton => IsButton && _widgetId == null;
    /// <summary>true pour le widget horloge.</summary>
    public bool IsClockWidget => _widgetId == WidgetTypes.Clock;
    /// <summary>true pour le widget agenda.</summary>
    public bool IsAgendaWidget => _widgetId == WidgetTypes.Agenda;
    /// <summary>true pour le widget page web.</summary>
    public bool IsWebWidget => _widgetId == WidgetTypes.Web;

    /// <summary>true pour un widget de données (<see cref="IWidget"/>) : réglages génériques et tailles limitées.</summary>
    public bool IsDataWidget => WidgetTypes.Find(_widgetId)?.IsData == true;

    /// <summary>Pastilles de taille : celles que le widget accepte (1 × 1, 2 × 1, 2 × 2 pour un widget de données), toutes les courantes sinon.</summary>
    void RebuildSizeChoices(WidgetInfo? info)
    {
        var wanted = info?.Sizes is { Count: > 0 } own ? own.Select(s => (s.Cols, s.Rows)).ToArray() : DefaultSizes;
        if (wanted.SequenceEqual(_sizes) && SizeChoices.Count == wanted.Length) return;
        _sizes = wanted;
        SizeChoices.Clear();
        foreach (var (cols, rows) in _sizes)
        {
            var (c, r) = (cols, rows);
            SizeChoices.Add(new ChoiceViewModel($"{c} × {r}", () => SetSize(c, r)));
        }
    }

    /// <summary>Champs de réglage d'un widget de données, remplis avec les valeurs du bouton.</summary>
    void RebuildWidgetFields(WidgetInfo? info, DeckButton? b)
    {
        WidgetFields.Clear();
        if (info is not { IsData: true } || b == null) return;
        foreach (var option in info.Options ?? Array.Empty<WidgetOption>())
            WidgetFields.Add(new WidgetFieldViewModel(option.Key, option.Label, option.Placeholder, option.Hint, b.Option(option.Key), OnFieldChanged));
        WidgetFields.Add(new WidgetFieldViewModel(WidgetOptionKeys.Interval, Loc.T("Rafraîchissement (secondes)"), info.RefreshSeconds.ToString(CultureInfo.InvariantCulture),
            Loc.T("Entre 1 et 3600. Les relevés s'arrêtent quand la page n'est plus affichée ou que le deck est masqué."), b.Option(WidgetOptionKeys.Interval), OnFieldChanged));
    }

    /// <summary>Un champ de réglage change : brouillon (l'aperçu et l'enregistrement suivent le panneau) ; un intervalle hors limites est refusé avec un message.</summary>
    void OnFieldChanged(WidgetFieldViewModel field)
    {
        if (_loading) return;
        string text = field.Text.Trim();
        if (field.Key == WidgetOptionKeys.Interval && text.Length > 0
            && !(int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 3600))
        {
            field.Error = Loc.T("Un nombre de secondes entre 1 et 3600");
            DropDraft("opt:" + field.Key);
            return;
        }
        field.Error = "";
        Draft("opt:" + field.Key, field.Label, b => b.SetOption(field.Key, text));
    }

    void InitWidgetChoices()
    {
        RebuildSizeChoices(null);
        foreach (var (mode, label, _) in WebInputModes.All)
        {
            var m = mode;
            WebInputChoices.Add(new ChoiceViewModel(label, () => ApplyNow(b => b.SetOption(WidgetOptionKeys.Input, WebInputModes.ForStorage(m)), Loc.T("Interaction avec la page"))));
        }
        foreach (var n in AgendaCounts)
        {
            int count = n;
            AgendaCountChoices.Add(new ChoiceViewModel(count.ToString(CultureInfo.InvariantCulture), () => ApplyNow(b => b.SetOption(WidgetOptionKeys.Count, count.ToString(CultureInfo.InvariantCulture)), Loc.T("Nombre d'événements"))));
        }
        foreach (var n in AgendaDayChoices)
        {
            int days = n;
            AgendaDaysChoices.Add(new ChoiceViewModel(days == 1 ? Loc.T("Aujourd'hui") : Loc.F($"{days} jours"), () => ApplyNow(b => b.SetOption(WidgetOptionKeys.Days, days.ToString(CultureInfo.InvariantCulture)), Loc.T("Jours de l'agenda"))));
        }
    }

    /// <summary>Charge les réglages du widget (ou les remet à zéro pour un bouton ordinaire) ; appelé pendant le rechargement.</summary>
    void LoadWidget(DeckButton? b)
    {
        _widgetId = b?.Widget;
        var info = WidgetTypes.Find(_widgetId);
        WidgetName = info?.Name ?? "";
        WidgetDescription = info?.Description ?? "";
        if (b != null && info != null)
        {
            ClockSeconds = b.OptionFlag(WidgetOptionKeys.Seconds, false);
            ClockDate = b.OptionFlag(WidgetOptionKeys.Date, true);
            ClockHour12 = b.OptionFlag(WidgetOptionKeys.Hour12, false);
            WidgetUrl = b.Option(WidgetOptionKeys.Url);
            WidgetUrlError = "";
        }
        RebuildSizeChoices(info);
        RebuildWidgetFields(info, b);
        OnPropertyChanged(nameof(IsDataWidget));
        OnPropertyChanged(nameof(IsWidget));
        OnPropertyChanged(nameof(IsPlainButton));
        OnPropertyChanged(nameof(IsClockWidget));
        OnPropertyChanged(nameof(IsAgendaWidget));
        OnPropertyChanged(nameof(IsWebWidget));
        RefreshWidgetSelection(b);
        LoadLevel(b);
    }

    void RefreshWidgetSelection(DeckButton? b)
    {
        var (cols, rows) = b?.Span() ?? (1, 1);
        for (int i = 0; i < _sizes.Length && i < SizeChoices.Count; i++) SizeChoices[i].IsSelected = _sizes[i] == (cols, rows);
        int count = b?.OptionInt(WidgetOptionKeys.Count, 4, 1, 20) ?? 4, days = b?.OptionInt(WidgetOptionKeys.Days, 7, 1, 60) ?? 7;
        for (int i = 0; i < AgendaCounts.Length; i++) AgendaCountChoices[i].IsSelected = AgendaCounts[i] == count;
        for (int i = 0; i < AgendaDayChoices.Length; i++) AgendaDaysChoices[i].IsSelected = AgendaDayChoices[i] == days;
        var input = WebInputModes.Normalize(b?.Option(WidgetOptionKeys.Input));
        for (int i = 0; i < WebInputModes.All.Count; i++) WebInputChoices[i].IsSelected = WebInputModes.All[i].Mode == input;
        WebInputHint = WebInputModes.All.First(m => m.Mode == input).Hint;
        RefreshLevelSelection(b);
    }

    /// <summary>
    /// Change la taille du widget : refusée (avec un message) tant que les cases à recouvrir ne sont pas vides, jamais rognée en silence.
    /// </summary>
    void SetSize(int cols, int rows)
    {
        if (_place == null || _index < 0 || _widgetId == null) return;
        var slot = _editor.Slots.FirstOrDefault(s => !s.IsBack && s.Index == _index);
        if (slot == null) return;
        bool Occupied(int cell) => cell >= _editor.Slots.Count || _editor.Slots[cell].IsBack || !_editor.Slots[cell].IsEmpty;
        var (fitCols, fitRows) = TileSpans.Effective(slot.Position, cols, rows, Math.Max(1, _editor.Columns), Math.Max(1, _editor.Rows), Occupied);
        if (fitCols != cols || fitRows != rows)
        {
            Notifier.Error(Loc.F($"Pas la place pour {cols} × {rows} : libère les cases à droite ou en dessous, ou choisis une taille plus petite."));
            RefreshWidgetSelection(_target);
            return;
        }
        ApplyNow(b => { b.ColSpan = cols; b.RowSpan = rows; }, Loc.F($"Taille {cols} × {rows}"));
    }

    /// <summary>
    /// Redimensionnement en glissant la poignée du widget sur la grille : la taille demandée est ramenée à la plus grande qui tient (jamais hors de la page,
    /// jamais sur une case occupée), sans message ; tout le glissement ne compte que pour une seule annulation.
    /// </summary>
    public void ResizeTo(int cols, int rows)
    {
        if (_place == null || _index < 0 || _widgetId == null) return;
        var slot = _editor.Slots.FirstOrDefault(s => !s.IsBack && s.Index == _index);
        if (slot == null) return;
        bool Occupied(int cell) => cell >= _editor.Slots.Count || _editor.Slots[cell].IsBack || !_editor.Slots[cell].IsEmpty;
        var (fitCols, fitRows) = TileSpans.Effective(slot.Position, Math.Clamp(cols, 1, WidgetTypes.MaxSpan), Math.Clamp(rows, 1, WidgetTypes.MaxSpan),
            Math.Max(1, _editor.Columns), Math.Max(1, _editor.Rows), Occupied);
        var current = _doc.Get(_place, _index)?.Span();
        if (current == (fitCols, fitRows)) return;
        ApplyNow(b => { b.ColSpan = fitCols; b.RowSpan = fitRows; }, Loc.F($"Taille {fitCols} × {fitRows}"), "resize");
    }

    partial void OnClockSecondsChanged(bool value) => ApplyNow(b => b.SetOption(WidgetOptionKeys.Seconds, value ? "1" : null), value ? Loc.T("Afficher les secondes") : Loc.T("Masquer les secondes"));
    partial void OnClockDateChanged(bool value) => ApplyNow(b => b.SetOption(WidgetOptionKeys.Date, value ? null : "0"), value ? Loc.T("Afficher la date") : Loc.T("Masquer la date"));
    partial void OnClockHour12Changed(bool value) => ApplyNow(b => b.SetOption(WidgetOptionKeys.Hour12, value ? "1" : null), value ? Loc.T("Heure sur 12 heures") : Loc.T("Heure sur 24 heures"));

    partial void OnWidgetUrlChanged(string value)
    {
        if (_loading) return;
        if (value.Trim().Length == 0) { WidgetUrlError = ""; Draft("url", Loc.T("Adresse de la page"), b => b.SetOption(WidgetOptionKeys.Url, null)); return; }
        if (!WidgetTypes.IsWebAddress(value, out _)) { WidgetUrlError = Loc.T("Adresse non valide : commence par https:// (ou http://)"); DropDraft("url"); return; }
        WidgetUrlError = "";
        Draft("url", Loc.T("Adresse de la page"), b => b.SetOption(WidgetOptionKeys.Url, value));
    }
}

/// <summary>Un champ de réglage d'un widget de données dans le panneau de propriétés.</summary>
public sealed partial class WidgetFieldViewModel : ObservableObject
{
    readonly Action<WidgetFieldViewModel> _changed;
    [ObservableProperty] string _text;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] string _error = "";

    /// <summary>Champ pour le réglage <paramref name="key"/> ; <paramref name="changed"/> est appelé à chaque saisie.</summary>
    public WidgetFieldViewModel(string key, string label, string placeholder, string hint, string text, Action<WidgetFieldViewModel> changed)
    {
        Key = key; Label = label; Placeholder = placeholder; Hint = hint; _text = text; _changed = changed;
    }

    /// <summary>Clé du réglage dans <see cref="DeckButton.WidgetOptions"/>.</summary>
    public string Key { get; }
    /// <summary>Libellé du champ.</summary>
    public string Label { get; }
    /// <summary>Exemple ou valeur par défaut grisé.</summary>
    public string Placeholder { get; }
    /// <summary>Explication sous le champ.</summary>
    public string Hint { get; }
    /// <summary>true si la saisie est refusée.</summary>
    public bool HasError => Error.Length > 0;

    partial void OnTextChanged(string value) => _changed(this);
}
