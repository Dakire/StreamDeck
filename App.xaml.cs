using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace StreamDak;

/// <summary>Application WPF : branche la gestion des erreurs, construit le conteneur de services et ouvre le deck.</summary>
// Application n'est pas IDisposable : le verrou d'instance, le serveur d'API et le conteneur sont libérés dans OnExit
#pragma warning disable CA1001
public partial class App : Application
{
    ServiceProvider? _services;
    System.Threading.Mutex? _instance;
    LocalApiServer? _api;
    TrayIcon? _tray;
    UiWatchdog? _watchdog;

    /// <summary>
    /// Hôte de tests : le constructeur d'<see cref="Application"/> programme <see cref="OnStartup"/> au premier tour du
    /// Dispatcher, même sans <c>Run()</c>. Sans cet indicateur, les tests ouvriraient la vraie fenêtre du deck et
    /// remplaceraient la plateforme simulée par la plateforme Windows.
    /// </summary>
    public bool Headless { get; init; }

    /// <summary>Démarrage : gestion des erreurs non traitées, services (configuration, thème, sauvegarde), puis fenêtre du deck.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        if (Headless) return;
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => OnFatal(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Tâche en échec non observée", a.Exception); a.SetObserved(); };
        // « --simulate » : les actions sont affichées au lieu d'être exécutées (essai de la grille sans risque)
        var options = AppOptions.FromArgs(e.Args);
        // Avant l'instance unique (sa clé dépend du dossier) : reprend le dossier de l'ancien nom du produit (TouchDeck)
        if (ConfigStore.MigrateLegacyDirectory()) Log.Info("Dossier de configuration repris de l'ancien nom du produit");
        if (!TakeSingleInstance(options)) { Shutdown(); return; }
        try
        {
            // Avant tout le reste : catalogues et textes fixes sont lus une seule fois (ADR 0047)
            Loc.Use(Loc.Choose(Environment.GetEnvironmentVariable(Loc.Variable), ConfigStore.PeekLanguage(), System.Globalization.CultureInfo.CurrentUICulture));
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = Loc.Culture;
            _services = AppHost.Build(options);   // configuration, thème et sauvegarde automatique avant la création des fenêtres
            base.OnStartup(e);
            // Fenêtre créée ici plutôt que par StartupUri : StartupUri s'appliquerait aussi dans l'hôte de tests
            MainWindow = new MainWindow(_services);
            // Temps jusqu'au premier rendu du deck, depuis le lancement du processus : la mesure de démarrage vue par l'utilisateur (AUDIT-3 6.5)
            MainWindow.ContentRendered += (_, _) =>
            {
                using var self = System.Diagnostics.Process.GetCurrentProcess();
                StartupMilliseconds = (long)(DateTime.Now - self.StartTime).TotalMilliseconds;
                Log.Info($"Deck affiché {StartupMilliseconds} ms après le lancement");
                _services?.GetRequiredService<UpdateService>().ConfirmStarted();   // premier démarrage après une mise à jour : pas de retour arrière (AUDIT-3 8.2)
            };
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            // Sans fenêtre, WPF ne s'arrêterait pas : le processus resterait vivant avec le verrou d'instance et bloquerait tout relancement
            Log.Error("Échec du démarrage", ex);
            var report = CrashReport.Write(ConfigStore.Dir, CrashReport.Build(ex, VersionLine, DateTime.Now), DateTime.Now);
            MessageBox.Show(StartupFailureMessage(ConfigStore.Dir, report != null), "StreamDak", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        _api = new LocalApiServer(_services.GetRequiredService<LocalApi>());
        _api.Start();
        _services.GetRequiredService<RemoteService>().Start();
        _tray = new TrayIcon(_services.GetRequiredService<IApiShell>());
        _watchdog = new UiWatchdog(Dispatcher);
        // Deck que personne ne regarde (réduit, masqué, session verrouillée, sans téléphone) : une pause de l'interface ne gêne personne, la surveillance s'arrête
        var deck = ((MainWindow)MainWindow).Deck;
        deck.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(ViewModels.MainViewModel.IsActive)) _watchdog?.SetBackground(!deck.IsActive); };
        if (!options.Simulate) _ = _services.GetRequiredService<UpdateService>().StartBackgroundCheck(every: UpdateService.RecheckPeriod);
        Dispatcher.BeginInvoke(ReportPreviousCrash, DispatcherPriority.ApplicationIdle);   // une fois par jour au plus, 20 s après le démarrage, désactivable
        // « StreamDak.exe --edit » ouvre aussi l'éditeur au lancement
        if (options.OpenEditor)
        {
            var windows = _services.GetRequiredService<IAppWindows>();
            Dispatcher.BeginInvoke(() => windows.OpenEditor(), DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>Arrêt : libérer le conteneur enregistre les modifications en attente et interrompt les actions en cours.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        Log.Info("Arrêt");   // avant la libération du conteneur : celle-ci ferme le fichier du journal
        // La configuration d'abord : elle ne doit pas attendre la déconnexion des intégrations (le conteneur libère dans l'ordre inverse de la création)
        try { _services?.GetService<ConfigPersistence>()?.Flush(); }
        catch (Exception ex) { Log.Error("Enregistrement à l'arrêt", ex); }
        _watchdog?.Dispose();
        _tray?.Dispose();
        _api?.Dispose();
        _services?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Une seule instance par dossier de configuration : une seconde instance demande à la première d'afficher le deck (ou l'éditeur
    /// avec <c>--edit</c>) puis s'arrête. Retourne false si l'application doit s'arrêter.
    /// </summary>
    bool TakeSingleInstance(AppOptions options)
    {
        _instance = new System.Threading.Mutex(true, @"Local\StreamDak." + LocalApiServer.InstanceKey(), out bool first);
        if (first) return true;
        try
        {
            var request = options.OpenEditor ? "{\"cmd\":\"edit\"}" : "{\"cmd\":\"show\"}";
            System.Threading.Tasks.Task.Run(() => LocalApiClient.SendAsync(LocalApiServer.DefaultPipeName, request, TimeSpan.FromSeconds(3))).GetAwaiter().GetResult();   // hors du contexte d'interface : pas d'interblocage
        }
        catch (Exception ex) when (ex is TimeoutException or System.IO.IOException)
        {
            Log.Warn($"Seconde instance : la première ne répond pas ({ex.Message})");
        }
        return false;
    }

    /// <summary>Délai entre le lancement du processus et le premier rendu du deck (ms), ou 0 avant l'affichage. Repris par le diagnostic.</summary>
    public static long StartupMilliseconds { get; private set; }

    /// <summary>Ligne de version des rapports de plantage.</summary>
    static string VersionLine =>
        $"StreamDak {typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?"} · .NET {Environment.Version.ToString(3)} · Windows {Environment.OSVersion.Version}";

    /// <summary>Message humain d'un échec au démarrage : ce qui s'est passé, où regarder, quoi faire (pas de message technique brut, AUDIT-3 4.1).</summary>
    internal static string StartupFailureMessage(string configDir, bool reportWritten) =>
        Loc.T("StreamDak n'a pas pu démarrer.\n\n")
        + (reportWritten ? Loc.F($"Un rapport sans secret a été enregistré dans {CrashReport.DirectoryIn(configDir)}, ") : "")
        + Loc.F($"le détail est dans streamdak.log ({configDir}).\n\n")
        + Loc.T("Relance StreamDak. Si l'erreur revient, restaure une sauvegarde de config.json (dossier backups) ou joins ces fichiers à ton signalement.");

    /// <summary>Message humain d'une erreur inattendue de l'interface : le deck continue, le détail est dans le journal (AUDIT-3 4.1).</summary>
    internal static string UnexpectedErrorMessage => Loc.T("Une erreur inattendue s'est produite, le deck continue de fonctionner. Le détail est dans Paramètres › Diagnostic.");

    /// <summary>
    /// Plantage fatal (exception hors du thread d'interface) : journal vidé, rapport local écrit, et dernière tentative d'enregistrer la modification
    /// en attente, bornée à 2 s (l'écriture de config.json est atomique : un échec ne l'abîme pas).
    /// </summary>
    void OnFatal(Exception? error)
    {
        try
        {
            Log.Error("Erreur fatale", error);
            CrashReport.Write(ConfigStore.Dir, CrashReport.Build(error, VersionLine, DateTime.Now), DateTime.Now);
            if (_services?.GetService<ConfigPersistence>() is { } persistence)
                Task.Run(persistence.Flush).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) { Log.Error("Enregistrement au plantage", ex); }
        finally { Log.Flush(); }   // le processus va mourir : sans cela la file asynchrone perd justement les lignes qui expliquent le plantage
    }

    /// <summary>Au démarrage : signale le rapport d'un plantage précédent pas encore vu, avec un bouton pour ouvrir son dossier, puis le marque comme lu.</summary>
    static void ReportPreviousCrash()
    {
        try
        {
            if (CrashReport.LatestUnread(ConfigStore.Dir) is not { } report) return;
            var read = CrashReport.MarkRead(ConfigStore.Dir, report);
            Notifier.Post(new Notice(Loc.T("StreamDak s'est arrêté brutalement lors de la dernière session. Un rapport sans secret a été enregistré."), NoticeKind.Warning,
                Loc.T("Voir le rapport"), () => OpenInExplorer(read)));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Warn("Rapport de plantage illisible : " + ex.Message); }
    }

    static void OpenInExplorer(string file)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Notifier.Error(Loc.T("Impossible d'ouvrir le dossier du rapport")); }
    }

    /// <summary>Une erreur d'interface ne doit pas faire perdre le deck : on la consigne et on continue.</summary>
    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            Log.Error("Erreur inattendue de l'interface", e.Exception);
            // Une erreur qui se répète à chaque tick d'une minuterie ne doit pas inonder l'écran de messages identiques ; le texte est humain, le détail est au journal
            if (ShouldNotify(e.Exception.GetType().FullName + e.Exception.Message, Environment.TickCount64))
            {
                var windows = _services?.GetService<IAppWindows>();
                Notifier.Post(new Notice(UnexpectedErrorMessage, NoticeKind.Error, windows == null ? null : Loc.T("Diagnostic"), windows == null ? null : () => windows.OpenSettings("diagnostic")));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Le gestionnaire d'erreurs de l'interface a lui-même échoué", ex);   // jamais d'exception hors de ce gestionnaire : ce serait fatal
        }
    }

    static string? _lastErrorKey;
    static long _lastErrorTick;

    /// <summary>Vrai si ce message d'erreur n'a pas déjà été affiché dans les 5 dernières secondes.</summary>
    static bool ShouldNotify(string key, long nowTick)
    {
        if (key == _lastErrorKey && nowTick - _lastErrorTick < 5000) return false;
        _lastErrorKey = key;
        _lastErrorTick = nowTick;
        return true;
    }
}
