using System;
using System.Windows.Input;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

public sealed partial class CatalogItemViewModel : ObservableObject
{
    /// <summary>Action du catalogue représentée.</summary>
    public CatalogAction Action { get; }
    /// <summary>Icône Fluent de l'action.</summary>
    public SymbolRegular Symbol { get; }
    /// <summary>Couleur de la pastille (celle du bouton créé).</summary>
    public Brush Color { get; }
    /// <summary>Nom affiché.</summary>
    public string Name => Action.Name;
    /// <summary>Description courte affichée sous le nom.</summary>
    public string Description => Action.Description;
    /// <summary>Catégorie d'origine (affichée dans les sections Favoris et Récents).</summary>
    public string Category => Action.Category;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FavoriteGlyph), nameof(FavoriteName))] bool _isFavorite;
    /// <summary>Étoile pleine ou vide selon l'état favori.</summary>
    public SymbolRegular FavoriteGlyph => IsFavorite ? SymbolRegular.Star24 : SymbolRegular.StarOff24;
    /// <summary>Nom accessible du bouton favori, qui dit ce que fait le prochain appui.</summary>
    public string FavoriteName => IsFavorite ? Loc.F($"Retirer {Name} des favoris") : Loc.F($"Ajouter {Name} aux favoris");
    /// <summary>Ligne sous le nom : la description, précédée de la catégorie dans les résultats d'une recherche (toutes catégories mêlées).</summary>
    public string Subtitle { get; }
    /// <summary>État de l'intégration visée (« Non connectée », « Désactivée »), ou null.</summary>
    public string? Status { get; }
    /// <summary>true si un état d'intégration est affiché.</summary>
    public bool HasStatus => Status != null;
    /// <summary>Nom accessible de la ligne : nom, description et état éventuel.</summary>
    public string AutomationName => Status == null ? $"{Name} — {Description}" : Loc.F($"{Name} — {Description} (intégration {Status.ToLowerInvariant()})");
    /// <summary>Ajoute ou retire l'action des favoris.</summary>
    public ICommand ToggleFavoriteCommand { get; }
    /// <summary>Choisit l'action (toucher d'une ligne du panneau d'actions du deck) : le propriétaire la pose dans la case visée.</summary>
    public ICommand AddCommand { get; }

    /// <summary>Ligne du catalogue.</summary>
    /// <param name="action">Action représentée.</param>
    /// <param name="favorite">État favori initial.</param>
    /// <param name="toggle">Appelé par l'étoile : le catalogue met à jour les favoris du document.</param>
    /// <param name="choose">Appelé au toucher de la ligne (panneau d'actions du deck) ; null si la ligne n'est pas touchable.</param>
    /// <param name="status">État de l'intégration visée, ou null.</param>
    /// <param name="showCategory">true dans les résultats d'une recherche : la catégorie précède la description.</param>
    public CatalogItemViewModel(CatalogAction action, bool favorite, Action<CatalogItemViewModel> toggle, Action<CatalogItemViewModel>? choose = null, string? status = null, bool showCategory = false)
    {
        Status = status;
        Subtitle = showCategory ? $"{action.Category} · {action.Description}" : action.Description;
        AddCommand = new RelayCommand(() => choose?.Invoke(this));
        Action = action;
        _isFavorite = favorite;
        Symbol = IconCatalog.TryResolve(action.Icon, out var s) ? s : SymbolRegular.Apps24;
        Color = Theme.TryBrush(action.Color, out var b) ? b : Theme.B(Theme.SurfaceHi);
        ToggleFavoriteCommand = new RelayCommand(() => toggle(this));
    }
}

/// <summary>Catégorie du catalogue (ou favoris, récentes, résultats), présentée comme une tuile qui s'ouvre.</summary>
public sealed class CatalogSectionViewModel
{
    /// <summary>Nom de la catégorie (ou « Favoris », « Récents », « Résultats »).</summary>
    public string Title { get; }
    /// <summary>Icône de la section.</summary>
    public SymbolRegular Symbol { get; }
    /// <summary>Actions de la section.</summary>
    public ObservableCollection<CatalogItemViewModel> Items { get; } = new();
    /// <summary>Rubriques contenues (intégrations non activées) ; vide pour une rubrique ordinaire.</summary>
    public ObservableCollection<CatalogSectionViewModel> Groups { get; } = new();
    /// <summary>Nombre d'actions (ou d'intégrations pour un regroupement), dit par les lecteurs d'écran.</summary>
    public string CountText => Groups.Count > 0 ? Groups.Count == 1 ? Loc.T("1 intégration") : Loc.F($"{Groups.Count} intégrations") : Items.Count == 1 ? Loc.T("1 action") : Loc.F($"{Items.Count} actions");
    /// <summary>Nom accessible de l'en-tête : titre et nombre d'actions.</summary>
    public string AutomationName => $"{Title}, {CountText}";

    /// <summary>Couleur de la pastille d'une tuile de catégorie : celle de sa première action.</summary>
    public Brush Color => Items.FirstOrDefault()?.Color ?? Theme.B("#334155");

    /// <summary>Section vide ; ses actions s'ajoutent ensuite.</summary>
    public CatalogSectionViewModel(string title, SymbolRegular symbol) { Title = title; Symbol = symbol; }
}

/// <summary>Catalogue d'actions : récents, favoris, catégories, intégrations non activées à part, et recherche instantanée.</summary>
public sealed partial class CatalogViewModel : ObservableObject
{
    static string FavoritesTitle => Loc.T("Favoris");
    static string RecentsTitle => Loc.T("Récemment utilisées");
    static string InactiveTitle => Loc.T("Intégrations non activées");

    /// <summary>Nombre d'actions récentes affichées : la section reste courte, les catégories restent visibles dessous.</summary>
    public const int ShownRecents = 3;

    readonly DeckDocument _doc;

    /// <summary>Action choisie au toucher dans le panneau d'actions du deck ; branchée par l'éditeur.</summary>
    public Action<CatalogAction>? Choose { get; set; }

    /// <summary>Sections affichées : récents, favoris, catégories puis intégrations non activées, ou résultats de recherche.</summary>
    public ObservableCollection<CatalogSectionViewModel> Sections { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSearching))] string _search = "";
    [ObservableProperty] bool _hasResults = true;
    [ObservableProperty] string _resultsText = "";

    /// <summary>true pendant une recherche (une seule section de résultats).</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(Search);

    // ---------- présentation : accueil (récentes, tuiles de catégories), une catégorie ouverte, ou résultats ----------

    /// <summary>Titres des catégories ouvertes, la dernière est affichée ; par titre, car les sections sont recréées à chaque rafraîchissement.</summary>
    readonly List<string> _trail = new();

    /// <summary>Catégorie ouverte, ou null à l'accueil du catalogue.</summary>
    public CatalogSectionViewModel? OpenSection { get; private set; }
    /// <summary>true si une catégorie est ouverte (hors recherche).</summary>
    public bool IsSectionOpen => OpenSection != null && !IsSearching;
    /// <summary>true à l'accueil du catalogue : actions récentes et tuiles de catégories.</summary>
    public bool IsHome => OpenSection == null && !IsSearching;
    /// <summary>Actions récentes de l'accueil.</summary>
    public IReadOnlyList<CatalogItemViewModel> Recents => Sections.FirstOrDefault(s => s.Title == RecentsTitle)?.Items ?? (IReadOnlyList<CatalogItemViewModel>)[];
    /// <summary>true s'il y a des actions récentes.</summary>
    public bool HasRecents => IsHome && Recents.Count > 0;
    /// <summary>Tuiles : catégories à l'accueil, ou intégrations du regroupement ouvert.</summary>
    public IReadOnlyList<CatalogSectionViewModel> Categories => IsSearching ? [] : OpenSection is { } open ? open.Groups : Sections.Where(s => s.Title != RecentsTitle).ToList();
    /// <summary>Lignes d'actions : résultats d'une recherche ou contenu de la catégorie ouverte.</summary>
    public IReadOnlyList<CatalogItemViewModel> ShownItems => IsSearching ? Sections.LastOrDefault()?.Items ?? (IReadOnlyList<CatalogItemViewModel>)[] : OpenSection?.Items ?? (IReadOnlyList<CatalogItemViewModel>)[];

    /// <summary>Ouvre une catégorie (toucher de sa tuile).</summary>
    [RelayCommand] void Open(CatalogSectionViewModel section) { _trail.Add(section.Title); RefreshView(); }

    /// <summary>Revient au niveau précédent.</summary>
    [RelayCommand] void Back() { if (_trail.Count > 0) _trail.RemoveAt(_trail.Count - 1); RefreshView(); }

    /// <summary>Revient à l'accueil du catalogue, recherche effacée (autre case choisie, action posée).</summary>
    public void Home()
    {
        if (_trail.Count == 0 && Search.Length == 0) return;
        _trail.Clear();
        if (Search.Length > 0) Search = ""; else RefreshView();
    }

    void RefreshView()
    {
        OpenSection = null;
        IEnumerable<CatalogSectionViewModel> level = Sections;
        foreach (var title in _trail)
            if (level.FirstOrDefault(s => s.Title == title) is { } next) { OpenSection = next; level = next.Groups; } else break;
        foreach (var name in new[] { nameof(OpenSection), nameof(IsSectionOpen), nameof(IsHome), nameof(Recents), nameof(HasRecents), nameof(Categories), nameof(ShownItems) }) OnPropertyChanged(name);
    }

    readonly Func<CatalogAction, string?>? _status;
    readonly Func<string, bool>? _inactive;

    /// <summary>Titre de la section des résultats d'une recherche, triés par pertinence.</summary>
    public static string ResultsTitle => Loc.T("Meilleurs résultats");

    /// <summary>
    /// Catalogue de l'éditeur ; les favoris et récents sont lus dans le document. <paramref name="status"/> : état de l'intégration visée par une entrée
    /// (« Non connectée »), affiché sur sa ligne ; <paramref name="inactive"/> : vrai pour la catégorie d'une intégration non activée.
    /// </summary>
    public CatalogViewModel(DeckDocument doc, Func<CatalogAction, string?>? status = null, Func<string, bool>? inactive = null)
    {
        _inactive = inactive;
        _status = status;
        _doc = doc;
        Refresh();
    }

    partial void OnSearchChanged(string value) => Refresh();

    [RelayCommand] void ClearSearch() => Search = "";

    /// <summary>Ligne affichée pour cette action, ou null.</summary>
    public CatalogItemViewModel? FindItem(string id) =>
        Sections.Concat(Sections.SelectMany(s => s.Groups)).SelectMany(s => s.Items).FirstOrDefault(i => i.Action.Id == id);

    /// <summary>Reconstruit les sections (favoris, récents ou recherche modifiés).</summary>
    public void Refresh()
    {
        Sections.Clear();
        var cfg = _doc.Config;
        var matches = ActionCatalog.Search(Search).ToList();
        bool searching = IsSearching;

        CatalogItemViewModel Make(CatalogAction a) => new(a, cfg.Favorites.Contains(a.Id), Toggle, item => Choose?.Invoke(item.Action), _status?.Invoke(a));

        if (!searching)
        {
            var recents = cfg.Recents.Select(ActionCatalog.Find).Where(a => a != null).Select(a => a!).Take(ShownRecents).ToList();
            if (recents.Count > 0) AddSection(RecentsTitle, SymbolRegular.History24, recents.Select(Make));
        }

        var favs = cfg.Favorites.Select(ActionCatalog.Find).Where(a => a != null && matches.Contains(a!)).Select(a => a!).ToList();
        if (favs.Count > 0) AddSection(FavoritesTitle, SymbolRegular.Star24, favs.Select(Make));

        if (searching)
        {
            // Recherche : une seule liste, les plus pertinents d'abord, quelle que soit leur catégorie (AUDIT-3 2.4)
            if (matches.Count > 0)
                AddSection(ResultsTitle, SymbolRegular.Search24,
                    matches.Select(a => new CatalogItemViewModel(a, cfg.Favorites.Contains(a.Id), Toggle, item => Choose?.Invoke(item.Action), _status?.Invoke(a), showCategory: true)));
        }
        else
        {
            var inactive = new List<CatalogSectionViewModel>();
            foreach (var cat in ActionCatalog.Categories)
            {
                var items = matches.Where(a => a.Category == cat).Select(Make).ToList();
                if (items.Count == 0) continue;
                var icon = IconCatalog.TryResolve(ActionCatalog.CategoryIcons.GetValueOrDefault(cat, "Apps24"), out var s) ? s : SymbolRegular.Apps24;
                if (_inactive?.Invoke(cat) == true) inactive.Add(NewSection(cat, icon, items));
                else AddSection(cat, icon, items);
            }
            // Rien à y faire tant qu'elles ne sont pas activées : une seule ligne, en bas
            if (inactive.Count > 0)
            {
                var group = NewSection(InactiveTitle, SymbolRegular.PlugDisconnected24, []);
                foreach (var section in inactive) group.Groups.Add(section);
                Sections.Add(group);
            }
        }

        HasResults = Sections.Count > 0;
        ResultsText = !searching ? "" : matches.Count == 0 ? Loc.F($"Aucune action ne correspond à « {Search.Trim()} »")
            : matches.Count == 1 ? Loc.T("1 action trouvée") : Loc.F($"{matches.Count} actions trouvées");
        RefreshView();
    }

    void AddSection(string title, SymbolRegular icon, IEnumerable<CatalogItemViewModel> items) => Sections.Add(NewSection(title, icon, items));

    static CatalogSectionViewModel NewSection(string title, SymbolRegular icon, IEnumerable<CatalogItemViewModel> items)
    {
        var section = new CatalogSectionViewModel(title, icon);
        foreach (var i in items) section.Items.Add(i);
        return section;
    }

    void Toggle(CatalogItemViewModel item) => _doc.ToggleFavorite(item.Action.Id);
}
