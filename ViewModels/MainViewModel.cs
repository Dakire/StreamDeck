using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Actions;
using StreamDak.Integrations;

namespace StreamDak.ViewModels;

/// <summary>État du deck affiché en plein écran : profil, page, dossier, sous-page, mode édition tactile et menu.</summary>
public partial class MainViewModel : ObservableObject, INavigator, IDisposable
{
    readonly IShell _shell;
    readonly DeckDocument _doc;
    readonly ActionEngine _engine;
    readonly AppOptions _options;
    readonly GridState _grid;
    readonly IAppWindows _windows;
    readonly ConfigPersistence _persistence;
    readonly IntegrationManager _integrations;
    readonly WidgetRegistry _widgets;
    readonly UnreadBadges _badges;
    readonly UpdateService _updates;
    readonly ToggleStateStore _toggles;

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
        _editorFactory = editorFactory;
        _widgets = widgets;
        Tiles.CollectionChanged += (_, _) => _live.ReleaseMissing(Tiles);
        _integrations = integrations;
        _badges = new UnreadBadges(notifications, () => integrations.IsEnabled(UnreadBadges.ConnectorId), integrations.GetValue);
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
        _welcome = startup.Welcome;
    }

    void OnIntegrationValues(IReadOnlyCollection<string> keys)
    {
        // Deck au repos : seul un badge change encore quelque chose de visible (barre des tâches) ; le reste est relu au retour, sans réveiller l'interface
        if (_active || keys.Any(UnreadBadges.IsKey)) QueueIntegrationRefresh();
    }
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

    // ---------- état d'affichage ----------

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

    // ---------- commandes de la vue ----------

    [RelayCommand] void EndEdit() { IsEdit = false; Rebuild(); }
    [RelayCommand] void Minimize() => _shell.Minimize();
    [RelayCommand] void ToggleFullscreen() { _shell.ToggleFullscreen(); IsFullscreen = _shell.IsFullscreen; }
    [RelayCommand] void CloseApp() => Application.Current.Shutdown();
    [RelayCommand] void ParentFolder() => FolderUp();

    /// <summary>La fenêtre signale un changement de placement (plein écran / fenêtre) pour mettre à jour l'icône.</summary>
    public void NotifyWindowState() => IsFullscreen = _shell.IsFullscreen;
}
