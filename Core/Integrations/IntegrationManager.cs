using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations;

/// <summary>
/// Cycle de vie des intégrations : connecte celles qui sont activées dans la configuration, reconnecte avec une attente
/// croissante (2 s, 4 s… 60 s), applique les changements de réglages sans redémarrer, expose leurs états. Une intégration qui
/// échoue ne bloque ni l'interface ni les autres : chacune a sa propre boucle, son délai de connexion et ses journaux.
/// </summary>
public sealed class IntegrationManager : IDisposable
{
    /// <summary>Attente maximale d'une connexion, sauf si l'intégration en demande une autre (<see cref="IIntegration.ConnectTimeout"/>).</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    /// <summary>Durée de connexion stable à partir de laquelle l'attente repart de zéro (sinon un service qui tombe aussitôt serait retenté toutes les 2 s).</summary>
    public static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(30);
    /// <summary>Délai global de l'arrêt : les intégrations se déconnectent en parallèle, ce qui reste est abandonné.</summary>
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);
    /// <summary>Attentes successives entre deux tentatives ; la dernière se répète.</summary>
    public static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(32), TimeSpan.FromSeconds(60),
    };

    sealed class Runner
    {
        public required CancellationTokenSource Cts { get; init; }
        public required string Fingerprint { get; set; }
        public Task Loop { get; set; } = Task.CompletedTask;
    }

    readonly DeckDocument _doc;
    readonly ISecretStore _secrets;
    readonly Func<TimeSpan, CancellationToken, Task> _delay;
    readonly Dictionary<string, IIntegration> _integrations;
    readonly Dictionary<string, Runner> _runners = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    bool _disposed;

    /// <summary>Crée le gestionnaire ; <paramref name="delay"/> remplace l'attente entre deux tentatives (tests).</summary>
    public IntegrationManager(IEnumerable<IIntegration> integrations, DeckDocument doc, ISecretStore secrets,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _doc = doc;
        _secrets = secrets;
        _delay = delay ?? Task.Delay;
        _integrations = integrations.ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var integration in _integrations.Values)
        {
            integration.StateChanged += () => StateChanged?.Invoke(integration);
            integration.ValuesChanged += keys => ValuesChanged?.Invoke(keys.Select(k => integration.Id + "." + k).ToArray());
            if (integration is ISecretRotating rotating) rotating.SecretRotated += (field, value) => OnSecretRotated(integration, field, value);
        }
    }

    /// <summary>Secret renouvelé par l'intégration : enregistré chiffré ; l'empreinte de la boucle suit, pour qu'il ne relance pas la connexion qui vient de l'obtenir.</summary>
    void OnSecretRotated(IIntegration integration, string field, string value)
    {
        try { _secrets.Set(SecretKey(integration.Id, field), value); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // La connexion en cours continue avec le nouveau jeton ; au prochain démarrage il faudra peut-être se reconnecter
            Log.Error($"{integration.Name} : jeton renouvelé mais pas enregistré", ex);
            return;
        }
        lock (_gate)
        {
            if (!_disposed && _runners.TryGetValue(integration.Id, out var runner) && IsEnabled(integration.Id))
                runner.Fingerprint = Fingerprint(SettingsFor(integration));
        }
        Log.Info($"{integration.Name} : jeton renouvelé et enregistré");   // jamais sa valeur
    }

    /// <summary>Intégrations disponibles, dans l'ordre d'enregistrement.</summary>
    public IReadOnlyList<IIntegration> Integrations => _integrations.Values.ToList();

    /// <summary>L'état de connexion d'une intégration a changé (n'importe quel thread).</summary>
    public event Action<IIntegration>? StateChanged;

    /// <summary>Des valeurs d'état ont changé : clés qualifiées « id.clé » (n'importe quel thread).</summary>
    public event Action<IReadOnlyCollection<string>>? ValuesChanged;

    /// <summary>Le deck est visible (false) ou masqué (true) : les intégrations qui le savent ralentissent leurs relevés (<see cref="IBackgroundAware"/>).</summary>
    public void SetBackground(bool background)
    {
        foreach (var integration in _integrations.Values)
            if (integration is IBackgroundAware aware) aware.SetBackground(background);
    }

    /// <summary>Intégration d'identifiant donné, ou null.</summary>
    public IIntegration? Find(string? id) => id != null && _integrations.TryGetValue(id, out var i) ? i : null;

    /// <summary>true si l'intégration est activée dans la configuration.</summary>
    public bool IsEnabled(string id) => _doc.Config.Integrations?.TryGetValue(id, out var c) == true && c.Enabled;

    /// <summary>Commence à suivre la configuration : connecte les intégrations activées, puis applique chaque changement de réglages.</summary>
    public void Start()
    {
        MigratePlaintextSecrets();
        _doc.Changed += OnDocumentChanged;
        ApplyAll();
    }

    /// <summary>
    /// Un secret écrit en clair dans <c>config.json</c> (ancienne version, fichier édité à la main, profil importé) passe dans le magasin chiffré
    /// puis disparaît du fichier. Une valeur déjà présente dans le magasin n'est jamais écrasée. Retourne le nombre de secrets déplacés.
    /// </summary>
    public int MigratePlaintextSecrets()
    {
        var moved = new List<(string Integration, string Field)>();
        foreach (var integration in _integrations.Values)
        {
            var values = _doc.Config.Integrations?.GetValueOrDefault(integration.Id)?.Values;
            if (values == null) continue;
            foreach (var field in integration.Fields.Where(f => f.Kind == SettingKind.Secret))
            {
                var key = values.Keys.FirstOrDefault(k => string.Equals(k, field.Key, StringComparison.OrdinalIgnoreCase));
                if (key == null) continue;
                if (!string.IsNullOrEmpty(values[key]) && string.IsNullOrEmpty(_secrets.Get(SecretKey(integration.Id, field.Key))))
                {
                    try { _secrets.Set(SecretKey(integration.Id, field.Key), values[key]); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Log.Error($"{integration.Name} : secret laissé dans config.json, magasin inaccessible (réessayé au prochain démarrage)", ex);
                        continue;
                    }
                }
                moved.Add((integration.Id, key));
            }
        }
        if (moved.Count == 0) return 0;
        _doc.UpdateSettings(c =>
        {
            foreach (var (id, key) in moved)
            {
                var values = c.Integrations?.GetValueOrDefault(id)?.Values;
                values?.Remove(key);
                if (values is { Count: 0 }) c.Integrations![id].Values = null;
            }
        }, Loc.T("Secrets déplacés"));
        Log.Info($"{moved.Count} secret(s) trouvé(s) en clair dans la configuration : déplacés dans le magasin chiffré");   // jamais leur valeur
        return moved.Count;
    }

    void OnDocumentChanged(DocumentChange change)
    {
        if (change.Kind != ChangeKind.Content) ApplyAll();
    }

    /// <summary>Relit la configuration : démarre, arrête ou relance les intégrations dont les réglages ont changé.</summary>
    public void ApplyAll()
    {
        foreach (var integration in _integrations.Values) Apply(integration);
    }

    void Apply(IIntegration integration)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var enabled = IsEnabled(integration.Id);
            var settings = SettingsFor(integration);
            var fingerprint = enabled ? Fingerprint(settings) : "";
            _runners.TryGetValue(integration.Id, out var runner);
            if (runner != null && runner.Fingerprint == fingerprint) return;
            var previous = runner != null ? Stop(integration, runner) : Task.CompletedTask;
            if (!enabled) { _runners.Remove(integration.Id); return; }

            var cts = new CancellationTokenSource();
            var created = new Runner { Cts = cts, Fingerprint = fingerprint };
            // La nouvelle boucle attend la fin de l'ancienne (déconnexion comprise) : sinon la fermeture tardive de l'ancienne
            // coupait la connexion neuve
            created.Loop = Task.Run(async () => { await previous; await RunAsync(integration, settings, cts.Token); });
            _runners[integration.Id] = created;
        }
    }

    static Task Stop(IIntegration integration, Runner runner)
    {
        runner.Cts.Cancel();
        return Task.Run(async () =>
        {
            try { await runner.Loop; } catch (OperationCanceledException) { /* arrêt demandé */ }
            await integration.DisconnectAsync();
            runner.Cts.Dispose();
        });
    }

    async Task RunAsync(IIntegration integration, IntegrationSettings settings, CancellationToken stop)
    {
        int attempt = 0;
        string? lastFailure = null;
        // Un logiciel fermé échoue à chaque essai, toutes les minutes : la même raison n'est consignée qu'une fois, sinon elle chasse le reste du journal
        void Failed(string reason)
        {
            if (reason == lastFailure) return;
            lastFailure = reason;
            Log.Warn($"{integration.Name} : {reason}");
        }
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(integration.ConnectTimeout);
                await integration.ConnectAsync(settings, timeout.Token);
                Log.Info($"{integration.Name} : connecté");
                lastFailure = null;
                var connectedAt = Environment.TickCount64;
                await WaitForLossAsync(integration, stop);
                if (Environment.TickCount64 - connectedAt >= StableAfter.TotalMilliseconds) attempt = 0;
                if (stop.IsCancellationRequested) break;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (OperationCanceledException)
            {
                Failed(Loc.F($"connexion trop longue (plus de {integration.ConnectTimeout.TotalSeconds:0} s)"));
            }
            catch (Exception ex)
            {
                // Logiciel fermé, mauvais mot de passe… : attendu, pas une erreur de StreamDak ; consigné sans détail de pile
                Failed(Loc.T("connexion impossible : ") + ex.Message);
            }

            try { await integration.ReleaseAsync(); } catch (Exception ex) { Log.Warn($"{integration.Name} : {ex.Message}"); }
            var wait = Backoff[Math.Min(attempt++, Backoff.Length - 1)];
            wait += TimeSpan.FromMilliseconds(wait.TotalMilliseconds * 0.2 * Random.Shared.NextDouble());   // gigue : les intégrations ne se reconnectent pas toutes ensemble
            try { await _delay(wait, stop); }
            catch (OperationCanceledException) { break; }
        }
    }

    static async Task WaitForLossAsync(IIntegration integration, CancellationToken stop)
    {
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check() { if (integration.State != ConnectionState.Connected) lost.TrySetResult(); }
        integration.StateChanged += Check;
        try
        {
            Check();
            await lost.Task.WaitAsync(stop);
        }
        finally { integration.StateChanged -= Check; }
    }

    /// <summary>Réglages d'une intégration : valeurs de la configuration, secrets du magasin chiffré.</summary>
    public IntegrationSettings SettingsFor(IIntegration integration)
    {
        var cfg = _doc.Config.Integrations?.GetValueOrDefault(integration.Id);
        var values = new Dictionary<string, string>(cfg?.Values ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        var secrets = integration.Fields.Where(f => f.Kind == SettingKind.Secret)
            .ToDictionary(f => f.Key, f => _secrets.Get(SecretKey(integration.Id, f.Key)) ?? "", StringComparer.OrdinalIgnoreCase);
        return new IntegrationSettings { Values = values, Secrets = secrets };
    }

    /// <summary>Clé du magasin de secrets pour un champ secret d'une intégration.</summary>
    public static string SecretKey(string integrationId, string field) => $"integration.{integrationId}.{field}";

    static string Fingerprint(IntegrationSettings s) =>
        string.Join("|", s.Values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "=" + p.Value)
            .Concat(s.Secrets.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "#" + (p.Value.Length == 0 ? 0 : p.Value.GetHashCode()))));

    /// <summary>
    /// Essaie de se connecter avec ces réglages et dit si cela a marché. Si l'intégration est activée et connectée, le résultat
    /// est immédiat ; sinon elle se connecte puis se déconnecte (ou reste connectée si elle est activée).
    /// </summary>
    public async Task<string> TestAsync(string id, CancellationToken cancellation = default)
    {
        var integration = Find(id) ?? throw new ArgumentException(Loc.F($"Intégration inconnue : {id}"));
        if (IsEnabled(id) && integration.State == ConnectionState.Connected) return Loc.F($"{integration.Name} est connecté.");
        var settings = SettingsFor(integration);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(integration.ConnectTimeout);
        try
        {
            await integration.ConnectAsync(settings, timeout.Token);
            if (!IsEnabled(id)) await integration.DisconnectAsync();
            return Loc.F($"Connexion à {integration.Name} réussie.");
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException(Loc.F($"{integration.Name} ne répond pas (plus de {integration.ConnectTimeout.TotalSeconds:0} s)"));
        }
    }

    /// <summary>Valeur d'état « id.clé » (par exemple « obs.scene »), ou null si elle est inconnue ou si l'intégration n'est pas connectée.</summary>
    public string? GetValue(string qualifiedKey)
    {
        var dot = qualifiedKey.IndexOf('.');
        if (dot <= 0 || Find(qualifiedKey[..dot]) is not { State: ConnectionState.Connected } integration) return null;
        return integration.Values.TryGetValue(qualifiedKey[(dot + 1)..], out var v) ? v : null;
    }

    /// <summary>true si l'étape vise une intégration activée mais pas connectée (hors commandes qui marchent hors connexion) : la touche l'indique avant l'appui.</summary>
    public bool IsUnavailable(DeckAction action)
    {
        if (Find(action.Type) is not { } integration || !IsEnabled(integration.Id) || integration.State == ConnectionState.Connected) return false;
        return integration.Commands.FirstOrDefault(c => c.Name.Equals(action.Value, StringComparison.OrdinalIgnoreCase))?.Offline != true;
    }

    /// <summary>
    /// État de l'intégration visée par une entrée du catalogue, à afficher avant de la poser : « Désactivée » (à activer dans les paramètres),
    /// « Non connectée » (activée mais injoignable, hors commandes qui marchent hors connexion), ou null si tout est prêt ou sans intégration.
    /// </summary>
    public string? CatalogStatus(IEnumerable<DeckAction> actions)
    {
        foreach (var action in actions)
        {
            if (Find(action.Type) is not { } integration) continue;
            if (!IsEnabled(integration.Id)) return Loc.T("Désactivée");
            if (IsUnavailable(action)) return Loc.T("Non connectée");
        }
        return null;
    }

    /// <summary>
    /// État « actif » (voyant ON / OFF) d'une étape d'intégration : vrai, faux, ou null si la commande n'a pas d'état ou si
    /// l'intégration n'est pas connectée.
    /// </summary>
    public bool? StateOf(DeckAction action)
    {
        if (Find(action.Type) is not { State: ConnectionState.Connected } integration) return null;
        var command = integration.Commands.FirstOrDefault(c => c.Name.Equals(action.Value, StringComparison.OrdinalIgnoreCase));
        if (command?.StateKey is not { } key) return null;
        key = key.Replace("{arg}", action.Args?.Trim() ?? "", StringComparison.Ordinal);
        if (!integration.Values.TryGetValue(key, out var value)) return null;
        return value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1" || value.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Arrête toutes les intégrations (fermeture de l'application).</summary>
    public void Dispose()
    {
        List<(IIntegration, Runner)> running;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            running = _runners.Select(p => (_integrations[p.Key], p.Value)).ToList();
            _runners.Clear();
        }
        _doc.Changed -= OnDocumentChanged;
        foreach (var (_, runner) in running) runner.Cts.Cancel();
        // En parallèle et sur le pool (le thread d'interface ne sert pas de contexte aux attentes), sous une échéance globale
        var stops = running.Select(r => Task.Run(async () =>
        {
            try { await r.Item2.Loop; } catch (Exception) { /* annulé ou déjà en échec */ }
            try { await r.Item1.DisconnectAsync(); } catch (Exception) { /* déjà fermée */ }
        })).ToArray();
        try { Task.WaitAll(stops, ShutdownTimeout); } catch (AggregateException) { /* déjà consigné par chaque intégration */ }
        var late = stops.Count(t => !t.IsCompleted);
        if (late > 0) Log.Warn($"Arrêt : {late} intégration(s) n'ont pas fini de se déconnecter en {ShutdownTimeout.TotalSeconds:0} s");
    }
}