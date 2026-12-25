using System;
using System.Collections.Generic;
using Wpf.Ui.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamDak.Integrations;
using StreamDak.Platform.Windows;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

/// <summary>Sauvegarde listée dans les paramètres.</summary>
/// <param name="Path">Chemin du fichier.</param>
/// <param name="Display">Date et taille affichées.</param>
/// <param name="RestoreCommand">Restaure cette sauvegarde (après confirmation).</param>
/// <param name="DeleteCommand">Supprime cette sauvegarde (après confirmation).</param>
public sealed record BackupItemViewModel(string Path, string Display, ICommand RestoreCommand, ICommand DeleteCommand);

/// <summary>Ce que les paramètres demandent à leur fenêtre : confirmations et sélecteurs de fichiers.</summary>
public interface ISettingsShell : IConfirm
{
    /// <summary>Choisit un fichier à ouvrir ; null si l'utilisateur annule.</summary>
    string? PickOpenFile(string title, string filter);
    /// <summary>Choisit un fichier à écrire ; null si l'utilisateur annule.</summary>
    string? PickSaveFile(string title, string filter, string defaultName);

    /// <summary>Confirmation avec aperçu (restauration d'une sauvegarde) : par défaut, la confirmation simple.</summary>
    Task<bool> ConfirmWithPreviewAsync(DeckDialogViewModel box) => ConfirmAsync(box.Title, box.Message, box.ConfirmText, box.IsDanger);
}

/// <summary>Section des paramètres : entrée de la liste de gauche, masquée par la recherche si elle ne correspond pas.</summary>
public sealed partial class SettingsSectionViewModel : ObservableObject
{
    /// <summary>Section : identifiant (liaison), titre, icône et mots-clés de la recherche.</summary>
    public SettingsSectionViewModel(string id, string title, SymbolRegular symbol, string keywords) { Id = id; Title = title; Symbol = symbol; Keywords = keywords; }
    /// <summary>Identifiant stable.</summary>
    public string Id { get; }
    /// <summary>Titre affiché.</summary>
    public string Title { get; }
    /// <summary>Icône de la liste.</summary>
    public SymbolRegular Symbol { get; }
    /// <summary>Mots-clés : ce que contient la section (réglages, synonymes).</summary>
    public string Keywords { get; }
    /// <summary>false si la recherche l'écarte, ou si la section n'a rien à montrer (<see cref="Available"/>).</summary>
    [ObservableProperty] bool _isVisible = true;
    /// <summary>true si sa carte est affichée à droite : la section choisie, ou toutes celles que la recherche garde.</summary>
    [ObservableProperty] bool _isShown;
    /// <summary>false : section sans contenu (aucune intégration chargée), jamais affichée.</summary>
    public bool Available { get; set; } = true;
}

/// <summary>Réglages de l'application. Tout ce qui est affiché agit réellement : chaque changement est appliqué tout de suite et enregistré.</summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    readonly DeckDocument _doc;
    readonly DisplayService _displays;
    readonly ConfigPersistence _persistence;
    readonly ISettingsShell _shell;
    readonly IntegrationManager _integrationManager;
    bool _loading;

    [ObservableProperty] bool _fullscreen;
    [ObservableProperty] bool _alwaysOnTop;
    [ObservableProperty] bool _startWithWindows;
    [ObservableProperty] bool _reduceMotion;
    [ObservableProperty] bool _emojiIcons;
    [ObservableProperty] bool _customBackground;
    [ObservableProperty] string _background = "";
    [ObservableProperty] string _backgroundError = "";
    [ObservableProperty] double? _columns;
    [ObservableProperty] double? _rows;
    [ObservableProperty] double? _spacing;
    [ObservableProperty] ScreenChoice? _selectedScreen;
    [ObservableProperty] string _deviceText = "";
    [ObservableProperty] bool _deviceConnected;
    [ObservableProperty] bool _systemReducesMotion;
    [ObservableProperty] bool _economyMode;
    [ObservableProperty] double? _webIdleSeconds = ThemeOverrideKeys.DefaultWebIdleSeconds;
    [ObservableProperty] bool _liftDragEnabled = true;
    [ObservableProperty] bool _swipePagesEnabled = true;
    [ObservableProperty] double? _liftDelayMs = ThemeOverrideKeys.DefaultLiftDelayMs;
    [ObservableProperty] int _logLevelIndex;

    /// <summary>Niveaux du journal proposés (Paramètres › Diagnostic), dans l'ordre de <see cref="LogLevelValues"/>.</summary>
    public static IReadOnlyList<string> LogLevelOptions { get; } = new[] { "Normal (informations)", "Détaillé (débogage)", "Court (avertissements et erreurs)" };
    static readonly string?[] LogLevelValues = { null, LogLevels.Debug, LogLevels.Warning };
    /// <summary>true si la variable <c>STREAMDAK_LOG_LEVEL</c> impose le niveau : le choix est grisé et l'explique.</summary>
    public bool LogLevelLocked { get; } = !string.IsNullOrWhiteSpace(AppHost.LogLevelVariable);

    // ---------- navigation et recherche (AUDIT-3 3.4) ----------

    /// <summary>Sections des paramètres, dans l'ordre de la page : liste de gauche et filtre de la recherche.</summary>
    public IReadOnlyList<SettingsSectionViewModel> Sections { get; } = new SettingsSectionViewModel[]
    {
        new("appearance", "Apparence", SymbolRegular.PaintBrush24, "thème sombre clair amoled tixia couleurs accent contraste fond animations icônes emoji"),
        new("deck", "Écran et grille", SymbolRegular.Grid24, "affichage du deck périphériques écrans moniteurs branchés tablette plein écran premier plan colonnes lignes espacement"),
        new("touch", "Toucher", SymbolRegular.HandLeft24, "appui long glisser déplacer balayer balayage pages délai web"),
        new("phone", "Téléphone", SymbolRegular.Phone24, "télécommande mobile iphone android qr code appairer associer réseau wifi distance port certificat"),
        new("integrations", "Intégrations", SymbolRegular.PlugConnected24, "obs twitch discord hue elgato sonar notion google teams connecteur jeton compte"),
        new("startup", "Démarrage et économie", SymbolRegular.Power24, "lancer avec windows ouverture de session mode économie batterie performance"),
        new("backups", "Sauvegardes", SymbolRegular.History24, "restaurer exporter importer copie nombre dossier de configuration config.json recharger"),
        new("updates", "Mises à jour", SymbolRegular.ArrowSync24, "version nouvelle bêta installer rechercher automatique"),
        new("shortcuts", "Raccourcis clavier", SymbolRegular.Keyboard24, "clavier éditeur touches ctrl"),
        new("diagnostic", "Diagnostic", SymbolRegular.Stethoscope24, "journal log niveau débogage mémoire pauses copier"),
        new("about", "À propos", SymbolRegular.Info24, "version dossier configuration"),
    };

    /// <summary>Section par identifiant (liaison XAML : <c>{Binding [deck].IsVisible}</c>).</summary>
    public SettingsSectionViewModel this[string id] => Sections.First(s => s.Id == id);

    /// <summary>Texte de la recherche : ne garde que les sections dont le titre ou les mots-clés contiennent tous les mots (accents et casse ignorés).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoSectionFound))] string _settingsSearch = "";

    /// <summary>
    /// Section choisie dans la liste : seule affichée hors recherche (une longue page unique obligeait à chercher des yeux, ADR 0043).
    /// Une désélection (Ctrl + clic) garde la dernière section affichée.
    /// </summary>
    [ObservableProperty] SettingsSectionViewModel? _selectedSection;
    SettingsSectionViewModel? _lastSection;

    partial void OnSelectedSectionChanged(SettingsSectionViewModel? value)
    {
        if (value != null) _lastSection = value;
        RefreshShownSections();
    }

    /// <summary>true pendant une recherche : toutes les sections trouvées sont affichées à la suite.</summary>
    public bool IsSearching => !string.IsNullOrWhiteSpace(SettingsSearch);

    void RefreshShownSections()
    {
        foreach (var section in Sections) section.IsShown = section.IsVisible && (IsSearching || section == _lastSection);
    }

    /// <summary>true si la recherche ne trouve aucune section.</summary>
    public bool NoSectionFound => Sections.All(s => !s.IsVisible);

    partial void OnSettingsSearchChanged(string value)
    {
        var words = ActionCatalog.Fold(value).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var section in Sections)
        {
            var hay = ActionCatalog.Fold(section.Title + " " + section.Keywords);
            section.IsVisible = section.Available && words.All(w => hay.Contains(w, StringComparison.Ordinal));
        }
        RefreshShownSections();
    }

    /// <summary>Boîte de dialogue affichée dans la fenêtre des paramètres (jamais une fenêtre modale séparée, AUDIT-3 3.5).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDialog))] DeckDialogViewModel? _dialog;
    /// <summary>true si une boîte est affichée.</summary>
    public bool HasDialog => Dialog != null;

    /// <summary>Affiche une confirmation dans la fenêtre et attend la réponse (une seule à la fois : la précédente est abandonnée).</summary>
    public Task<bool> ConfirmInWindowAsync(string title, string message, string confirmText, bool danger) =>
        ShowInWindowAsync(DeckDialogViewModel.Confirmation(title, message, confirmText, danger));

    /// <summary>Affiche cette boîte dans la fenêtre et attend la réponse (true : validée).</summary>
    public async Task<bool> ShowInWindowAsync(DeckDialogViewModel dialog)
    {
        Dialog?.Abandon();
        Dialog = dialog;
        try { return await dialog.Result != null; }
        finally { if (Dialog == dialog) Dialog = null; }
    }

    /// <summary>Éditeur de thème : thèmes prédéfinis, couleurs, aperçu, avertissements.</summary>
    public ThemeEditorViewModel ThemeEditor { get; }
    [ObservableProperty] double? _backupLimit = ConfigStore.MaxBackups;
    [ObservableProperty] string _backupLimitHint = "";
    [ObservableProperty] string _diagnosticText = "";
    [ObservableProperty] string _consumptionText = "";

    /// <summary>Mises à jour par les releases GitHub : version, recherche, notes, installation.</summary>
    public UpdateService Updates { get; }

    /// <summary>Télécommande du téléphone : activation, QR code, téléphones associés.</summary>
    public RemoteSettingsViewModel Remote { get; }

    /// <summary>Une carte par intégration (OBS, Hue…).</summary>
    public ObservableCollection<IntegrationCardViewModel> Integrations { get; } = new();
    /// <summary>
    /// Glisser-déposer (ou Alt+flèches) d'une carte d'intégration : elle prend le rang de la carte visée ; l'ordre est enregistré (réglage, hors historique)
    /// et suit au catalogue au prochain démarrage.
    /// </summary>
    public void MoveIntegration(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= Integrations.Count || to >= Integrations.Count) return;
        Integrations.Move(from, to);
        var order = Integrations.Select(c => c.Id).ToList();
        _doc.UpdateSettings(c => c.IntegrationOrder = order, "Ordre des intégrations");
    }

    /// <summary>Choix du thème : système, sombre, clair.</summary>
    public ObservableCollection<ChoiceViewModel> ThemeChoices { get; } = new();
    /// <summary>Écrans proposés pour le deck.</summary>
    public ObservableCollection<ScreenChoice> Screens { get; } = new();
    /// <summary>Sauvegardes disponibles, de la plus récente à la plus ancienne.</summary>
    public ObservableCollection<BackupItemViewModel> Backups { get; } = new();
    /// <summary>Description des écrans branchés.</summary>
    public ObservableCollection<string> Displays { get; } = new();

    /// <summary>Version de l'application (assembly).</summary>
    public string VersionText { get; } =
        $"StreamDak {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?"} · .NET {Environment.Version.ToString(3)} · Windows {Environment.OSVersion.Version}";
    /// <summary>Dossier de configuration (affiché, ouvrable).</summary>
    public string ConfigDirectory => ConfigStore.Dir;

    static readonly (string Key, string Label)[] Themes = { ("system", "Suivre Windows"), ("dark", "Sombre"), ("amoled", "AMOLED"), ("light", "Clair"), ("tixia", "TIXIA") };

    /// <summary>Raccourcis clavier de l'éditeur, affichés dans les paramètres.</summary>
    public static readonly (string Keys, string What)[] Shortcuts =
    {
        ("Ctrl + Z", "Annuler la dernière modification"),
        ("Ctrl + Y  ou  Ctrl + Maj + Z", "Rétablir"),
        ("Ctrl + C / Ctrl + X / Ctrl + V", "Copier, couper, coller le bouton sélectionné"),
        ("Ctrl + D", "Dupliquer le bouton sélectionné"),
        ("Suppr", "Supprimer le bouton sélectionné"),
        ("F2", "Modifier le titre du bouton"),
        ("Entrée", "Ouvrir le dossier ou configurer le bouton"),
        ("Retour arrière", "Remonter au dossier parent"),
        ("Alt + flèches", "Déplacer le bouton dans la grille"),
        ("Flèches", "Changer de case"),
        ("Ctrl + F", "Rechercher dans le catalogue d'actions"),
        ("Maj + F10  ou  touche Menu", "Ouvrir le menu contextuel"),
        ("Échap", "Fermer un menu, annuler un glisser-déposer"),
    };

    /// <summary>Paramètres sur le document partagé ; suit ses modifications et les changements d'écran.</summary>
    public SettingsViewModel(ISettingsShell shell, DeckDocument doc, DisplayService displays, ConfigPersistence persistence,
        IntegrationManager integrations, ISecretStore secrets, UpdateService updates, RemoteService remote)
    {
        Remote = new RemoteSettingsViewModel(doc, remote, shell);
        Updates = updates;
        _integrationManager = integrations;
        foreach (var integration in IntegrationOrder.Sort(integrations.Integrations, doc.Config.IntegrationOrder, i => i.Id)) Integrations.Add(new IntegrationCardViewModel(integration, integrations, doc, secrets));
        _shell = shell;
        _doc = doc;
        _displays = displays;
        _persistence = persistence;
        ThemeEditor = new ThemeEditorViewModel(doc);
        foreach (var (key, label) in Themes)
        {
            var k = key;
            ThemeChoices.Add(new ChoiceViewModel(label, () => SetTheme(k)));
        }
        this["integrations"].Available = Integrations.Count > 0;
        OnSettingsSearchChanged("");
        SelectedSection = Sections[0];
        Load();
        RefreshDiagnostic();
        _doc.Changed += OnChanged;
        _displays.Changed += RefreshDevices;
    }

    /// <summary>Se désabonne du document et des écrans (fermeture de la fenêtre).</summary>
    public void Dispose()
    {
        Dialog?.Abandon();
        _doc.Changed -= OnChanged;
        _displays.Changed -= RefreshDevices;
        ThemeEditor.Dispose();
        Remote.Dispose();
        foreach (var card in Integrations) card.Dispose();
    }

    void OnChanged(DocumentChange c)
    {
        // Un bouton modifié sur place ne touche à aucun réglage ; une carte d'intégration a déjà affiché ce qu'elle enregistre
        if (_loading || c.InPlace || c.Label is IntegrationCardViewModel.ChangeLabel or DeckDocument.DiscordButtonsLabel) return;
        Load(refreshBackups: c.Kind == ChangeKind.Replaced);   // la liste des sauvegardes (lecture du disque) ne change qu'à une restauration ou un import
    }

    void Load(bool refreshBackups = true)
    {
        _loading = true;
        try
        {
            var c = _doc.Config;
            Fullscreen = c.Fullscreen;
            AlwaysOnTop = c.AlwaysOnTop;
            StartWithWindows = c.StartWithWindows;
            ReduceMotion = c.ReduceMotion;
            EconomyMode = c.EconomyMode;
            BackupLimit = ConfigStore.LimitOf(c);
            WebIdleSeconds = (int)ThemeOverrideKeys.WebIdle(c).TotalSeconds;
            LiftDragEnabled = !c.LiftDragDisabled;
            SwipePagesEnabled = !c.SwipePagesDisabled;
            LiftDelayMs = ThemeOverrideKeys.LiftDelay(c);
            EmojiIcons = c.IconStyle == "emoji";
            LogLevelIndex = Math.Max(0, Array.IndexOf(LogLevelValues, LogLevels.Normalize(c.LogLevel)));
            CustomBackground = !string.Equals(c.Background, Theme.DefaultBackground, StringComparison.OrdinalIgnoreCase);
            Background = c.Background;
            BackgroundError = "";
            Columns = c.Columns; Rows = c.Rows; Spacing = c.Spacing;
            SystemReducesMotion = !SystemParameters.ClientAreaAnimation;
            foreach (var t in ThemeChoices.Zip(Themes)) t.First.IsSelected = t.Second.Key == c.Theme;
            RefreshDevices();
            if (refreshBackups) RefreshBackups();
        }
        finally { _loading = false; }
    }

    void RefreshDevices()
    {
        var wasLoading = _loading;
        _loading = true;
        var cfg = _doc.Config;
        var (choices, selected) = ScreenChoice.Build(cfg, _displays.All(), "Automatique (premier écran secondaire)");
        Screens.Clear();
        foreach (var s in choices) Screens.Add(s);
        SelectedScreen = selected;
        (DeviceText, DeviceConnected) = _displays.Describe(cfg);
        var target = _displays.ResolveTarget(cfg);
        Displays.Clear();
        foreach (var d in _displays.All()) Displays.Add($"{d}{(d == target ? "  — écran du deck" : "")}");
        _loading = wasLoading;
    }

    void RefreshBackups()
    {
        Backups.Clear();
        foreach (var b in ConfigStore.ListBackups())
        {
            var path = b.Path;
            Backups.Add(new BackupItemViewModel(path, $"{b.Time:d MMM yyyy à HH:mm:ss}  ·  {Math.Max(1, b.Size / 1024)} Ko",
                new RelayCommand(() => _ = RestoreAsync(path, b.Time)),
                new RelayCommand(() => _ = DeleteBackupAsync(path, b.Time))));
        }
        UpdateBackupHint();
    }

    /// <summary>Prévient quand des sauvegardes dépassent la limite : elles ne sont supprimées qu'à la prochaine sauvegarde (jamais pendant la saisie).</summary>
    void UpdateBackupHint()
    {
        int excess = Backups.Count - ConfigStore.LimitOf(_doc.Config);
        BackupLimitHint = excess > 0
            ? $"{excess} sauvegarde(s) dépassent la limite : les plus anciennes seront supprimées à la prochaine sauvegarde, ou tout de suite avec « Supprimer l'excédent »."
            : "";
    }

    async Task DeleteBackupAsync(string path, DateTime time)
    {
        if (!await _shell.ConfirmAsync("Supprimer une sauvegarde", $"Supprimer définitivement la sauvegarde du {time:d MMMM yyyy à HH:mm} ?", "Supprimer", danger: true)) return;
        try
        {
            if (!ConfigStore.DeleteBackup(path)) Notifier.Error("Sauvegarde non supprimée (fichier utilisé ?)");
        }
        catch (System.IO.InvalidDataException ex) { Notifier.Error(ex.Message); }
        RefreshBackups();
    }

    [RelayCommand]
    async Task DeleteAllBackups()
    {
        if (Backups.Count == 0) return;
        if (!await _shell.ConfirmAsync("Supprimer toutes les sauvegardes",
                $"Supprimer définitivement les {Backups.Count} sauvegardes ? La configuration actuelle n'est pas touchée.", "Tout supprimer", danger: true)) return;
        int n = ConfigStore.PruneBackups(0);
        Notifier.Info($"{n} sauvegarde(s) supprimée(s)");
        RefreshBackups();
    }

    [RelayCommand]
    void PruneExcessBackups()
    {
        int n = ConfigStore.PruneBackups(ConfigStore.LimitOf(_doc.Config));
        Notifier.Info($"{n} sauvegarde(s) supprimée(s)");
        RefreshBackups();
    }

    void Set(Action<DeckConfig> change, string label)
    {
        if (_loading) return;
        _loading = true;
        try { _doc.UpdateSettings(change, label); }
        finally { _loading = false; }
    }

    void SetTheme(string key)
    {
        Set(c => c.Theme = key, "Thème");
        foreach (var t in ThemeChoices.Zip(Themes)) t.First.IsSelected = t.Second.Key == key;
    }

    partial void OnFullscreenChanged(bool value) => Set(c => c.Fullscreen = value, "Plein écran");
    partial void OnAlwaysOnTopChanged(bool value) => Set(c => c.AlwaysOnTop = value, "Toujours au premier plan");
    partial void OnReduceMotionChanged(bool value) => Set(c => c.ReduceMotion = value, "Animations");
    partial void OnEconomyModeChanged(bool value) => Set(c => c.EconomyMode = value, "Mode économie");
    partial void OnLogLevelIndexChanged(int value)
    {
        if (_loading || value < 0 || value >= LogLevelValues.Length) return;
        var level = LogLevelValues[value];
        Set(c => c.LogLevel = level, "Niveau du journal");
        AppHost.ApplyLogLevel(level);
    }
    partial void OnWebIdleSecondsChanged(double? value)
    {
        if (_loading) return;
        int s = (int)Math.Clamp(value ?? ThemeOverrideKeys.DefaultWebIdleSeconds, ThemeOverrideKeys.MinWebIdleSeconds, ThemeOverrideKeys.MaxWebIdleSeconds);
        Set(c => c.WebIdleExitSeconds = s == ThemeOverrideKeys.DefaultWebIdleSeconds ? 0 : s, "Délai des pages web");   // la valeur par défaut n'est pas écrite
    }

    partial void OnLiftDragEnabledChanged(bool value) => Set(c => c.LiftDragDisabled = !value, "Déplacement par appui long");
    partial void OnSwipePagesEnabledChanged(bool value) => Set(c => c.SwipePagesDisabled = !value, "Balayage des pages");

    partial void OnLiftDelayMsChanged(double? value)
    {
        if (_loading) return;
        int ms = (int)Math.Clamp(value ?? ThemeOverrideKeys.DefaultLiftDelayMs, ThemeOverrideKeys.MinLiftDelayMs, ThemeOverrideKeys.MaxLiftDelayMs);
        Set(c => c.LiftDelayMs = ms == ThemeOverrideKeys.DefaultLiftDelayMs ? 0 : ms, "Seuil de l'appui long");
    }

    partial void OnBackupLimitChanged(double? value)
    {
        if (_loading) return;
        int limit = (int)Math.Clamp(value ?? ConfigStore.MaxBackups, ConfigStore.MinBackupLimit, ConfigStore.MaxBackupLimit);
        Set(c => c.BackupLimit = limit == ConfigStore.MaxBackups ? null : limit, "Nombre de sauvegardes");   // la valeur par défaut n'est pas écrite
        UpdateBackupHint();
    }

    /// <summary>Taille mémorisée de la fenêtre des paramètres, ou null.</summary>
    public (double Width, double Height)? SavedWindowSize =>
        _doc.Config is { SettingsWidth: { } w, SettingsHeight: { } h } ? (w, h) : null;

    /// <summary>Mémorise la taille de la fenêtre (réglage, hors historique).</summary>
    public void RememberWindowSize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 560 || height < 520) return;
        if (_doc.Config.SettingsWidth is { } w && _doc.Config.SettingsHeight is { } h && Math.Abs(w - width) < 1 && Math.Abs(h - height) < 1) return;
        _doc.UpdateSettings(c => { c.SettingsWidth = Math.Round(width); c.SettingsHeight = Math.Round(height); }, "Taille des paramètres");
    }

    // ---------- diagnostic ----------

    static readonly DateTime Started = Process.GetCurrentProcess().StartTime;

    /// <summary>Texte de diagnostic : version, mémoire (application et WebView2), pauses de l'interface, intégrations, derniers avertissements. Sans secret.</summary>
    public string BuildDiagnostic()
    {
        using var self = Process.GetCurrentProcess();
        var content = (_doc.Config.Profiles.Count,
            _doc.Config.Profiles.Sum(p => p.Pages.Count),
            _doc.Config.Profiles.Sum(p => p.Pages.Sum(pg => DeckDocument.AllButtons(pg.Buttons).Count())));
        var input = new DiagnosticInput
        {
            Version = VersionText,
            WorkingSetBytes = self.WorkingSet64,
            WebView = WindowsPlatform.MeasureChildProcesses("msedgewebview2"),
            Uptime = DateTime.Now - Started,
            StartupMilliseconds = App.StartupMilliseconds,
            EconomyMode = _doc.Config.EconomyMode,
            Pauses = UiPauses.Snapshot(),
            Integrations = _integrationManager.Integrations
                .Select(i => new IntegrationStatus(i.Name, _integrationManager.IsEnabled(i.Id), i.State.ToString(), i.Error)).ToList(),
            RecentLog = Log.Recent(),
            Content = content,
        };
        return DiagnosticReport.Build(input);
    }

    /// <summary>Relit l'état (mémoire, pauses, intégrations) et l'affiche.</summary>
    [RelayCommand]
    void RefreshDiagnostic()
    {
        var text = BuildDiagnostic();
        DiagnosticText = text;
        ConsumptionText = text.Split('\n').FirstOrDefault(l => l.StartsWith("Mémoire", StringComparison.Ordinal)) ?? "";
    }

    /// <summary>Copie le diagnostic dans le presse-papiers.</summary>
    [RelayCommand]
    void CopyDiagnostic()
    {
        try
        {
            Clipboard.SetText(BuildDiagnostic());
            Notifier.Info("Diagnostic copié");
        }
        catch (System.Runtime.InteropServices.COMException ex) { Notifier.Error("Presse-papiers occupé : " + ex.Message); }
    }

    /// <summary>Remet à zéro le compteur de pauses.</summary>
    [RelayCommand]
    void ResetPauses()
    {
        UiPauses.Reset();
        RefreshDiagnostic();
    }

    /// <summary>Ouvre le journal.</summary>
    [RelayCommand]
    void OpenLog()
    {
        try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(ConfigStore.Dir, AppHost.LogFileName)) { UseShellExecute = true }); }
        catch (Exception ex) { Notifier.Error("Impossible d'ouvrir le journal : " + ex.Message); }
    }
    partial void OnEmojiIconsChanged(bool value) => Set(c => c.IconStyle = value ? "emoji" : "fluent", "Style des icônes");

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loading) return;
        if (!AutoStart.Set(value))
        {
            Notifier.Error("Impossible de modifier le démarrage automatique de Windows");
            _loading = true; StartWithWindows = !value; _loading = false;
            return;
        }
        Set(c => c.StartWithWindows = value, "Démarrage");
    }

    partial void OnColumnsChanged(double? value) => Set(c => c.Columns = (int)Math.Clamp(value ?? 0, 0, 20), "Colonnes");
    partial void OnRowsChanged(double? value) => Set(c => c.Rows = (int)Math.Clamp(value ?? 0, 0, 20), "Lignes");
    partial void OnSpacingChanged(double? value) => Set(c => c.Spacing = Math.Clamp(value ?? 14, 0, 80), "Espacement");

    partial void OnSelectedScreenChanged(ScreenChoice? value)
    {
        if (_loading || value == null || value.IsCurrent(_doc.Config)) return;
        Set(value.ApplyTo, "Écran du deck");
        (DeviceText, DeviceConnected) = _displays.Describe(_doc.Config);
    }

    partial void OnCustomBackgroundChanged(bool value)
    {
        if (_loading) return;
        if (!value) { Set(c => c.Background = Theme.DefaultBackground, "Fond"); Background = Theme.DefaultBackground; BackgroundError = ""; }
        else if (string.Equals(_doc.Config.Background, Theme.DefaultBackground, StringComparison.OrdinalIgnoreCase))
        {
            Background = "#1C1C1F";
            Set(c => c.Background = "#1C1C1F", "Fond");
        }
    }

    partial void OnBackgroundChanged(string value)
    {
        if (_loading || !CustomBackground) return;
        if (!Theme.TryBrush(value, out _)) { BackgroundError = "Couleur non valide. Exemple : #1C1C1F"; return; }
        BackgroundError = "";
        Set(c => c.Background = value.Trim(), "Fond");
    }

    // ---------- sauvegardes ----------

    [RelayCommand]
    void ExportConfig()
    {
        var path = _shell.PickSaveFile("Exporter la configuration", ProfilePackage.DialogFilter, $"StreamDak-{DateTime.Now:yyyyMMdd}{ProfilePackage.Extension}");
        if (path != null) TransferService.ExportConfig(_doc.Config, path);
    }

    [RelayCommand]
    async Task ImportConfig()
    {
        var path = _shell.PickOpenFile("Importer une configuration", ProfilePackage.ConfigDialogFilter);
        if (path == null) return;
        if (await TransferService.ImportConfigAsync(_shell, _doc, path)) { _loading = false; Load(); }
    }

    /// <summary>
    /// Aperçu avant restauration (lot 9) : ce qui change (profils, pages, boutons) et la première page de la sauvegarde, dans la fenêtre des paramètres.
    /// Une sauvegarde illisible est signalée sans rien remplacer.
    /// </summary>
    internal static DeckDialogViewModel? RestorePreview(DeckConfig current, string path, DateTime time)
    {
        DeckConfig backup;
        try { backup = ConfigStore.LoadBackup(path); }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            Notifier.Error("Sauvegarde illisible : " + ex.Message);
            return null;
        }
        var diff = ConfigDiff.Compare(current, backup);
        var profile = backup.Profiles.FirstOrDefault(p => string.Equals(p.Name, backup.ActiveProfile, StringComparison.OrdinalIgnoreCase)) ?? backup.Profiles.FirstOrDefault();
        int columns = Math.Clamp(profile?.Columns > 0 ? profile.Columns : 5, 1, 8), rows = Math.Clamp(profile?.Rows > 0 ? profile.Rows : 3, 1, 4);
        var buttons = profile?.Pages.FirstOrDefault()?.Buttons ?? new();
        var tiles = Enumerable.Range(0, columns * rows)
            .Select(i => i < buttons.Count && buttons[i] is { Blank: false } b ? TileFaceData.From(b) : TileFaceData.Empty).ToList();
        var title = profile == null ? "Aperçu" : $"{profile.Name} · {profile.Pages.FirstOrDefault()?.Name ?? "Page"}";
        return DeckDialogViewModel.Preview("Restaurer une sauvegarde",
            $"Sauvegarde du {time:d MMMM yyyy à HH:mm}.\n{diff.Text}\nLa configuration actuelle est sauvegardée avant, et tu peux annuler.",
            "Restaurer", tiles, columns, title);
    }

    async Task RestoreAsync(string path, DateTime time)
    {
        if (RestorePreview(_doc.Config, path, time) is not { } preview || !await _shell.ConfirmWithPreviewAsync(preview)) return;
        TransferService.RestoreBackup(_doc, path);
        Load();
    }

    [RelayCommand]
    void BackupNow()
    {
        var path = ConfigStore.CreateBackup(_doc.Config);
        Notifier.Info(path == null ? "La dernière sauvegarde est déjà à jour" : "Sauvegarde créée");
        RefreshBackups();
    }

    [RelayCommand]
    void OpenFolder()
    {
        try { Process.Start(new ProcessStartInfo(ConfigStore.Dir) { UseShellExecute = true }); }
        catch (Exception ex) { Notifier.Error("Impossible d'ouvrir le dossier : " + ex.Message); }
    }

    [RelayCommand]
    void OpenConfigFile()
    {
        try
        {
            _persistence.Flush();
            Process.Start(new ProcessStartInfo(ConfigStore.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex) { Notifier.Error("Impossible d'ouvrir le fichier : " + ex.Message); }
    }

    [RelayCommand] void Reload() => _persistence.ReloadFromDisk();
}
