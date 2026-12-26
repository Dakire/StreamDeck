using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using StreamDak.Actions;
using StreamDak.Integrations;
using StreamDak.Integrations.Discord;
using StreamDak.Integrations.ElgatoLight;
using StreamDak.Integrations.Google;
using StreamDak.Integrations.Hue;
using StreamDak.Integrations.Notifications;
using StreamDak.Integrations.Sonar;
using StreamDak.Integrations.Notion;
using StreamDak.Integrations.Obs;
using StreamDak.Integrations.Twitch;
using StreamDak.Integrations.WindowsSystem;
using StreamDak.Integrations.Teams;
using StreamDak.Platform.Windows;

namespace StreamDak;

/// <summary>Formate chaque ligne du journal puis masque ce qui ressemble à un secret (<see cref="LogRedactor"/>) : message et exception.</summary>
sealed class RedactingFormatter : Serilog.Formatting.ITextFormatter
{
    readonly Serilog.Formatting.Display.MessageTemplateTextFormatter _inner;

    public RedactingFormatter(string outputTemplate) { _inner = new(outputTemplate, System.Globalization.CultureInfo.InvariantCulture); }

    public void Format(Serilog.Events.LogEvent logEvent, TextWriter output)
    {
        using var buffer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        _inner.Format(logEvent, buffer);
        output.Write(LogRedactor.Redact(buffer.ToString()));
    }
}

/// <summary>Branche la façade <see cref="Log"/> du Core sur Serilog.</summary>
sealed class SerilogSink : ILogSink
{
    readonly Serilog.ILogger _logger;

    public SerilogSink(Serilog.ILogger logger) { _logger = logger; }

    /// <summary>Libère le journal Serilog : la file asynchrone est vidée dans le fichier (idempotent avec la libération du conteneur).</summary>
    public void Flush() => (_logger as IDisposable)?.Dispose();

    /// <inheritdoc/>
    public void Write(LogSeverity severity, string message, Exception? exception)
    {
        switch (severity)
        {
            case LogSeverity.Info: _logger.Information(exception, "{Message}", message); break;
            case LogSeverity.Warning: _logger.Warning(exception, "{Message}", message); break;
            default: _logger.Error(exception, "{Message}", message); break;
        }
    }
}

/// <summary>
/// Racine de composition : construit le conteneur de services de l'application (journal, document, plateforme, moteur
/// d'actions, persistance, fenêtres). Les tests construisent le même conteneur, en simulation, sur un dossier temporaire.
/// Conteneur d'injection seul, sans l'hôte générique (Microsoft.Extensions.Hosting) : l'application n'a ni service de
/// fond ni configuration externe à gérer, et l'hôte coûtait environ 40 ms au démarrage (voir ADR 0007).
/// </summary>
public static class AppHost
{
    /// <summary>Fichier du journal dans le dossier de configuration (1 Mo au maximum, 3 fichiers conservés).</summary>
    public const string LogFileName = "streamdak.log";
    const long LogMaxBytes = 1_000_000;
    const int LogFilesKept = 3;

    /// <summary>
    /// Niveau du journal : variable <c>STREAMDAK_LOG_LEVEL</c> (<c>warning</c> pour un journal plus court, <c>info</c> par défaut). Les diagnostics détaillés
    /// restent derrière leurs propres variables (<c>STREAMDAK_TOUCHLOG=1</c> pour le toucher) : jamais des milliers de lignes par défaut.
    /// </summary>
    internal static Serilog.Events.LogEventLevel LogLevelFromEnvironment() => ToSerilog(LogLevels.Effective(LogLevelVariable, null));

    /// <summary>Variable d'environnement du niveau du journal (prioritaire sur la configuration).</summary>
    internal static string? LogLevelVariable => Environment.GetEnvironmentVariable("STREAMDAK_LOG_LEVEL");

    /// <summary>Interrupteur du niveau : le réglage des paramètres s'applique sans redémarrer.</summary>
    internal static readonly Serilog.Core.LoggingLevelSwitch LogLevelSwitch = new();

    static Serilog.Events.LogEventLevel ToSerilog(string? level) => level switch
    {
        LogLevels.Debug => Serilog.Events.LogEventLevel.Debug,
        LogLevels.Warning => Serilog.Events.LogEventLevel.Warning,
        "error" => Serilog.Events.LogEventLevel.Error,
        _ => Serilog.Events.LogEventLevel.Information,
    };

    /// <summary>Applique le niveau de la configuration (<c>LogLevel</c>), sauf si la variable d'environnement en impose un.</summary>
    public static void ApplyLogLevel(string? configured)
    {
        var level = ToSerilog(LogLevels.Effective(LogLevelVariable, configured));
        if (LogLevelSwitch.MinimumLevel == level) return;
        LogLevelSwitch.MinimumLevel = level;
        Log.Info($"Niveau du journal : {level}");
    }

    /// <summary>
    /// Construit le conteneur : journal, configuration, document, plateforme (réelle ou simulée), moteur d'actions,
    /// sauvegarde automatique, apparence et fenêtres. Doit être appelé sur le thread d'interface, après
    /// <c>ConfigStore.UseDirectory</c> éventuel. Libérer le conteneur enregistre les modifications en attente et interrompt
    /// les actions en cours.
    /// </summary>
    public static ServiceProvider Build(AppOptions options)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        LogLevelSwitch.MinimumLevel = LogLevelFromEnvironment();
        var serilog = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LogLevelSwitch)
            // Écriture asynchrone : un Log.* depuis le thread d'interface ne fait plus d'accès disque (file bornée, les plus anciens messages sont perdus si le disque bloque)
            .WriteTo.Async(a => a.File(new RedactingFormatter("{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3} {Message:lj}{NewLine}{Exception}"),
                Path.Combine(ConfigStore.Dir, LogFileName), fileSizeLimitBytes: LogMaxBytes, rollOnFileSizeLimit: true,
                retainedFileCountLimit: LogFilesKept, shared: true), bufferSize: 10_000)
            .CreateLogger();
        Log.Sink = new SerilogSink(serilog);
        long tLog = clock.ElapsedMilliseconds;

        // Secrets de config.json (ADR 0050), avant la première lecture. Rien de nouveau n'est chiffré tant que le premier démarrage d'une mise à jour n'est pas
        // confirmé : la version précédente, si le script la remet en place (ADR 0038), retrouve son fichier intact.
        ConfigSecrets.Protector = WindowsPlatform.CreateSecretProtector();
        var pending = Path.Combine(UpdateWorkDirectory(), UpdateApplier.PendingMarker);
        ConfigSecrets.MayEncrypt = () => !File.Exists(pending);

        var services = new ServiceCollection();
        services.AddLogging(b => Microsoft.Extensions.Logging.LoggingBuilderExtensions.SetMinimumLevel(b, Microsoft.Extensions.Logging.LogLevel.Trace).AddSerilog(serilog, dispose: true));   // Serilog décide (LogLevelSwitch)

        services.AddSingleton(options);
        services.AddSingleton(_ => StartupLoader.Load());
        services.AddSingleton(sp => StartupLoader.CreateDocument(sp.GetRequiredService<StartupResult>()));
        services.AddSingleton<GridState>();
        services.AddSingleton(_ => new ToggleStateStore(ConfigStore.Dir));   // états des bascules : state.json, hors config.json

        services.AddSingleton(_ => CreatePlatform(options));
        // Raccourcis globaux : simulés avec --simulate (aucune touche réellement réservée), sinon RegisterHotKey sur un thread dédié
        services.AddSingleton<StreamDak.Hotkeys.IHotkeyService>(_ => options.Simulate ? new StreamDak.Hotkeys.SimulatedHotkeyService() : WindowsPlatform.CreateHotkeyService());
        services.AddSingleton<StreamDak.Hotkeys.GlobalHotkeyRegistry>();
        services.AddSingleton(_ =>
        {
            return StreamDak.Actions.ActionHttp.CreateClient();   // sans redirections automatiques ; le moteur gère le délai de chaque étape
        });
        // Un gestionnaire par type d'action ; les intégrations en ajoutent d'autres de la même façon
        foreach (var handler in BuiltInActions.All) services.AddSingleton(handler);
        services.AddSingleton(sp => new ActionRegistry(sp.GetServices<IActionHandler>()));
        services.AddSingleton(sp =>
        {
            // Conditions des étapes (ADR 0049) : données d'intégration et bascules, lues au moment de l'appui
            var (doc, toggles) = (sp.GetRequiredService<DeckDocument>(), sp.GetRequiredService<ToggleStateStore>());
            string? Data(string key) => sp.GetRequiredService<IntegrationManager>().GetValue(key);
            return new ActionEngine(new ActionContext
            {
                Platform = sp.GetRequiredService<PlatformServices>(),
                Http = sp.GetRequiredService<HttpClient>(),
                ReadData = Data,
                ReadToggle = id => StepConditions.ToggleState(doc.Config, id, Data, toggles),
            }, sp.GetRequiredService<ActionRegistry>());
        });

        // Intégrations : chaque connecteur est un IIntegration du conteneur et fournit son type d'action
        services.AddSingleton<ISecretStore>(_ => new DpapiSecretStore(ConfigStore.Dir));
        services.AddSingleton(sp => new IntegrationManager(sp.GetServices<IIntegration>(), sp.GetRequiredService<DeckDocument>(), sp.GetRequiredService<ISecretStore>()));

        // Identifiants déjà pris (types d'action de StreamDak et intégrations livrées) : un plugin ne peut pas les reprendre
        var takenIds = new HashSet<string>(BuiltInActions.All.Select(h => h.Type), StringComparer.OrdinalIgnoreCase);
        AddIntegration<ObsIntegration>(services, takenIds);
        AddIntegration<ElgatoLightIntegration>(services, takenIds);
        AddIntegration<HueIntegration>(services, takenIds);
        AddIntegration<WindowsSystemIntegration>(services, takenIds);
        AddIntegration<TeamsIntegration>(services, takenIds);
        AddIntegration<NotionIntegration>(services, takenIds);
        AddIntegration<TwitchIntegration>(services, takenIds);
        AddIntegration<GoogleIntegration>(services, takenIds);
        AddIntegration<NotificationIntegration>(services, takenIds);
        AddIntegration<SonarIntegration>(services, takenIds);
        AddIntegration<DiscordIntegration>(services, takenIds);
        AddPlugins(services, takenIds);

        services.AddSingleton<IDisplayService, WindowsDisplayService>();
        services.AddSingleton<DisplayService>();
        services.AddSingleton<SessionLock>();   // session verrouillée : le deck se met au repos comme masqué
        services.AddSingleton<ConfigPersistence>();
        services.AddSingleton<AppearanceService>();
        services.AddSingleton<TaskbarBadgeService>();   // pastille de la barre des tâches (total de non lus), attachée par MainWindow
        services.AddSingleton<IAppWindows, AppWindows>();
        // Éditeur intégré au deck (mode édition) : le deck le crée à l'entrée du mode et le libère à la sortie
        services.AddSingleton<Func<StreamDak.ViewModels.IEditorShell, StreamDak.ViewModels.EditorViewModel>>(sp =>
            shell => ActivatorUtilities.CreateInstance<StreamDak.ViewModels.EditorViewModel>(sp, shell));
        // Widgets de données (IWidget) : un par ligne ; leur description est dans WidgetTypes.All (un test vérifie la correspondance)
        services.AddSingleton<IWidget, DiskWidget>();
        services.AddSingleton<IWidget, NetworkWidget>();
        services.AddSingleton<IWidget, PingWidget>();
        services.AddSingleton<IWidget, ServiceStatusWidget>();
        services.AddSingleton<IWidget, WeatherWidget>();
        services.AddSingleton<IWidget, NextEventWidget>();
        services.AddSingleton<IWidget, CounterWidget>();
        services.AddSingleton<IWidget>(_ => new BatteryWidget(options.Simulate ? () => new BatteryState(true, 76, false, TimeSpan.FromMinutes(190)) : WindowsPlatform.ReadBattery));
        services.AddSingleton<IWidget, UptimeWidget>();
        services.AddSingleton<IWidget>(sp => new AudioDevicesWidget(sp.GetRequiredService<PlatformServices>().Audio));
        services.AddSingleton<IWidget, NowPlayingWidget>();
        services.AddSingleton<IWidget, FeedWidget>();
        services.AddSingleton(sp => new WidgetRegistry(sp.GetServices<IWidget>()));
        // Badges de notifications : services connus + ceux de notifications.json, suivis dans des pages WebView2 cachées (seulement si le connecteur est activé)
        services.AddSingleton(_ => NotificationProviders.Load(ConfigStore.Dir));
        services.AddSingleton<INotificationWatcher>(sp => new WebNotificationWatcher(sp.GetRequiredService<DeckDocument>(), sp.GetRequiredService<NotificationProviders>()));
        // Mises à jour par les releases GitHub (réglages dans update.json, dépôt par défaut dans update.defaults.json : rien n'est écrit en dur)
        services.AddSingleton(_ => CreateUpdateService(options));
        services.AddSingleton<IApiShell, ApiShell>();
        services.AddSingleton<LocalApi>();
        // Télécommande du téléphone (ADR 0045) : rien n'écoute tant que RemoteService.Start n'est pas appelé et que le réglage n'est pas activé
        services.AddSingleton(sp => new StreamDak.Remote.RemoteAccess(sp.GetRequiredService<ISecretStore>()));
        services.AddSingleton<RemoteDeck>();
        services.AddSingleton<RemoteService>();
        services.AddSingleton<IPcInspector>(_ => options.Simulate ? new SimulatedPcInspector() : WindowsPlatform.CreatePcInspector());   // paramètres : logiciels présents, pare-feu

        long tRegistered = clock.ElapsedMilliseconds;
        var sp = services.BuildServiceProvider();
        long tBuilt = clock.ElapsedMilliseconds;
        // Services qui agissent dès leur création (apparence, sauvegarde, validation des raccourcis) : instanciés ici,
        // dans cet ordre, avant l'ouverture de la première fenêtre
        Log.Info($"Démarrage (dossier {ConfigStore.Dir}{(options.Simulate ? ", simulation" : "")})");
        ActionValidator.Keyboard = sp.GetRequiredService<PlatformServices>().Keyboard;
        // Niveau du journal choisi dans les paramètres, et suivi au rechargement à chaud de config.json
        var document = sp.GetRequiredService<DeckDocument>();
        ApplyLogLevel(document.Config.LogLevel);
        document.Changed += _ => ApplyLogLevel(document.Config.LogLevel);
        // Catalogue : les catégories d'intégrations suivent l'ordre choisi dans les paramètres
        foreach (var integration in IntegrationOrder.Sort(sp.GetServices<IIntegration>(), sp.GetRequiredService<DeckDocument>().Config.IntegrationOrder, i => i.Id))
        {
            var captured = integration;
            ActionValidator.RegisterExternalType(captured.Id, a => IntegrationAction.Validate(captured, a));
            if (captured.Id == "sonar") ActionCatalog.Register(captured.Category, captured.Icon, StreamDak.Audio.LevelOptions.SonarSliderEntries());   // curseurs tactiles en tête de la catégorie
            ActionCatalog.Register(captured.Category, captured.Icon, IntegrationCatalog.Entries(captured));
        }
        sp.GetRequiredService<AppearanceService>();
        sp.GetRequiredService<ConfigPersistence>();
        sp.GetRequiredService<IntegrationManager>().Start();
        // Images des boutons décodées hors du thread d'interface : la première grille les trouve prêtes
        _ = IconStore.PreloadAsync(sp.GetRequiredService<DeckDocument>().Config.Profiles
            .SelectMany(p => p.Pages.SelectMany(pg => DeckDocument.AllButtons(pg.Buttons)))
            .Select(b => b.ImagePath).ToList());
        // Anciennes icônes d'applications en 32 px : remplacées par leur version 256 px, hors du thread d'interface (jamais en simulation : tests, essais)
        if (!options.Simulate && System.Windows.Application.Current?.Dispatcher is { } ui) IconUpgrade.Start(sp.GetRequiredService<DeckDocument>(), ui);
        Log.Info($"Services prêts en {clock.ElapsedMilliseconds} ms (journal {tLog}, déclarations {tRegistered - tLog}, conteneur {tBuilt - tRegistered})");
        return sp;
    }

    /// <summary>Enregistre un connecteur : lui-même, comme <see cref="IIntegration"/>, et son type d'action.</summary>
    static void AddIntegration<T>(IServiceCollection services, HashSet<string> takenIds) where T : class, IIntegration
    {
        services.AddSingleton<T>();
        services.AddSingleton<IIntegration>(sp => sp.GetRequiredService<T>());
        services.AddSingleton<IActionHandler>(sp => new IntegrationAction(sp.GetRequiredService<T>()));
        takenIds.Add(IdOf(typeof(T)));
    }


    static string IdOf(Type type)
    {
        var probe = (IIntegration)Activator.CreateInstance(type)!;
        try { return probe.Id; }
        finally { (probe as IDisposable)?.Dispose(); }
    }

    /// <summary>Ajoute les intégrations des plugins posés dans le dossier <c>plugins</c> (code de confiance, voir <see cref="PluginLoader"/>).</summary>
    static void AddPlugins(IServiceCollection services, HashSet<string> takenIds)
    {
        var report = PluginLoader.LoadAll(Path.Combine(ConfigStore.Dir, PluginLoader.FolderName), PluginTrust.Open(Path.Combine(ConfigStore.Dir, PluginLoader.FolderName)));
        services.AddSingleton(report);   // affiché dans Paramètres › Plugins
        foreach (var plugin in report.Loaded)
        {
            foreach (var type in plugin.Integrations)
            {
                string id;
                try { id = IdOf(type); }
                catch (Exception ex)
                {
                    Log.Warn($"Plugin « {plugin.Name} » : {type.Name} ignoré, construction impossible ({ex.Message})");
                    report.AddProblem(plugin.Name, plugin.ContentHash, Loc.F($"{type.Name} ne démarre pas ({ex.Message})"));
                    continue;
                }
                if (!takenIds.Add(id))
                {
                    Log.Warn($"Plugin « {plugin.Name} » : {type.Name} ignoré, l'identifiant « {id} » est déjà pris");
                    report.AddProblem(plugin.Name, plugin.ContentHash, Loc.F($"l'identifiant « {id} » est déjà pris"));
                    continue;
                }
                services.AddSingleton(type);
                services.AddSingleton<IIntegration>(sp => (IIntegration)sp.GetRequiredService(type));
                services.AddSingleton<IActionHandler>(sp => new IntegrationAction((IIntegration)sp.GetRequiredService(type)));
            }
        }
    }

    /// <summary>
    /// Dossier de travail des mises à jour. Hors installation, avec un dossier de configuration imposé (essais, tests), il reste dans ce dossier et ne touche pas au vrai profil local.
    /// </summary>
    static string UpdateWorkDirectory() => Environment.GetEnvironmentVariable("STREAMDAK_DATA_DIR") is { Length: > 0 }
        ? Path.Combine(ConfigStore.Dir, "updates")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StreamDak", "updates");

    /// <summary>Service de mises à jour : API GitHub (redirections HTTPS permises), téléchargement sans redirection automatique (chacune est contrôlée), signature Authenticode de Windows.</summary>
    static UpdateService CreateUpdateService(AppOptions options)
    {
        var current = UpdateEnvironment.CurrentVersion();
        var work = UpdateWorkDirectory();
        var environment = new UpdateEnvironment(ConfigStore.Dir, AppContext.BaseDirectory, work, current, Environment.ProcessPath ?? "", Environment.ProcessId);
        var api = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 3 }) { Timeout = Timeout.InfiniteTimeSpan };
        // Bornes du téléchargement : connexion 15 s, silence du serveur (UpdateDownloader.StallTimeout) ; pas de durée totale, une ligne lente va au bout
        var download = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        IUpdateApplier applier = options.Simulate ? new SimulatedApplier() : new UpdateApplier();
        return new UpdateService(environment, new UpdateChecker(api, current), new UpdateDownloader(download, current), WindowsPlatform.CreateSignatureVerifier(), applier,
            () => Application.Current?.Dispatcher.BeginInvoke(() => Application.Current.Shutdown()));
    }

    /// <summary>Mode « --simulate » : l'installation est annoncée, jamais lancée.</summary>
    sealed class SimulatedApplier : IUpdateApplier
    {
        public void Launch(UpdatePlan plan) => Log.Info($"Simulation : installation de {Path.GetFileName(plan.Installer)} non lancée");
    }

    static PlatformServices CreatePlatform(AppOptions options)
    {
        if (!options.Simulate) return WindowsPlatform.Create();
        var sim = new SimulatedPlatform();
        sim.Performed += what => Application.Current?.Dispatcher.BeginInvoke(() => Notifier.Info(Loc.T("Simulation : ") + what));
        return sim.Services;
    }
}
