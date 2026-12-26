using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace StreamDak;

/// <summary>
/// Enregistre le document 300 ms après la dernière modification et le recharge à chaud quand <c>config.json</c> change
/// ailleurs (éditeur de texte, synchronisation). Ses propres écritures sont reconnues par le hachage du contenu.
/// À utiliser depuis le thread d'interface. Le thread d'interface ne fait que sérialiser (un instantané immuable) : l'écriture sur disque
/// est confiée à un écrivain unique du pool de threads, qui fusionne les instantanés successifs (seul le dernier compte).
/// </summary>
public sealed class ConfigPersistence : IDisposable
{
    readonly DeckDocument _doc;
    readonly ILogger<ConfigPersistence> _log;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly DispatcherTimer _reloadTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>Chiffrement des secrets encore en clair (première lecture, valeur saisie à la main) : tentée dès que <see cref="ConfigSecrets.MayEncrypt"/> l'accepte.</summary>
    readonly DispatcherTimer _protectTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly object _gate = new();     // état de l'écrivain
    readonly object _ioGate = new();   // une écriture à la fois, et jamais un instantané plus ancien après un plus récent
    FileSystemWatcher? _watcher;
    bool _dirty, _suppressSave, _failureNotified, _disposed;
    string? _pendingJson;
    long _pendingVersion, _version, _writtenVersion;
    bool _writing;
    Task _writer = Task.CompletedTask; // dernière écriture confiée au pool (thread d'interface seul)
    int _failures;                     // échecs d'écriture consécutifs (une panne : lecture seule, disque plein, fichier verrouillé)

    /// <summary>Délai de base entre deux écritures, et entre deux nouvelles tentatives après un échec (doublé à chaque échec).</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);
    /// <summary>Plus long délai entre deux tentatives pendant une panne : le journal et le disque ne sont pas sollicités en boucle.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Délai avant la tentative suivante après <paramref name="failures"/> échecs consécutifs : 300 ms doublés, 30 s au plus.</summary>
    public static TimeSpan RetryDelay(int failures) =>
        TimeSpan.FromMilliseconds(Math.Min(MaxRetryDelay.TotalMilliseconds, SaveDelay.TotalMilliseconds * Math.Pow(2, Math.Clamp(failures, 0, 16))));

    /// <summary>Message affiché quand config.json ne peut pas être écrit : ce qui se passe et quoi faire, sans texte technique.</summary>
    public static string SaveFailedMessage =>
        Loc.T("Impossible d'enregistrer la configuration (fichier en lecture seule, disque plein ou dossier inaccessible). Tes modifications sont gardées en mémoire et seront enregistrées dès que possible.");

    /// <summary>Échecs d'écriture consécutifs (tests).</summary>
    internal int ConsecutiveFailures { get { lock (_gate) return _failures; } }

    /// <summary>S'abonne au document et démarre la surveillance de <c>config.json</c>.</summary>
    public ConfigPersistence(DeckDocument doc, ILogger<ConfigPersistence> log)
    {
        _doc = doc;
        _log = log;
        _doc.Changed += OnChanged;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _saveTimer.Interval = SaveDelay; QueueWrite(); };
        _reloadTimer.Tick += async (_, _) => { _reloadTimer.Stop(); await ReloadIfExternalAsync(); };
        _protectTimer.Tick += (_, _) => ProtectSecrets();
        StartWatcher();
        WatchPlainSecrets();
    }

    /// <summary>Le fichier lu contient un secret de requête web en clair : il sera réécrit chiffré, une fois.</summary>
    void WatchPlainSecrets()
    {
        if (ConfigSecrets.Protector != null && ConfigStore.HasPlainSecretsOnDisk) _protectTimer.Start();
    }

    /// <summary>Réécrit config.json pour chiffrer ce qui est en clair (sans effet si le contenu est déjà le bon). Un seul essai, réussi ou non : jamais de boucle d'écriture.</summary>
    internal void ProtectSecrets()
    {
        if (_disposed) { _protectTimer.Stop(); return; }
        if (!ConfigSecrets.MayEncrypt()) return;   // premier démarrage d'une mise à jour pas encore confirmé : nouvel essai dans 2 s
        if (_reloadTimer.IsEnabled) return;        // le fichier vient encore de changer : relu d'abord, sinon cette écriture effacerait la modification
        _protectTimer.Stop();
        _dirty = true;
        QueueWrite();
    }

    string Snapshot(DeckConfig config)
    {
        var json = ConfigStore.SerializeForDisk(config);
        if (ConfigSecrets.TakeFailure()) Notifier.Error(ConfigSecrets.FailedMessage);
        if (!ConfigSecrets.MayEncrypt() && ConfigSecrets.HasUnprotected(config)) _protectTimer.Start();   // saisi avant la confirmation du premier démarrage
        return json;
    }

    void OnChanged(DocumentChange change)
    {
        if (_suppressSave) return;
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Écrit immédiatement, sur ce thread, les modifications en attente (fermeture, rechargement demandé, tests).</summary>
    public void Flush()
    {
        DrainWriter();
        if (!_dirty) return;
        string json;
        long version;
        lock (_gate) { json = Snapshot(_doc.Config); version = ++_version; _pendingJson = null; }
        try
        {
            WriteSnapshot(json, version);
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dirty = true;
            _saveTimer.Interval = RetryDelay(ReportFailure(ex));   // nouvel essai, de plus en plus espacé
            _saveTimer.Start();
        }
    }

    /// <summary>Écrit sur place l'instantané en attente (pas encore repris par l'écrivain) et attend l'écriture en cours : rien n'est perdu à la fermeture.</summary>
    void DrainWriter()
    {
        string? json;
        long version;
        lock (_gate) { json = _pendingJson; version = _pendingVersion; _pendingJson = null; }
        if (json != null)
        {
            try { WriteSnapshot(json, version); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = ReportFailure(ex); _dirty = true; return; }
        }
        _writer.Wait();   // un instantané déjà repris par l'écrivain, mais pas encore écrit, serait sinon manqué ; WriteLoop ne lève rien et n'attend jamais ce thread
        lock (_gate) { if (_failures > 0) _dirty = true; }   // son échec n'est signalé que plus tard à ce thread : dernier essai tout de suite
    }

    /// <summary>Prend l'instantané sur le thread d'interface puis confie l'écriture à l'écrivain du pool.</summary>
    void QueueWrite()
    {
        if (!_dirty || _disposed) return;
        string json = Snapshot(_doc.Config);
        _dirty = false;
        lock (_gate)
        {
            _pendingJson = json;
            _pendingVersion = ++_version;
            if (_writing) return;     // l'écrivain en cours reprendra ce dernier instantané
            _writing = true;
        }
        _writer = Task.Run(WriteLoop);
    }

    void WriteLoop()
    {
        while (true)
        {
            string json;
            long version;
            lock (_gate)
            {
                if (_pendingJson == null) { _writing = false; return; }
                json = _pendingJson;
                version = _pendingVersion;
                _pendingJson = null;
            }
            try { WriteSnapshot(json, version); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lock (_gate) _writing = false;
                ScheduleRetry(ReportFailure(ex));
                return;
            }
            catch (Exception ex)
            {
                // Erreur imprévue : même traitement qu'une panne d'écriture (nouvel essai), jamais une modification perdue en silence
                lock (_gate) _writing = false;
                ScheduleRetry(ReportFailure(ex));
                return;
            }
        }
    }

    void WriteSnapshot(string json, long version)
    {
        lock (_ioGate)
        {
            if (version < _writtenVersion) return;   // un instantané plus récent est déjà écrit
            ConfigStore.SaveJson(json);
            _writtenVersion = version;
        }
        bool recovered;
        lock (_gate) { recovered = _failures > 0; _failures = 0; _failureNotified = false; }
        if (recovered)
        {
            _log.LogInformation("Enregistrement de config.json rétabli");
            _ui.BeginInvoke(() => Notifier.Success(Loc.T("Configuration de nouveau enregistrée")));
        }
    }

    /// <summary>Nouvel essai depuis le thread d'interface, après un délai qui grandit avec les échecs.</summary>
    void ScheduleRetry(int failures) => _ui.BeginInvoke(() =>
    {
        _dirty = true;
        if (_disposed) return;
        _saveTimer.Stop();
        _saveTimer.Interval = RetryDelay(failures);
        _saveTimer.Start();
    });

    /// <summary>Une seule notification par panne (sinon une toast toutes les 300 ms tant que le disque refuse).</summary>
    /// <summary>Compte l'échec ; journal et message une seule fois par panne (puis une ligne toutes les 100 tentatives). Retourne le nombre d'échecs consécutifs.</summary>
    int ReportFailure(Exception ex)
    {
        bool first;
        int failures;
        lock (_gate) { first = !_failureNotified; _failureNotified = true; failures = ++_failures; }
        if (first || failures % 100 == 0) _log.LogError(ex, "Sauvegarde impossible (tentative {Failures})", failures);
        if (first) _ui.BeginInvoke(() => Notifier.Error(SaveFailedMessage));
        return failures;
    }

    void StartWatcher()
    {
        try
        {
            _watcher = new FileSystemWatcher(ConfigStore.Dir, Path.GetFileName(ConfigStore.FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
            void Changed(object? s, FileSystemEventArgs e) =>
                Application.Current?.Dispatcher.BeginInvoke(() => { _reloadTimer.Stop(); _reloadTimer.Start(); });
            _watcher.Changed += Changed;
            _watcher.Created += Changed;
            _watcher.Renamed += (s, e) => Changed(s, e);
        }
        // Le deck fonctionne sans rechargement automatique (le menu « Recharger » reste disponible), mais on le consigne
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _log.LogError(ex, "Surveillance de config.json impossible : rechargement à chaud désactivé");
        }
    }

    /// <summary>Relecture et hachage du fichier hors du thread d'interface : seule une vraie modification externe recharge.</summary>
    async Task ReloadIfExternalAsync()
    {
        try
        {
            if (_disposed) return;
            bool own = await Task.Run(ConfigStore.IsOwnWrite);
            if (!own && !_disposed) ReloadFromDisk();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Surveillance de config.json : lecture impossible");
        }
    }

    /// <summary>Relit config.json (modification externe ou demande de l'utilisateur) ; une configuration invalide est refusée sans rien perdre.</summary>
    public void ReloadFromDisk()
    {
        try
        {
            // Des modifications non enregistrées passent d'abord sur le disque : la relecture qui suit ne les perd pas, mais elle ne voit
            // alors pas la modification externe (elle est écrasée par la nôtre). On le dit au lieu de le taire.
            if (_dirty)
            {
                _log.LogWarning("Modification externe de config.json ignorée : des changements locaux non enregistrés ont été écrits à la place");
                Flush();
                Notifier.Info(Loc.T("Modification externe ignorée : des changements non enregistrés ont été conservés"));
                return;
            }
            // Fichier renommé ou supprimé pendant que le deck tourne : le charger recréerait la configuration par défaut à la place des profils
            if (!File.Exists(ConfigStore.FilePath))
            {
                _log.LogWarning("config.json absent : la configuration en cours est enregistrée de nouveau");
                _dirty = true;
                Flush();
                if (!_dirty) Notifier.Info(Loc.T("config.json avait disparu : ta configuration actuelle a été enregistrée de nouveau"));
                return;
            }
            var result = ConfigStore.LoadWithInfo();
            _suppressSave = true;
            try { _doc.Reset(result.Config); }
            finally { _suppressSave = false; }
            WatchPlainSecrets();
            if (result.LockedActions > 0) Notifier.Warning(result.Warnings[0]);
            else Notifier.Info(Loc.T("Configuration rechargée"));
        }
        catch (Exception ex)
        {
            Notifier.Error(Loc.T("Config invalide : ") + ex.Message);
            _log.LogError(ex, "Rechargement de la configuration refusé");
        }
    }

    /// <summary>Enregistre ce qui reste et arrête la surveillance (fermeture de l'application).</summary>
    public void Dispose()
    {
        _saveTimer.Stop();
        _reloadTimer.Stop();
        _protectTimer.Stop();
        Flush();
        _disposed = true;
        _watcher?.Dispose();
        _doc.Changed -= OnChanged;
    }
}
