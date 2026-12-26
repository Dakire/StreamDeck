using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

// Mise à jour de l'affichage : profils, pages, fil d'Ariane, cases, écrans.
public sealed partial class EditorViewModel
{
    /// <summary>
    /// Met à jour ce que la modification touche. Un bouton modifié sur place (titre, icône, étapes) ne change ni les profils, ni les pages,
    /// ni le catalogue, ni les écrans : seules la grille et le fil d'Ariane sont rafraîchis. Le catalogue ne dépend que des favoris et
    /// récents (réglages) et les écrans que des réglages : un changement de contenu ne les recalcule pas.
    /// </summary>
    void OnDocumentChanged(DocumentChange change)
    {
        // Le document a été remplacé (annuler, rétablir, rechargement, import) : une saisie en attente ne vise plus rien
        if (change.Kind == ChangeKind.Replaced) Properties.DiscardDraft();
        ValidatePlace();
        if (!change.InPlace)
        {
            RefreshProfiles();
            RefreshPages();
        }
        RefreshCrumbs();
        RefreshSlots();
        if (change.Kind != ChangeKind.Content)
        {
            RefreshDevices();
            Catalog.Refresh();
        }
        if (!Properties.IsApplying) Properties.Show(_selectedIndex >= 0 ? Place : null, _selectedIndex);
        NotifyHistory();
    }

    void RefreshAll()
    {
        ValidatePlace();
        RefreshProfiles();
        RefreshPages();
        RefreshCrumbs();
        RefreshSlots();
        RefreshDevices();
        Properties.Show(_selectedIndex >= 0 ? Place : null, _selectedIndex);
        NotifyHistory();
    }

    void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoTooltip)); OnPropertyChanged(nameof(RedoTooltip));
        OnPropertyChanged(nameof(HasSelection)); OnPropertyChanged(nameof(CanPasteHere));
    }

    void RefreshProfiles()
    {
        _refreshingLists = true;
        try
        {
            Profiles.Clear();
            foreach (var p in _doc.Config.Profiles)
            {
                int buttons = p.Pages.Sum(pg => DeckDocument.AllButtons(pg.Buttons).Count());
                Profiles.Add(new ProfileItemViewModel
                {
                    Name = p.Name, AppMatch = p.AppMatch,
                    IsActive = p.Name.Equals(_doc.Config.ActiveProfile, StringComparison.OrdinalIgnoreCase),
                    Detail = Loc.F($"{p.Pages.Count} page(s) · {buttons} bouton(s)") + (p.AppMatch != null ? $" · {p.AppMatch}" : ""),
                });
            }
            SelectedProfile = Profiles.FirstOrDefault(p => p.Name.Equals(_profile, StringComparison.OrdinalIgnoreCase));
            var cur = Profile;
            IsActiveProfile = cur.Name.Equals(_doc.Config.ActiveProfile, StringComparison.OrdinalIgnoreCase);
            AppMatchText = cur.AppMatch == null ? "" : Loc.F($"S'affiche quand « {cur.AppMatch} » est au premier plan");

            Formats.Clear();
            foreach (var f in FormatPresets) Formats.Add(f);
            var match = Formats.FirstOrDefault(f => f.Columns == cur.Columns && f.Rows == cur.Rows);
            if (match == null)
            {
                match = new FormatChoice(Loc.F($"{cur.Columns} × {cur.Rows} · personnalisé"), cur.Columns, cur.Rows);
                Formats.Add(match);
            }
            SelectedFormat = match;
        }
        finally { _refreshingLists = false; }
    }

    void RefreshPages()
    {
        Pages.Clear();
        var pages = Profile.Pages;
        for (int i = 0; i < pages.Count; i++)
            Pages.Add(new PageTabViewModel { Index = i, Name = pages[i].Name, Hidden = pages[i].Hidden, IsWeb = pages[i].IsWeb, Url = pages[i].Url, BadgeEnabled = pages[i].BadgeEnabled, BadgeExcludeFromTotal = pages[i].BadgeExcludeFromTotal, WebInput = WebInputModes.Normalize(pages[i].WebInput), IsSelected = i == _page });
        _refreshingLists = true;
        SelectedPage = Pages.ElementAtOrDefault(_page);
        _refreshingLists = false;
    }

    void RefreshCrumbs()
    {
        Crumbs.Clear();
        InFolder = _folder.Count > 0;
        var place = new Place(_profile, _page);
        Crumbs.Add(new CrumbViewModel
        {
            Text = Profile.Pages[_page].Name, Depth = 0, IsLast = _folder.Count == 0,
            Symbol = SymbolRegular.Home24, HasSymbol = true,
            Command = new RelayCommand(() => GoToDepth(0)),
        });
        for (int d = 0; d < _folder.Count; d++)
        {
            place = place.Enter(_folder[d]);
            int depth = d + 1;
            Crumbs.Add(new CrumbViewModel
            {
                Text = _doc.FolderAt(place)?.Label is { Length: > 0 } t ? t : Loc.T("Dossier"), Depth = depth, IsLast = depth == _folder.Count,
                Command = new RelayCommand(() => GoToDepth(depth)),
            });
        }
    }

    (int Cols, int Rows) Dimensions()
    {
        var p = Profile;
        var auto = _grid.Auto;
        int cols = p.Columns > 0 ? p.Columns : _doc.Config.Columns > 0 ? _doc.Config.Columns : auto.Columns;
        int rows = p.Rows > 0 ? p.Rows : _doc.Config.Rows > 0 ? _doc.Config.Rows : auto.Rows;
        return (Math.Max(1, cols), Math.Max(1, rows));
    }

    void RefreshSlots()
    {
        var list = _doc.Container(Place) ?? new List<DeckButton>();
        var (cols, rows) = Dimensions();
        int capacity = cols * rows;
        int offset = Offset;
        int last = -1;
        for (int i = 0; i < list.Count; i++) if (!list[i].Blank) last = i;
        int needed = last + 1 + offset;
        int total = capacity;
        if (needed > capacity) total = (int)Math.Ceiling(needed / (double)cols) * cols + cols;   // une ligne libre pour poursuivre
        if (_selectedIndex >= 0 && _selectedIndex + offset + 1 > total) total = (int)Math.Ceiling((_selectedIndex + offset + 1) / (double)cols) * cols;

        Columns = cols;
        Rows = total / cols;
        while (Slots.Count < total) Slots.Add(new SlotViewModel(Slots.Count));
        while (Slots.Count > total) Slots.RemoveAt(Slots.Count - 1);

        var cfg = _doc.Config;
        var profile = Profile;
        for (int pos = 0; pos < total; pos++)
        {
            var s = Slots[pos];
            s.IsBack = offset == 1 && pos == 0;
            s.Index = s.IsBack ? -1 : pos - offset;
            s.IsOverflow = pos >= capacity;
            var b = !s.IsBack && s.Index < list.Count && !list[s.Index].Blank ? list[s.Index] : null;
            s.IsEmpty = b == null && !s.IsBack;
            s.IsFolder = b?.IsFolder == true;
            s.IsDropTarget = false;
            s.IsDragSource = false;
            if (s.IsBack)
            {
                s.Face = BackFace();
                s.AutomationName = Loc.T("Retour au dossier parent");
                s.Tooltip = Loc.T("Retour au dossier parent");
                s.Issue = null; s.IssueText = "";
            }
            else if (b == null)
            {
                s.Face = TileFaceData.Empty;
                s.AutomationName = Loc.F($"Case vide {pos + 1}");
                s.Tooltip = Loc.T("Case vide : glisse une action du catalogue ou double-clique pour en ajouter");
                s.Issue = null; s.IssueText = "";
            }
            else
            {
                s.Face = TileFaceData.From(b);
                var issues = ActionValidator.Validate(b, cfg, profile);
                s.Issue = ActionValidator.Worst(issues);
                s.IssueText = string.Join(" · ", issues.Select(i => i.Message));
                string kind = b.IsFolder ? Loc.T("Dossier") : b.Actions.Count > 1 ? Loc.F($"{b.Actions.Count} étapes") : "";
                string name = b.Label.Length > 0 ? b.Label : Loc.T("Sans titre");
                s.AutomationName = Loc.F($"Case {pos + 1} : {(kind.Length > 0 ? kind + " " : "")}{name}") + (s.Issue != null ? ". " + Loc.F($"{(s.Issue == Severity.Error ? Loc.T("Erreur") : Loc.T("Attention"))} : {s.IssueText}") : "");
                s.Tooltip = s.Issue != null ? name + "\n" + Loc.F($"{(s.Issue == Severity.Error ? Loc.T("Erreur") : Loc.T("Attention"))} : {s.IssueText}") : name;
            }
        }
        int overflowCount = Math.Max(0, needed - capacity);
        OverflowText = overflowCount > 0 ? Loc.F($"{overflowCount} bouton(s) dépassent la grille : le deck les affiche sur une page suivante.") : "";

        // La sélection suit l'indice, pas l'objet : les cases sont recyclées d'un dossier à l'autre
        _suppressSelection = true;
        SelectedSlot = _selectedIndex >= 0 ? Slots.FirstOrDefault(s => !s.IsBack && s.Index == _selectedIndex) : null;
        _suppressSelection = false;
    }

    /// <summary>Case « Retour » de la grille d'édition, aux couleurs du thème courant (plus de gris sombre fixe, AUDIT-3 3.2).</summary>
    static TileFaceData BackFace() => new()
    {
        Label = Loc.T("Retour"), Symbol = SymbolRegular.ArrowLeft24, HasSymbol = true,
        Foreground = Theme.B(Theme.Current.Text), LabelBrush = Theme.B(Theme.Current.Text), Background = Theme.B(Theme.SurfaceHi),
    };

    /// <summary>Recharge la liste des écrans (branchement, débranchement).</summary>
    public void RefreshDevices()
    {
        _refreshingLists = true;
        var (choices, selected) = ScreenChoice.Build(_doc.Config, _displays.All(), Loc.T("Automatique (écran secondaire)"));
        Screens.Clear();
        foreach (var s in choices) Screens.Add(s);
        var (text, connected) = _displays.Describe(_doc.Config);
        DeviceText = text; DeviceConnected = connected;
        SelectedScreen = selected;
        _refreshingLists = false;
    }
}
