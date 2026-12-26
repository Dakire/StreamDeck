using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Actions;
using StreamDak.Integrations;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>État du deck affiché en plein écran : profil, page, dossier, sous-page, mode édition tactile et menu.</summary>
public partial class MainViewModel : ObservableObject, INavigator, IDisposable
{
    /// <summary>Case de la vue courante : un bouton de la grille, un emplacement vide ou la flèche « retour » d'un dossier.</summary>
    readonly record struct ViewItem(DeckButton? Button, int ListIndex, bool IsBack);

    /// <summary>Délai avant d'afficher l'indicateur « en cours » : une action instantanée ne clignote pas.</summary>
    public static readonly TimeSpan RunningDelay = TimeSpan.FromMilliseconds(250);

    readonly IShell _shell;
    readonly DeckDocument _doc;
    readonly ActionEngine _engine;
    readonly AppOptions _options;
    readonly GridState _grid;
    readonly IAppWindows _windows;
    readonly ConfigPersistence _persistence;
    readonly IntegrationManager _integrations;
    readonly WidgetRegistry _widgets;
    readonly NotificationProviders _notifications;
    readonly UpdateService _updates;

    /// <summary>true si une version plus récente existe : un point d'accent discret sur le bouton de menu.</summary>
    public bool UpdateAvailable => _updates.HasUpdate;

    /// <summary>Info-bulle du bouton de menu (« Menu » ou « Menu · version 1.4.0 disponible »).</summary>
    public string MenuTooltip => _updates.HasUpdate ? Loc.F($"Menu · version {_updates.NewVersionText} disponible") : Loc.T("Menu");
    readonly LiveWidgetTracker _live = new();
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    bool _integrationRefreshPending;
    readonly object _refreshGate = new();
    // Filet de sécurité seulement : le changement de programme au premier plan arrive par un événement Windows (IWindowService.ForegroundChanged)
    readonly DispatcherTimer _appTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(1) };   // horloges et minuteurs visibles
    string _lastMinute = "";
    readonly List<int> _folder = new();     // chemin de dossiers ouverts
    string? _autoProfile;                   // profil imposé par l'application au premier plan (non enregistré)
    string? _lastForeground;
    string? _lastActive;
    (int Monitor, string? Device, bool Fullscreen, bool OnTop) _lastPlacement;
    int _page, _previousPage;
    int _sub;        // sous-page courante quand une page dépasse la capacité de la grille
    int _capacity = 1;
    double _w, _h;            // zone de la grille (largeur de la fenêtre moins les panneaux d'édition)
    double _rawW, _rawH;      // taille de la zone de contenu de la fenêtre
    readonly Func<IEditorShell, EditorViewModel> _editorFactory;
    bool _profileMenu;

    /// <summary>Cases de la grille affichée : <see cref="DeckTileViewModel"/>, <see cref="AddTileViewModel"/> ou <see cref="SpacerTileViewModel"/>.</summary>
    public ObservableCollection<object> Tiles { get; } = new();
    /// <summary>Onglets des pages du profil affiché.</summary>
    public ObservableCollection<TabViewModel> Tabs { get; } = new();
    /// <summary>Entrées du menu : <see cref="MenuEntryViewModel"/> ou <see cref="MenuSeparatorViewModel"/>.</summary>
    public ObservableCollection<object> MenuEntries { get; } = new();

    [ObservableProperty] LayoutMetrics l = LayoutMetrics.Initial;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BrandText))] bool isEdit;
    [ObservableProperty] bool menuOpen;
    /// <summary>Total des notifications non lues de toutes les pages web de tous les profils (pages exclues ou sans badge ignorées, « 99+ » à l'affichage).</summary>
    [ObservableProperty] int totalUnread;
    [ObservableProperty] Brush rootBackground = Brushes.Transparent;
    [ObservableProperty] bool isFullscreen;
    [ObservableProperty] bool hasSubs;
    [ObservableProperty] string subText = "";
    [ObservableProperty] bool inFolder;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BrandText))] string pathText = "";

    /// <summary>Barre d'état (message, bouton, délai d'effacement) ; les propriétés ci-dessous la relaient pour les liaisons de la fenêtre.</summary>
    public StatusBarViewModel StatusBar { get; }
    /// <summary>Message de la barre d'état, ou null.</summary>
    public string? Status => StatusBar.Status;
    /// <summary>Texte du bouton du message (« Annuler »), ou null.</summary>
    public string? StatusActionText => StatusBar.StatusActionText;
    /// <summary>true si le message est une erreur ou un avertissement.</summary>
    public bool StatusIsError => StatusBar.StatusIsError;
    /// <summary>true si un message est affiché dans la barre d'état.</summary>
    public bool HasStatus => StatusBar.HasStatus;
    /// <summary>true si le message propose un bouton (« Annuler » après une création).</summary>
    public bool HasStatusAction => StatusBar.HasStatusAction;
    /// <summary>true si la barre d'état porte au moins un bouton touchable.</summary>
    public bool HasStatusButtons => StatusBar.HasStatusButtons;
    /// <summary>Ferme le message.</summary>
    public System.Windows.Input.ICommand DismissStatusCommand => StatusBar.DismissStatusCommand;
    /// <summary>Exécute le bouton du message.</summary>
    public System.Windows.Input.ICommand RunStatusActionCommand => StatusBar.RunStatusActionCommand;

    /// <summary>
    /// Annonce un état aux lecteurs d'écran (message de la barre d'état, résultat d'une action) : MainWindow la transmet à UI Automation
    /// (<c>RaiseNotificationEvent</c>), car un simple <c>LiveSetting</c> sur un Border sans peer n'est jamais annoncé. Le texte est annoncé, pas affiché.
    /// </summary>
    public event Action<string, bool>? Announced;

    /// <summary>Annonce <paramref name="text"/> ; <paramref name="urgent"/> pour une erreur (interrompt l'annonce en cours).</summary>
    public void Announce(string text, bool urgent = false) => Announced?.Invoke(text, urgent);
    /// <summary>Texte de la barre du haut : mode, profil et chemin des dossiers ouverts.</summary>
    public string BrandText => (IsEdit ? Loc.T("StreamDak  ·  Mode édition") : "StreamDak")
        + (ProfileCount > 1 ? "  ·  " + CurrentProfile.Name : "") + (PathText.Length > 0 ? "  ›  " + PathText : "");

    // ---------- barre du haut et dock ----------

    /// <summary>Profil affiché (pastille de la barre du haut) ; « auto » s'il est imposé par l'application au premier plan.</summary>
    public string ProfileName => CurrentProfile.Name;
    /// <summary>true si le profil affiché vient de l'application au premier plan (non enregistré).</summary>
    public bool IsAutoProfile => _autoProfile != null;
    /// <summary>true s'il y a plusieurs profils (la pastille de profil est alors utile).</summary>
    public bool HasProfiles => ProfileCount > 1;
    /// <summary>true en mode --simulate (badge « Simulation »).</summary>
    public bool IsSimulated => _options.Simulate;
    /// <summary>Points des sous-pages (indicateur du dock).</summary>
    public ObservableCollection<PageDotViewModel> Dots { get; } = new();

    /// <summary>La vue a changé de page, de sous-page ou de dossier (+1 vers l'avant, -1 vers l'arrière) : la fenêtre anime l'entrée de la grille.</summary>
    public event Action<int>? Navigated;
    /// <summary>Un dossier s'ouvre (1) ou se referme (-1) : la fenêtre joue une courte animation de zoom.</summary>
    public event Action<int>? FolderNavigated;

    /// <summary>true si la page affichée (ou celle qu'on s'apprête à afficher) est une page web plein cadre : son cadre WebView2 ne doit pas être animé.</summary>
    public bool ShowsWebPage => CurrentPage.IsWeb || CurrentPage.Buttons.Any(b => b.Widget == WidgetTypes.Web);
    int _shownPage = -1, _shownSub, _shownDepth;
    string _shownProfile = "";
    /// <summary>Configuration courante (placement de la fenêtre).</summary>
    public DeckConfig Config => _doc.Config;
    int ProfileCount => _doc.Config.Profiles.Count;

    /// <summary>Deck sur le document partagé ; <paramref name="shell"/> fournit le placement Win32.</summary>
    public MainViewModel(IShell shell, DeckDocument doc, ActionEngine engine, AppOptions options, StartupResult startup,
        GridState grid, IAppWindows windows, ConfigPersistence persistence, IntegrationManager integrations,
        Func<IEditorShell, EditorViewModel> editorFactory, WidgetRegistry widgets, NotificationProviders notifications, UpdateService updates,
        StreamDak.Hotkeys.GlobalHotkeyRegistry hotkeys, ToggleStateStore toggles)
    {
        _toggles = toggles;
        StatusBar = new StatusBarViewModel(Announce);
        StatusBar.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);   // mêmes noms que les propriétés relayées
        _sheetMenu = new SheetMenu(MenuEntries, () => MenuOpen = false);
        _updates = updates;
        _hotkeys = hotkeys;
        updates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(UpdateService.HasUpdate) or nameof(UpdateService.NewVersionText))
            {
                OnPropertyChanged(nameof(UpdateAvailable));
                OnPropertyChanged(nameof(MenuTooltip));
            }
        };
        _notifications = notifications;
        _editorFactory = editorFactory;
        _widgets = widgets;
        Tiles.CollectionChanged += (_, _) => _live.ReleaseMissing(Tiles);
        _integrations = integrations;
        _shell = shell;
        _doc = doc;
        _engine = engine;
        _options = options;
        _grid = grid;
        _windows = windows;
        _persistence = persistence;
        ApplyBackground();
        // Changement de thème (rare) : toutes les tuiles sont recréées, y compris la case « retour » dont la face est fixe
        Theme.Changed += OnThemeChanged;
        _doc.Changed += OnDocumentChanged;
        Notifier.Posted += OnNotice;
        _lastActive = _doc.Config.ActiveProfile;
        _lastPlacement = (_doc.Config.Monitor, _doc.Config.MonitorDevice, _doc.Config.Fullscreen, _doc.Config.AlwaysOnTop);
        _appTimer.Tick += (_, _) =>
        {
            if (_autoProfile != null || _doc.Config.Profiles.Any(p => p.AppMatch != null)) LongTask.Run(Loc.T("Profil par application"), PollForeground);
        };
        _appTimer.Start();
        _engine.Context.Platform.Windows.ForegroundChanged += OnForegroundChanged;
        _liveTimer.Tick += (_, _) => LongTask.Run(Loc.T("Rafraîchissement des valeurs"), RefreshLive);
        _engine.Context.Countdowns.Finished += OnCountdownFinished;
        _engine.Context.Countdowns.Changed += OnCountdownChanged;
        _integrations.ValuesChanged += OnIntegrationValues;
        _integrations.StateChanged += OnIntegrationState;
        UpdateTotalUnread();
        _hotkeys.Pressed += OnHotkeyPressed;
        SyncHotkeys();
        if (startup.Message != null) SetStatus(startup.Message, error: false);
        _firstRun = startup.FirstRun;
    }

    void OnIntegrationValues(IReadOnlyCollection<string> _) => QueueIntegrationRefresh();
    void OnIntegrationState(StreamDak.Integrations.IIntegration _) => QueueIntegrationRefresh();

    void OnThemeChanged() { ApplyBackground(); TileFaceData.ClearCache(); Tiles.Clear(); _tileKeys.Clear(); Rebuild(); }

    /// <summary>
    /// Se désabonne des événements statiques et partagés (thème, messages, document, raccourcis, intégrations) : un deck fermé n'est plus reconstruit
    /// ni gardé en mémoire par eux (AUDIT-3 6.3). Appelé à la fermeture de la fenêtre.
    /// </summary>
    public void Dispose()
    {
        Theme.Changed -= OnThemeChanged;
        Notifier.Posted -= OnNotice;
        _doc.Changed -= OnDocumentChanged;
        _hotkeys.Pressed -= OnHotkeyPressed;
        _engine.Context.Platform.Windows.ForegroundChanged -= OnForegroundChanged;
        _engine.Context.Countdowns.Finished -= OnCountdownFinished;
        _engine.Context.Countdowns.Changed -= OnCountdownChanged;
        _integrations.ValuesChanged -= OnIntegrationValues;
        _integrations.StateChanged -= OnIntegrationState;
        _appTimer.Stop();
        _liveTimer.Stop();
        GC.SuppressFinalize(this);
    }

    /// <summary>Appelé par la fenêtre à chaque changement de taille de la zone de contenu.</summary>
    public void Resize(double width, double height)
    {
        _rawW = width; _rawH = height;
        ApplyPanelWidths();
        Rebuild();
    }

    // ---------- état partagé ----------

    DeckProfile CurrentProfile => _doc.FindProfile(_autoProfile ?? _doc.Config.ActiveProfile) ?? _doc.Config.Profiles[0];

    DeckPage CurrentPage
    {
        get
        {
            var pages = CurrentProfile.Pages;
            _page = Math.Clamp(_page, 0, pages.Count - 1);
            return pages[_page];
        }
    }

    internal Place CurrentPlace => new(CurrentProfile.Name, _page, _folder.ToArray());

    /// <summary>Grille affichée ; si le chemin de dossier n'existe plus (modification externe), retour à la racine de la page.</summary>
    List<DeckButton> CurrentList
    {
        get
        {
            _ = CurrentPage;
            var list = _doc.Container(CurrentPlace);
            if (list == null) { _folder.Clear(); list = _doc.Container(CurrentPlace)!; }
            return list;
        }
    }

    /// <summary>Mode économie : les relevés des widgets de données sont trois fois plus espacés (pris en compte à la création de la tuile).</summary>
    TimeSpan Economize(TimeSpan interval) => _doc.Config.EconomyMode ? interval * 3 : interval;

    bool _lastEconomy;

    void OnDocumentChanged(DocumentChange change) => LongTask.Run(Loc.T("Document modifié"), () => OnDocumentChangedCore(change));

    void OnDocumentChangedCore(DocumentChange change)
    {
        var cfg = _doc.Config;
        SyncHotkeys();
        if (_lastEconomy != cfg.EconomyMode)
        {
            _lastEconomy = cfg.EconomyMode;
            _integrations.SetBackground(!_active || cfg.EconomyMode);
        }
        if (_autoProfile != null && _doc.FindProfile(_autoProfile) == null) _autoProfile = null;
        if (!string.Equals(_lastActive, cfg.ActiveProfile, StringComparison.Ordinal))
        {
            _lastActive = cfg.ActiveProfile;
            _autoProfile = null;          // un choix manuel l'emporte sur l'application au premier plan
            ResetNavigation();
        }
        if ((cfg.Monitor, cfg.MonitorDevice, cfg.Fullscreen, cfg.AlwaysOnTop) != _lastPlacement)
        {
            _lastPlacement = (cfg.Monitor, cfg.MonitorDevice, cfg.Fullscreen, cfg.AlwaysOnTop);
            _shell.ReapplyPlacement();
        }
        ApplyBackground();
        OnPropertyChanged(nameof(BrandText));
        UpdateTotalUnread();   // une page web ajoutée, retirée, masquée ou réglée, dans n'importe quel profil
        Rebuild(navigation: !change.InPlace);   // un bouton modifié sur place ne change ni les pages ni les onglets
    }

    void OnNotice(Notice n)
    {
        // Notifier est statique : un message posté depuis un autre thread (import, tâche de fond) ne doit pas toucher la barre d'état ni les annonces ailleurs que sur le thread d'interface
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess()) { dispatcher.BeginInvoke(() => OnNotice(n)); return; }
        if (n.Kind is NoticeKind.Error or NoticeKind.Warning) SetStatus(n.Message);
        else SetStatus(n.Message, error: false, n.ActionText, n.Action);
    }

    void ApplyBackground()
    {
        // Couleur par défaut : fond nuancé du thème (lueur en haut) ; couleur personnalisée : fond uni
        var backdrop = Application.Current.Resources["DeckBackdrop"] as Brush ?? Brushes.Transparent;
        if (string.Equals(_doc.Config.Background, Theme.DefaultBackground, StringComparison.OrdinalIgnoreCase)) { RootBackground = backdrop; return; }
        RootBackground = Theme.TryBrush(_doc.Config.Background, out var b) ? b : backdrop;   // couleur invalide : fond du thème
    }

    /// <summary>Message de la barre d'état (voir <see cref="StatusBarViewModel.Set"/>).</summary>
    void SetStatus(string? text, bool error = true, string? actionText = null, Action? action = null) => StatusBar.Set(text, error, actionText, action);

    void ResetNavigation()
    {
        _page = 0; _previousPage = 0; _sub = 0;
        _folder.Clear();
    }

    // ---------- profil lié à l'application au premier plan ----------

    /// <summary>Événement du système : ramené sur le thread d'interface (levé sur le pool, nom déjà résolu hors de ce thread).</summary>
    void OnForegroundChanged(string? name)
    {
        if (!_active) return;   // deck masqué : PollForeground rattrape au retour
        _ui.BeginInvoke(DispatcherPriority.Background, () => LongTask.Run(Loc.T("Profil par application"), PollForeground));
    }

    void PollForeground()
    {
        var profiles = _doc.Config.Profiles;
        if (!profiles.Any(p => p.AppMatch != null))
        {
            if (_autoProfile != null) { _autoProfile = null; ResetNavigation(); Rebuild(); }
            return;
        }
        var fg = _engine.Context.Platform.Windows.ForegroundProcessName();
        if (fg == null || string.Equals(fg, _lastForeground, StringComparison.OrdinalIgnoreCase)) return;
        _lastForeground = fg;

        var match = profiles.FirstOrDefault(p => string.Equals(p.AppMatch, fg, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            if (!match.Name.Equals(CurrentProfile.Name, StringComparison.Ordinal))
            {
                _autoProfile = match.Name;
                ResetNavigation();
                Rebuild();
            }
        }
        else if (_autoProfile != null)
        {
            _autoProfile = null;      // l'application a perdu le premier plan : retour au profil choisi
            ResetNavigation();
            Rebuild();
        }
    }

    // ---------- navigation ----------

    void INavigator.GoToPage(string name) => NavigateTo(name);
    void INavigator.SwitchProfile(string name) => SwitchProfile(name);

    void NavigateTo(string name)
    {
        var pages = CurrentProfile.Pages;
        int idx = name.Equals(PageTargets.Home, StringComparison.OrdinalIgnoreCase) ? 0
            : name.Equals(PageTargets.Back, StringComparison.OrdinalIgnoreCase) ? Math.Min(_previousPage, pages.Count - 1)
            : pages.FindIndex(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) { SetStatus(Loc.F($"Page introuvable : {name}")); return; }
        GoTo(idx);
    }

    void GoTo(int idx)
    {
        if (idx == _page && _folder.Count == 0) return;
        if (idx != _page) _previousPage = _page;
        _page = idx;
        _sub = 0;
        _folder.Clear();
        Rebuild();
    }

    void SwitchProfile(string name)
    {
        var p = _doc.FindProfile(name);
        if (p == null) { SetStatus(Loc.F($"Profil introuvable : {name}")); return; }
        _autoProfile = null;
        if (!_doc.SetActiveProfile(p.Name)) { ResetNavigation(); Rebuild(); }   // déjà actif : retour à l'accueil du profil
    }

    void EnterFolder(int listIndex)
    {
        FolderNavigated?.Invoke(1);
        _folder.Add(listIndex);
        _sub = 0;
        Rebuild();
    }

    void FolderUp()
    {
        if (_folder.Count == 0) return;
        FolderNavigated?.Invoke(-1);
        _folder.RemoveAt(_folder.Count - 1);
        _sub = 0;
        Rebuild();
    }

    // ---------- état d'affichage ----------

    List<ViewItem> BuildView()
    {
        var items = new List<ViewItem>();
        if (_folder.Count > 0) items.Add(new ViewItem(null, -1, true));
        var list = CurrentList;
        for (int i = 0; i < list.Count; i++)
            items.Add(new ViewItem(list[i].Blank ? null : list[i], i, false));
        return items;
    }

    int SubPages(int itemCount) =>
        Math.Max(1, (int)Math.Ceiling((itemCount + (IsEdit ? 1 : 0)) / (double)_capacity));

    void Rebuild(bool navigation = true) => LongTask.Run(Loc.T("Reconstruction de la grille"), () => RebuildCore(navigation));

    void RebuildCore(bool navigation)
    {
        if (_w < 50 || _h < 50 || _doc.Config.Profiles.Count == 0) return;

        var profile = CurrentProfile;
        // Réglages du déplacement au toucher et du délai des pages web (ADR 0033, 0034)
        LiftDragEnabled = !_doc.Config.LiftDragDisabled;
        SwipeEnabled = !_doc.Config.SwipePagesDisabled;
        LiftDelayMs = ThemeOverrideKeys.LiftDelay(_doc.Config);
        foreach (var web in Tiles.OfType<WebWidgetViewModel>()) web.IdleExit = ThemeOverrideKeys.WebIdle(_doc.Config);
        // Mode édition : les panneaux prennent de la largeur, mais la grille garde le nombre de cases qu'elle a en usage normal
        var (cols, rows) = LayoutMetrics.GridSize(_rawW, _rawH, _doc.Config, profile.Columns, profile.Rows);
        var m = LayoutMetrics.Compute(_w, _h, _doc.Config, cols, rows);
        _capacity = m.Columns * m.Rows;
        _grid.Auto = LayoutMetrics.GridSize(_rawW, _rawH, _doc.Config);
        L = m;

        // Changement de profil, de page, de dossier ou de sous-page : aucune page web ne reste active (ADR 0032)
        string navPlace = $"{CurrentProfile.Name}|{_page}|{string.Join('/', _folder)}|{_sub}";
        if (navPlace != _lastWhere) { _lastWhere = navPlace; EndWebInteractions(); }

        var view = BuildView();
        int subs = _folder.Count == 0 && CurrentPage.IsWeb ? 1 : SubPages(view.Count);   // une page web n'a ni sous-pages ni grille
        _sub = Math.Clamp(_sub, 0, subs - 1);
        HasSubs = subs > 1;
        SubText = $"{_sub + 1} / {subs}";
        if (Dots.Count != subs || Dots.Where((d, i) => d.IsActive != (i == _sub)).Any())
        {
            Dots.Clear();
            for (int i = 0; i < subs; i++)
            {
                int target = i;
                Dots.Add(new PageDotViewModel { IsActive = i == _sub, Text = Loc.F($"Sous-page {i + 1} sur {subs}"), Command = new RelayCommand(() => { _sub = target; Rebuild(); }) });
            }
        }
        // Transition : seulement quand l'emplacement affiché change, jamais pour une simple mise à jour de contenu
        var where = (Profile: profile.Name, Page: _page, Sub: _sub, Depth: _folder.Count);
        if (_shownPage >= 0 && (where.Profile != _shownProfile || where.Page != _shownPage || where.Sub != _shownSub || where.Depth != _shownDepth))
        {
            int dir = where.Profile != _shownProfile ? 1
                : where.Page != _shownPage ? Math.Sign(where.Page - _shownPage)
                : where.Depth != _shownDepth ? Math.Sign(where.Depth - _shownDepth)
                : Math.Sign(where.Sub - _shownSub);
            Navigated?.Invoke(dir == 0 ? 1 : dir);
        }
        (_shownProfile, _shownPage, _shownSub, _shownDepth) = where;
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(IsAutoProfile));
        OnPropertyChanged(nameof(HasProfiles));
        InFolder = _folder.Count > 0;
        PathText = BuildPath();

        if (Editor != null && !Editor.Place.Equals(CurrentPlace)) Editor.GoTo(CurrentPlace, -1);   // autre page ou dossier : plus de sélection
        BuildTiles(view);
        if (navigation) BuildTabs();
        else MarkActiveTab();
    }

    string BuildPath()
    {
        if (_folder.Count == 0) return "";
        var names = new List<string> { CurrentPage.Name };   // « Page › Dossier › Sous-dossier » : on sait toujours où l'on est (AUDIT-3 1.6)
        var place = new Place(CurrentProfile.Name, _page);
        foreach (var i in _folder)
        {
            place = place.Enter(i);
            names.Add(_doc.FolderAt(place)?.Label ?? "?");
        }
        return string.Join(" › ", names);
    }

    /// <summary>
    /// Identité d'une case : tant qu'elle ne change pas, la tuile existante est gardée et seule sa face est recalculée.
    /// Le bouton est comparé par référence (le document modifie les boutons en place) ; le titre et le dossier font partie
    /// de la clé car ils fixent le nom de la tuile et sa commande.
    /// </summary>
    readonly record struct TileKey(string Kind, Place Place, int Index, DeckButton? Button, string? Label, bool IsFolder, bool IsEdit,
        int Slot = -1, int Cols = 1, int Rows = 1, string? Options = null);

    readonly List<TileKey> _tileKeys = new();

    /// <summary>Emprise d'une page web : « toute la grille » (la grille ramène l'emprise à ses colonnes et à ses lignes).</summary>
    const int WholeGrid = 64;

    /// <summary>
    /// Page web : une seule tuile, le widget web, sur toute la grille (100 % de la largeur et de la hauteur de l'espace central).
    /// Tant que la page et son adresse ne changent pas, la tuile (donc le cadre WebView2 et la page chargée) est gardée.
    /// </summary>
    void BuildWebPageTile(DeckPage page)
    {
        var key = new TileKey("webpage", CurrentPlace, -1, null, page.Name, false, IsEdit, Options: page.Url);
        if (Tiles.Count != 1 || _tileKeys.Count != 1 || _tileKeys[0] != key)
        {
            Tiles.Clear();
            _tileKeys.Clear();
            Tiles.Add(CreateWebPageTile(page));
            _tileKeys.Add(key);
        }
        if (_typing && !Tiles.OfType<WebWidgetViewModel>().Any(w => w.IsTyping)) StopTyping();
        UpdateLiveTimer();
        ApplySelection();
    }

    WebWidgetViewModel CreateWebPageTile(DeckPage page)
    {
        // Bouton de passage, jamais écrit dans le document : il donne au widget web sa couleur, son adresse et son titre
        var button = new DeckButton { Label = page.Name, Widget = WidgetTypes.Web, Color = "#0E7490" };
        button.SetOption(WidgetOptionKeys.Url, page.Url);
        WidgetTypes.IsWebAddress(page.Url, out var uri);
        var web = new WebWidgetViewModel
        {
            Button = button, Edit = new RelayCommand(OpenPageMenu), AccessibleName = Loc.F($"Page web {page.Name}"), Source = uri,
            FrameKey = uri == null ? null : $"page|{CurrentProfile.Name}|{page.Name}|{uri.AbsoluteUri}",
            Suspended = MenuOpen || HasDialog,
            MissingAddressMessage = Loc.T("Cette page web n'a pas d'adresse valide : mode édition › Page › Adresse de la page web"),
            Cell = 0, ColSpan = WholeGrid, RowSpan = WholeGrid,
            ZoomPercent = page.Zoom == 0 ? WebZoom.Normal : WebZoom.Clamp(page.Zoom),
            IdleExit = ThemeOverrideKeys.WebIdle(_doc.Config),
            InputMode = IsEdit ? WebInputModes.Passive : WebInputModes.Normalize(page.WebInput),   // en édition, le cadre ne capte jamais la souris
        };
        string profileName = CurrentProfile.Name;
        int pageIndex = _page;
        web.ZoomChanged = z => _doc.UpdateSettings(c =>
        {
            if (ConfigNormalizer.FindProfile(c, profileName) is { } p && pageIndex < p.Pages.Count && p.Pages[pageIndex].IsWeb)
                p.Pages[pageIndex].Zoom = WebZoom.ForStorage(z);
        }, Loc.T("Zoom de la page web"));
        web.Face = TileFaceData.From(button);
        web.TypingRequested = on => SetTyping(on ? web : null, on);
        web.BrowserRequested = OpenInBrowser;
        web.DialogRequested = ShowDialogAsync;          // boîtes de la page et identifiants : dans le deck, jamais une fenêtre (AUDIT-3 7.1, 7.3)
        web.ExternalLaunchRequested = OpenInBrowser;    // programme autorisé et confirmé (Q3)
        return web;
    }

    void BuildTiles(List<ViewItem> view)
    {
        if (_folder.Count == 0 && CurrentPage is { IsWeb: true } webPage) { BuildWebPageTile(webPage); return; }
        // Réconciliation tuile par tuile plutôt que Clear + Add : une modification de document (titre tapé dans l'éditeur,
        // réglage) ne régénère plus les 32 conteneurs de la grille, seulement les cases qui ont réellement changé.
        var place = CurrentPlace;
        int offset = _folder.Count > 0 ? 1 : 0;
        int first = _sub * _capacity;
        int cols = Math.Max(1, L.Columns), rows = Math.Max(1, L.Rows);
        bool empty = !view.Any(v => v.Button != null);   // aucune touche : la première case invite à ajouter un bouton
        bool Occupied(int cell) => first + cell < view.Count && (view[first + cell].IsBack || view[first + cell].Button != null);
        var covered = new HashSet<int>();                 // cases recouvertes par un widget : pas de tuile
        int at = 0;                                       // position dans Tiles (une tuile par case non recouverte)
        for (int slot = 0; slot < _capacity; slot++)
        {
            if (covered.Contains(slot)) continue;
            int i = first + slot;
            TileKey key;
            Func<object> create;
            int spanCols = 1, spanRows = 1;
            if (i >= view.Count)
            {
                // Au-delà du contenu : en édition, chaque case libre propose d'ajouter un bouton
                (key, create) = FreeTile(place, i - offset, i == offset && empty);
            }
            else if (view[i].IsBack)
            {
                key = new TileKey("back", place, -1, null, null, false, false);
                create = () => new DeckTileViewModel
                {
                    Face = new TileFaceData
                    {
                        Label = Loc.T("Retour"), Symbol = SymbolRegular.ArrowLeft24, HasSymbol = true,
                        Foreground = Theme.B(Theme.Current.Text), LabelBrush = Theme.B(Theme.Current.Text), Background = Theme.B(Theme.SurfaceHi),
                    },
                    Label = Loc.T("Retour"), AccessibleName = Loc.T("Retour au dossier parent"), IsEdit = false,
                    Click = new RelayCommand(FolderUp),
                };
            }
            else if (view[i].Button == null)
            {
                (key, create) = FreeTile(place, view[i].ListIndex, i == offset && empty);
            }
            else
            {
                var def = view[i].Button!;
                int idx = view[i].ListIndex;
                bool edit = IsEdit;
                bool widget = def.Widget != null;
                string? signature = null;
                if (widget)
                {
                    var (wantCols, wantRows) = def.Span();
                    (spanCols, spanRows) = TileSpans.Effective(slot, wantCols, wantRows, cols, rows, Occupied);
                    foreach (var cell in TileSpans.Covered(slot, spanCols, spanRows, cols)) covered.Add(cell);
                    signature = WidgetSignature(def);
                }
                // Hors édition, un widget est une tuile d'affichage ; en édition, c'est une touche comme les autres (sélectionnable)
                key = new TileKey(widget && !edit ? "widget" : "button", place, idx, def, def.Label, def.IsFolder, edit, slot, spanCols, spanRows, signature);
                create = widget && !edit
                    ? () => CreateWidgetTile(def, place, idx)
                    : () => CreateButtonTile(def, edit);
            }

            // Navigation : la tuile de la même case est réutilisée pour le bouton de la nouvelle page (seule la face change, AUDIT-3 1.2)
            if (at < Tiles.Count && CanReuse(_tileKeys[at], key) && Tiles[at] is DeckTileViewModel { CanRebind: true } reused)
            {
                reused.Rebind(key.Button!);
                UpdateFace(reused);
                _tileKeys[at] = key;
                at++;
                continue;
            }
            if (at < Tiles.Count && CanReuse(_tileKeys[at], key) && key.Kind is "spacer" or "add")
            {
                _tileKeys[at] = key;   // case vide ou « + » : ses commandes retrouvent leur case à l'appui, rien d'autre à changer
                at++;
                continue;
            }
            if (at < Tiles.Count && _tileKeys[at] == key)
            {
                if (Tiles[at] is DeckTileViewModel kept && key.Kind == "button") UpdateFace(kept);   // couleur, icône, thème…
                else if (Tiles[at] is WidgetTileViewModel keptWidget) keptWidget.Face = TileFaceData.From(keptWidget.Button);
                at++;
                continue;
            }
            var item = create();
            if (item is DeckTileViewModel created && key.Kind == "button") UpdateFace(created);
            if (item is PlacedTile placed) { placed.Cell = slot; placed.ColSpan = spanCols; placed.RowSpan = spanRows; }
            // Insertion puis retrait plutôt que remplacement : remplacé, le conteneur WPF gardait un instant le gabarit de l'ancienne case (une touche) et reliait
            // ses liaisons à la nouvelle (une case vide), soit une vingtaine d'erreurs de liaison et de travail perdu par case changée de sorte (AUDIT-3 6.4).
            // Dans cet ordre, la nouvelle tuile est déjà dans la grille quand le retrait libère les widgets qui n'y sont plus.
            if (at < Tiles.Count) { Tiles.Insert(at, item); Tiles.RemoveAt(at + 1); _tileKeys[at] = key; }
            else { Tiles.Add(item); _tileKeys.Add(key); }
            at++;
        }
        while (Tiles.Count > at)
        {
            Tiles.RemoveAt(Tiles.Count - 1);
            _tileKeys.RemoveAt(_tileKeys.Count - 1);
        }
        if (_typing && !Tiles.OfType<WebWidgetViewModel>().Any(w => w.IsTyping)) StopTyping();   // la tuile en saisie a disparu (page changée)
        UpdateLiveTimer();
        ApplySelection();
        ShowDiscoveryHintOnce(view.Count(v => v.Button != null));
    }

    /// <summary>
    /// true si la tuile de l'ancienne clé peut servir pour la nouvelle sans être recréée : même sorte de case (touche, case vide, « + »), même
    /// case d'une seule cellule, même mode ; seule la case visée (page, dossier, index) ou le bouton change. Les widgets sont toujours recréés.
    /// </summary>
    static bool CanReuse(TileKey old, TileKey key) =>
        old != key && old.Kind == key.Kind && key.Kind is "button" or "spacer" or "add" && old.IsEdit == key.IsEdit
        && old.Slot == key.Slot && old.Cols == 1 && old.Rows == 1 && key.Cols == 1 && key.Rows == 1 && old.Options == null && key.Options == null;

    /// <summary>
    /// Touche de la grille. Ses commandes ne capturent pas sa case : elles la retrouvent à l'appui (<see cref="TryGetSlot"/>), ce qui permet de
    /// réutiliser la tuile pour une autre page. Hors édition, un dossier s'ouvre et un bouton s'exécute ; en édition, la touche est sélectionnée.
    /// </summary>
    DeckTileViewModel CreateButtonTile(DeckButton def, bool edit)
    {
        DeckTileViewModel? tile = null;
        tile = new DeckTileViewModel
        {
            Button = def, Label = def.Label, IsEdit = edit,
            Edit = new RelayCommand(() => { if (TryGetSlot(tile!, out var p, out var i)) OpenTileMenu(p, i); }),   // clic droit, appui long
            Click = new AsyncRelayCommand(() => ClickTileAsync(tile!), AsyncRelayCommandOptions.AllowConcurrentExecutions),
        };
        return tile;
    }

    Task ClickTileAsync(DeckTileViewModel tile)
    {
        if (!TryGetSlot(tile, out var place, out var index) || tile.Button is not { } def) return Task.CompletedTask;
        if (tile.IsEdit) { SelectTile(place, index); return Task.CompletedTask; }   // mode édition : sélectionne la touche
        if (def.IsFolder) { EnterFolder(index); return Task.CompletedTask; }
        return RunTileAsync(tile);
    }

    // ---------- exécution et retour visuel ----------

    /// <summary>Second appui ignoré sur la même touche pendant ce délai (rebond du doigt, double clic involontaire sur une bascule).</summary>
    public const int RepeatGuardMs = 150;

    /// <summary>
    /// Exécute le bouton et affiche son état sur la tuile : en cours (si l'action dure), réussi ou en erreur. Un second appui pendant l'exécution, ou moins
    /// de <see cref="RepeatGuardMs"/> ms après le premier, est ignoré : une bascule (micro Discord, coupure Sonar) ne s'inverse jamais deux fois par accident.
    /// </summary>
    public async Task RunTileAsync(DeckTileViewModel tile)
    {
        var def = tile.Button!;
        long now = Environment.TickCount64;
        if (tile.InFlight || now - tile.LastRunTick < RepeatGuardMs)
        {
            Log.Info($"Bouton « {def.Label} » : appui ignoré ({(tile.InFlight ? "exécution en cours" : "rebond")})");
            return;
        }
        tile.InFlight = true;
        tile.LastRunTick = now;
        ActionResult result;
        try
        {
            // Bascule : les actions de l'état affiché ; sans source suivie, un appui réussi passe à l'autre état (mémorisé hors de config.json)
            bool alternate = def.States != null && IsAlternate(def);
            var run = _engine.RunAsync(ToggleStates.Effective(def, alternate), this);
            if (await Task.WhenAny(run, Task.Delay(RunningDelay)) != run) tile.RunState = TileRunState.Running;
            result = await run;
        }
        finally { tile.InFlight = false; }
        if (result.Ok && def.States is { Source: null } toggle) _toggles.Set(toggle.Id, !_toggles.Get(toggle.Id));
        UpdateFace(tile);          // un minuteur vient peut-être de démarrer ou de s'arrêter
        UpdateLiveTimer();
        if (result.Outcome == ActionOutcome.Cancelled) { tile.RunState = TileRunState.Idle; return; }

        var state = result.Ok ? TileRunState.Success : TileRunState.Error;
        tile.RunState = state;
        if (!result.Ok)
        {
            var step = def.Actions.Count > 1 ? Loc.F($" (étape {result.Step + 1})") : "";
            // Récupérable : « Modifier » ouvre le bouton pour corriger ses réglages (programme, adresse, raccourci…)
            Action? fix = TryGetSlot(tile, out var place, out var index) ? () => StartEditing(place, index) : null;
            SetStatus($"{def.Label}{step} : {result.Message}", actionText: fix == null ? null : Loc.T("Modifier"), action: fix);
            Log.Warn($"Bouton « {def.Label} »{step} : {result.Outcome} — {result.Message}");
        }
        else if (result.Message != null) SetStatus(result.Message, error: false);
        else Announce(Loc.F($"{def.Label} : action réussie"));

        await Task.Delay(result.Ok ? 600 : 1800);
        if (tile.RunState == state) tile.RunState = TileRunState.Idle;
    }

    const string NotifyId = "notify";

    /// <summary>Service de notifications dont une étape « url » du bouton porte l'adresse, ou null.</summary>
    INotificationProvider? NotificationSource(DeckButton def) =>
        def.IsFolder ? null : def.Actions.Where(a => string.Equals(a.Type, ActionTypes.Url, StringComparison.OrdinalIgnoreCase))
            .Select(a => _notifications.ForUrl(a.Value)).FirstOrDefault(p => p != null);

    /// <summary>
    /// Texte du badge rouge d'une adresse suivie (page web du deck), ou null : connecteur éteint, service inconnu, rien de non lu, ou badge masqué pour la page
    /// (<paramref name="enabled"/> : <see cref="DeckPage.BadgeEnabled"/>).
    /// </summary>
    string? NotificationCountFor(string? url, bool enabled = true)
    {
        if (!enabled || _notifications.ForUrl(url) is not { } provider || !_integrations.IsEnabled(NotifyId)) return null;
        return BadgeText(provider);
    }

    /// <summary>
    /// Recalcule <see cref="TotalUnread"/> sur toutes les pages web de tous les profils. Un service suivi par plusieurs pages n'est compté qu'une fois
    /// (même compteur), par la première page non exclue ; une simple activité (point) ne compte pas. À appeler depuis le thread d'interface.
    /// </summary>
    void UpdateTotalUnread()
    {
        var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<(int? Count, bool Excluded)>();
        bool notify = _integrations.IsEnabled(NotifyId);
        foreach (var profile in _doc.Config.Profiles)
            foreach (var page in profile.Pages)
            {
                if (!page.IsWeb) continue;
                var provider = notify ? _notifications.ForUrl(page.Url) : null;
                bool excluded = page.BadgeExcludeFromTotal || !page.BadgeEnabled || provider == null;
                int? count = null;
                if (provider != null && int.TryParse(_integrations.GetValue($"{NotifyId}.{provider.Id}"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) count = n;
                if (!excluded && count is > 0 && !counted.Add(provider!.Id)) excluded = true;   // déjà compté pour ce service
                items.Add((count, excluded));
            }
        TotalUnread = NotificationBadge.Total(items);
    }

    /// <summary>Nombre publié par le connecteur pour ce service, ou le point d'activité à défaut de nombre ; null si rien à afficher.</summary>
    string? BadgeText(INotificationProvider provider)
    {
        int? n = int.TryParse(_integrations.GetValue($"{NotifyId}.{provider.Id}"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) ? count : null;
        bool activity = _integrations.GetValue($"{NotifyId}.{StreamDak.Integrations.Notifications.NotificationIntegration.ActivityKey(provider.Id)}") == "1";
        return NotificationBadge.Text(n, activity);
    }

    /// <summary>Texte du badge rouge d'un bouton « site web » (« 3 », « 99+ »), ou null : connecteur éteint, service inconnu, rien de non lu.</summary>
    string? NotificationCount(DeckButton def)
    {
        if (NotificationSource(def) is not { } provider || !_integrations.IsEnabled(NotifyId)) return null;
        return BadgeText(provider);
    }

    readonly ToggleStateStore _toggles;

    /// <summary>true si cette bascule est dans son état B (source suivie, ou état mémorisé).</summary>
    bool IsAlternate(DeckButton def) => ToggleStates.IsAlternate(def, _integrations.GetValue, _toggles);

    void UpdateFace(DeckTileViewModel tile)
    {
        var shownDef = tile.Button;
        if (shownDef == null) return;
        bool? toggle = shownDef.States != null ? IsAlternate(shownDef) : null;
        var def = toggle == true ? ToggleStates.Effective(shownDef, true) : shownDef;   // bascule : l'aspect de l'état B
        var countdowns = _engine.Context.Countdowns;
        var left = countdowns.Remaining(def);
        var state = toggle ?? (def.IsFolder ? null : def.Actions.Select(_integrations.StateOf).FirstOrDefault(s => s != null));
        var badge = NotificationCount(def);
        bool unavailable = !def.IsFolder && def.Actions.Any(_integrations.IsUnavailable);
        tile.Face = TileFaceData.From(def, left is { } t ? Countdowns.Format(t) : null, countdowns.Progress(def), _integrations.GetValue, state, badge, unavailable);
        tile.AccessibleName = def.IsFolder ? Loc.F($"Dossier {tile.Face.Label}")
            : unavailable ? Loc.F($"{tile.Face.Label}, indisponible")
            : state is { } on ? $"{tile.Face.Label}, {(on ? Loc.T("actif") : Loc.T("inactif"))}" : tile.Face.Label;
        if (badge != null) tile.AccessibleName += $", {NotificationBadge.Describe(badge)}";
    }

    /// <summary>Les intégrations notifient depuis leurs threads : on regroupe les changements et on redessine sur le thread d'interface.</summary>
    void QueueIntegrationRefresh()
    {
        lock (_refreshGate)
        {
            if (_integrationRefreshPending) return;
            _integrationRefreshPending = true;
        }
        _ui.BeginInvoke(DispatcherPriority.Background, () =>
        {
            lock (_refreshGate) _integrationRefreshPending = false;
            foreach (var t in Tiles.OfType<DeckTileViewModel>())
                if (t.Button is { IsFolder: false } b && (LabelTemplate.ValueKeys(b.Label).Count > 0 || b.Actions.Any(a => _integrations.Find(a.Type) != null) || NotificationSource(b) != null
                    || b.States?.Source != null))
                    UpdateFace(t);
            foreach (var agenda in Tiles.OfType<AgendaWidgetViewModel>()) RefreshAgenda(agenda);
            foreach (var meter in Tiles.OfType<SystemMeterWidgetViewModel>()) RefreshSystem(meter);
            // Badges des pages web : les onglets ne sont recréés que si un badge a réellement changé
            if (CurrentProfile.Pages.Any(p => p.IsWeb) && TabBadgeSignature() != _tabBadges) BuildTabs();
            UpdateTotalUnread();
        });
    }

    bool IsLive(DeckTileViewModel t) =>
        t.Button is { } b && (LabelTemplate.HasClockTokens(b.Label) || _engine.Context.Countdowns.Remaining(b) != null);

    /// <summary>L'horloge ne tourne que si une tuile visible l'utilise (ou qu'un minuteur est en cours).</summary>
    void UpdateLiveTimer()
    {
        bool needed = _active && (_engine.Context.Countdowns.Any || Tiles.OfType<DeckTileViewModel>().Any(IsLive) || Tiles.OfType<ClockWidgetViewModel>().Any() || Tiles.OfType<AgendaWidgetViewModel>().Any());
        if (needed && !_liveTimer.IsEnabled) _liveTimer.Start();
        else if (!needed) _liveTimer.Stop();
    }

    /// <summary>Met à jour uniquement les tuiles dynamiques ; une horloge sans secondes n'est redessinée qu'au changement de minute.</summary>
    void RefreshLive()
    {
        _engine.Context.Countdowns.Tick();
        var now = DateTime.Now;
        foreach (var clock in Tiles.OfType<ClockWidgetViewModel>()) clock.Update(now);
        var minute = DateTime.Now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        bool newMinute = minute != _lastMinute;
        _lastMinute = minute;
        if (newMinute) foreach (var agenda in Tiles.OfType<AgendaWidgetViewModel>()) RefreshAgenda(agenda);   // un événement commence ou se termine
        foreach (var t in Tiles.OfType<DeckTileViewModel>())
        {
            if (t.Button is not { } b) continue;
            if (_engine.Context.Countdowns.Remaining(b) != null || LabelTemplate.NeedsSeconds(b.Label)
                || (newMinute && LabelTemplate.HasClockTokens(b.Label)))
                UpdateFace(t);
        }
        UpdateLiveTimer();
    }

    /// <summary>Minuteur lancé ou arrêté, peut-être par l'API locale (autre thread) : la touche et l'horloge du deck suivent.</summary>
    void OnCountdownChanged(DeckButton button) => _ui.BeginInvoke(DispatcherPriority.Background, () =>
    {
        foreach (var t in Tiles.OfType<DeckTileViewModel>().Where(t => ReferenceEquals(t.Button, button))) UpdateFace(t);
        UpdateLiveTimer();
    });

    void OnCountdownFinished(DeckButton button)
    {
        SetStatus(Loc.F($"Minuteur terminé : {button.Label.Replace("{timer}", "").Trim()}"), error: false);
        System.Media.SystemSounds.Asterisk.Play();
        foreach (var t in Tiles.OfType<DeckTileViewModel>().Where(t => ReferenceEquals(t.Button, button)))
        {
            UpdateFace(t);
            _ = FlashAsync(t);
        }
    }

    static async Task FlashAsync(DeckTileViewModel tile)
    {
        tile.RunState = TileRunState.Success;
        await Task.Delay(1500);
        if (tile.RunState == TileRunState.Success) tile.RunState = TileRunState.Idle;
    }

    string _tabBadges = "";

    /// <summary>Badges que porteraient les onglets du profil affiché (pages visibles seulement).</summary>
    string TabBadgeSignature() => string.Join('|', CurrentProfile.Pages
        .Where(p => IsEdit || !p.Hidden)
        .Select(p => p.IsWeb ? NotificationCountFor(p.Url, p.BadgeEnabled) ?? "" : ""));

    string _tabsShape = "";

    /// <summary>Forme de la liste des onglets (profil, mode, pages visibles avec leur nom, badges) : si elle ne change pas, seul l'onglet actif change.</summary>
    string TabsShape() => $"{CurrentProfile.Name}|{IsEdit}|{TabBadgeSignature()}|" + string.Join('|', CurrentProfile.Pages.Select(p => $"{p.Name}{p.Hidden}{p.IsWeb}"));

    /// <summary>Met à jour l'onglet actif sans recréer les onglets.</summary>
    void MarkActiveTab()
    {
        foreach (var tab in Tabs) tab.IsActive = tab.Index == _page;
    }

    void BuildTabs()
    {
        // Navigation sans changement de la liste des pages : seuls les états « actif » changent (AUDIT-3 1.3)
        var shape = TabsShape();
        if (shape == _tabsShape && Tabs.Count > 0) { MarkActiveTab(); return; }
        _tabsShape = shape;
        _tabBadges = TabBadgeSignature();
        Tabs.Clear();
        var pages = CurrentProfile.Pages;
        for (int i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            if (!IsEdit && p.Hidden) continue;
            int target = i;
            Tabs.Add(new TabViewModel
            {
                Text = p.Hidden ? p.Name + Loc.T(" (masquée)") : p.Name, IsActive = i == _page, Badge = p.IsWeb ? NotificationCountFor(p.Url, p.BadgeEnabled) : null,
                Command = new RelayCommand(() => GoTo(target)),
                Index = i, Edit = IsEdit ? new RelayCommand(() => OpenPageMenuAt(target)) : null,
            });
        }
    }

    // ---------- menu ----------

    void BuildMenu()
    {
        if (_sheetMenu.IsOpen) { _sheetMenu.Render(); return; }
        MenuEntries.Clear();
        // Les entrées qui changent la vue la reconstruisent elles-mêmes (document modifié, fenêtre redimensionnée) : pas de reconstruction systématique (AUDIT-3 1.4)
        void Add(SymbolRegular symbol, string text, Action act, bool danger = false, string? trailing = null, bool keepOpen = false, bool rebuild = false) =>
            MenuEntries.Add(new MenuEntryViewModel
            {
                Symbol = symbol, Text = text, IsDanger = danger, Trailing = trailing,
                Command = new RelayCommand(() => { if (!keepOpen) MenuOpen = false; act(); if (rebuild) Rebuild(); }),
            });

        if (_profileMenu)
        {
            Add(SymbolRegular.ArrowLeft24, Loc.T("Retour"), () => { _profileMenu = false; BuildMenu(); }, keepOpen: true);
            MenuEntries.Add(new MenuSeparatorViewModel());
            foreach (var p in _doc.Config.Profiles)
            {
                var name = p.Name;
                Add(SymbolRegular.Person24, name, () => SwitchProfile(name), trailing: name.Equals(CurrentProfile.Name, StringComparison.Ordinal) ? "✓" : null);
            }
            return;
        }

        Add(SymbolRegular.Edit24, IsEdit ? Loc.T("Terminer la modification") : Loc.T("Modifier le deck"), () => IsEdit = !IsEdit, rebuild: true);
        if (ProfileCount > 1)
            Add(SymbolRegular.PersonSwap24, Loc.T("Changer de profil"), () => { _profileMenu = true; BuildMenu(); }, trailing: CurrentProfile.Name, keepOpen: true);
        if (_updates.HasUpdate) Add(SymbolRegular.ArrowDownload24, Loc.F($"Version {_updates.NewVersionText} disponible"), () => _windows.OpenSettings("updates"));
        Add(SymbolRegular.Phone24, Loc.T("Piloter depuis un téléphone"), () => _windows.OpenSettings("phone"));
        Add(SymbolRegular.Settings24, Loc.T("Paramètres"), () => _windows.OpenSettings());
        Add(SymbolRegular.DarkTheme24, Loc.T("Thème"), CycleTheme, trailing: ThemeLabel(_doc.Config.Theme));
        Add(SymbolRegular.Desktop24, Loc.T("Changer d'écran"), _shell.NextScreen);
        Add(_shell.IsFullscreen ? SymbolRegular.FullScreenMinimize24 : SymbolRegular.FullScreenMaximize24, _shell.IsFullscreen ? Loc.T("Passer en fenêtre") : Loc.T("Passer en plein écran"), _shell.ToggleFullscreen);
        Add(SymbolRegular.Pin24, Loc.T("Toujours au premier plan"), () => _doc.UpdateSettings(c => c.AlwaysOnTop = !c.AlwaysOnTop, Loc.T("Premier plan")), trailing: _shell.IsOnTop ? "✓" : null);
        Add(SymbolRegular.ArrowSync24, Loc.T("Recharger la configuration"), _persistence.ReloadFromDisk);
        MenuEntries.Add(new MenuSeparatorViewModel());
        Add(SymbolRegular.Power24, Loc.T("Quitter StreamDak"), () => Application.Current.Shutdown(), danger: true);
    }

    /// <summary>Ordre du menu « Thème » : le même que la liste des paramètres (TIXIA compris).</summary>
    internal static readonly string[] ThemeCycle = { "system", "dark", "amoled", "light", "tixia" };

    /// <summary>Nom court du thème affiché à droite de l'entrée « Thème ».</summary>
    internal static string ThemeLabel(string theme) => theme.ToLowerInvariant() switch
    {
        "dark" => Loc.T("Sombre"), "amoled" => "AMOLED", "light" => Loc.T("Clair"), "tixia" => "TIXIA", _ => Loc.T("Auto"),
    };

    /// <summary>Thème suivant du cycle ; un thème inconnu repart de « Suivre Windows ».</summary>
    internal static string NextTheme(string theme)
    {
        int at = Array.IndexOf(ThemeCycle, theme.ToLowerInvariant());
        return ThemeCycle[(at + 1) % ThemeCycle.Length];
    }

    void CycleTheme()
    {
        var next = NextTheme(_doc.Config.Theme);
        _doc.UpdateSettings(c => c.Theme = next, Loc.T("Thème"));
    }

    // ---------- commandes de la vue ----------

    [RelayCommand] void OpenMenu() { _sheetMenu.Close(); _profileMenu = false; BuildMenu(); MenuOpen = true; }
    /// <summary>Pastille du profil : ouvre directement la liste des profils.</summary>
    [RelayCommand] void OpenProfiles() { if (IsEdit) { OpenProfileEditMenu(); return; } if (!HasProfiles) { OpenMenu(); return; } _sheetMenu.Close(); _profileMenu = true; BuildMenu(); MenuOpen = true; }
    [RelayCommand] void CloseMenu() => MenuOpen = false;
    [RelayCommand] void EndEdit() { IsEdit = false; Rebuild(); }
    [RelayCommand] void Minimize() => _shell.Minimize();
    [RelayCommand] void ToggleFullscreen() { _shell.ToggleFullscreen(); IsFullscreen = _shell.IsFullscreen; }
    [RelayCommand] void CloseApp() => Application.Current.Shutdown();
    [RelayCommand] void ParentFolder() => FolderUp();

    bool _active = true;
    bool _visible = true, _watched;

    /// <summary>true si les minuteries du deck tournent (fenêtre visible, ou téléphone qui la regarde) ; faux : réduit dans la barre des tâches ou masqué.</summary>
    internal bool IsActive => _active;

    /// <summary>true tant que la minuterie des horloges et minuteurs est en marche (tests).</summary>
    internal bool LiveTimerRunning => _liveTimer.IsEnabled;

    /// <summary>
    /// Fenêtre réduite ou masquée : plus aucune minuterie ne tourne (horloges, minuteurs, suivi de l'application au premier plan),
    /// donc plus de réveil du processeur pour un deck que personne ne voit. Au retour, tout est remis à jour d'un coup.
    /// </summary>
    public void SetActive(bool active)
    {
        _visible = active;
        ApplyActivity();
    }

    /// <summary>Un téléphone regarde le deck (télécommande) : il reste à jour même réduit ou masqué sur le PC.</summary>
    internal void SetWatched(bool watched)
    {
        _watched = watched;
        ApplyActivity();
    }

    void ApplyActivity()
    {
        bool active = _visible || _watched;
        if (_active == active) return;
        _active = active;
        _integrations.SetBackground(!active || _doc.Config.EconomyMode);
        _live.SetPaused(!active);
        if (active)
        {
            _appTimer.Start();
            RefreshLive();            // l'heure, les minuteurs et l'agenda ont avancé pendant l'absence
            PollForeground();
        }
        else
        {
            _appTimer.Stop();
            _liveTimer.Stop();
        }
    }

    /// <summary>La fenêtre signale un changement de placement (plein écran / fenêtre) pour mettre à jour l'icône.</summary>
    public void NotifyWindowState() => IsFullscreen = _shell.IsFullscreen;
    [RelayCommand] void PrevSub() { int subs = SubPages(BuildView().Count); _sub = (_sub - 1 + subs) % subs; Rebuild(); }
    [RelayCommand] void NextSub() { int subs = SubPages(BuildView().Count); _sub = (_sub + 1) % subs; Rebuild(); }

    [RelayCommand]
    void AddPage()
    {
        var r = _doc.AddPage(CurrentProfile.Name);
        if (!r.Ok) { SetStatus(r.Message); return; }
        _previousPage = _page;
        _page = r.Index;
        _sub = 0;
        _folder.Clear();
        Rebuild();
    }
}
