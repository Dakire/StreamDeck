using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations;

/// <summary>
/// Base des intégrations qui parlent HTTP à un appareil ou un logiciel local : un client, un relevé périodique de l'état,
/// des erreurs réseau traduites en messages lisibles, et la perte de connexion détectée quand le relevé échoue plusieurs fois.
/// </summary>
public abstract class PolledHttpIntegration : IntegrationBase, IBackgroundAware, IDisposable
{
    /// <summary>Nombre de relevés consécutifs en échec avant de déclarer la connexion perdue (un relevé raté isolé est toléré).</summary>
    public const int FailuresBeforeLoss = 3;

    HttpClient? _http;
    CancellationTokenSource? _poll;

    /// <summary>Client HTTP de la connexion en cours.</summary>
    protected HttpClient Http => _http ?? throw new InvalidOperationException(Loc.F($"{Name} n'est pas connecté"));
    /// <summary>Intervalle entre deux relevés d'état.</summary>
    protected abstract TimeSpan PollInterval { get; }

    volatile bool _slow;
    /// <summary>Facteur appliqué à <see cref="PollInterval"/> quand le deck est masqué ou en mode économie ; un dérivé qui ralentit lui-même rend 1.</summary>
    protected virtual int BackgroundFactor => 10;

    /// <summary>Deck masqué ou mode économie : les relevés s'espacent (un appareil que personne ne regarde n'a pas besoin d'être interrogé toutes les 2 s).</summary>
    public virtual void SetBackground(bool background) => _slow = background;

    /// <summary>Crée le client HTTP (les dérivés peuvent fournir un gestionnaire, par exemple pour un certificat auto-signé).</summary>
    protected virtual HttpClient CreateClient(IntegrationSettings settings) => new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Lit l'état de l'appareil et publie les valeurs ; lève une exception si l'appareil ne répond pas.</summary>
    protected abstract Task PollAsync(IntegrationSettings settings, CancellationToken cancellation);

    /// <inheritdoc/>
    protected sealed override async Task ConnectCoreAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        _http = CreateClient(settings);
        try { await PollTranslatedAsync(settings, cancellation); }
        catch { _http.Dispose(); _http = null; throw; }
        _poll = new CancellationTokenSource();
        var token = _poll.Token;
        _ = Task.Run(() => PollLoopAsync(settings, token), CancellationToken.None);
    }

    Task<bool> PollTranslatedAsync(IntegrationSettings settings, CancellationToken cancellation) =>
        TranslateAsync(async () => { await PollAsync(settings, cancellation); return true; }, cancellation);

    /// <summary>Exécute un échange avec l'appareil et remplace une erreur réseau par <see cref="Unreachable"/> : un relevé et une commande disent la même chose.</summary>
    protected async Task<T> TranslateAsync<T>(Func<Task<T>> exchange, CancellationToken cancellation)
    {
        try { return await exchange(); }
        catch (HttpRequestException ex) { throw new InvalidOperationException(Unreachable(ex), ex); }
        catch (TaskCanceledException ex) when (!cancellation.IsCancellationRequested) { throw new InvalidOperationException(Unreachable(new HttpRequestException(ex.Message, ex)), ex); }   // adresse sans appareil : le plus souvent un délai dépassé
    }

    /// <summary>Message affiché quand l'appareil est injoignable, ne répond pas à temps ou répond par une erreur (<c>StatusCode</c>) ; les dérivés précisent où vérifier.</summary>
    protected virtual string Unreachable(HttpRequestException ex) => Loc.F($"{Name} ne répond pas : vérifie qu'il est allumé et son adresse dans les réglages");

    async Task PollLoopAsync(IntegrationSettings settings, CancellationToken stop)
    {
        int failures = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(_slow ? PollInterval * BackgroundFactor : PollInterval, stop);
                try { await PollTranslatedAsync(settings, stop); failures = 0; }
                catch (Exception ex) when (!stop.IsCancellationRequested)   // JSON ou format inattendu compris : sinon la boucle mourait en laissant « Connecté »
                {
                    if (++failures >= FailuresBeforeLoss) { ConnectionLost(ex.Message); return; }
                }
            }
        }
        catch (OperationCanceledException) { /* arrêt demandé */ }
    }

    /// <inheritdoc/>
    protected override Task DisconnectCoreAsync()
    {
        _poll?.Cancel();
        _poll?.Dispose();
        _poll = null;
        _http?.Dispose();
        _http = null;
        return Task.CompletedTask;
    }

    /// <summary>Force un relevé tout de suite (après une commande, pour que le voyant suive sans attendre).</summary>
    protected async Task RefreshNowAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        try { await PollTranslatedAsync(settings, cancellation); }
        catch (Exception ex) when (!cancellation.IsCancellationRequested) { Log.Warn($"{Name} : relevé après commande en échec : {ex.Message}"); }   // le prochain relevé périodique réessaiera
    }

    /// <summary>Libère le client et arrête le relevé.</summary>
    public void Dispose()
    {
        DisconnectCoreAsync().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }
}