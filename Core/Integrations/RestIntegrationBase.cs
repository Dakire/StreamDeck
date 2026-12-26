using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations;

/// <summary>
/// Base des services web à jeton (gestionnaires de tâches) : un client HTTP, des requêtes JSON, et des erreurs traduites en messages
/// utiles (jeton refusé, limite de débit avec le délai à attendre, message du service). Pas de relevé périodique : ces services
/// limitent le nombre de requêtes, l'état n'est lu qu'à la connexion et les erreurs apparaissent à l'exécution des commandes.
/// </summary>
public abstract class RestIntegrationBase : IntegrationBase, IDisposable
{
    HttpClient? _http;

    /// <summary>Client de la connexion en cours.</summary>
    protected HttpClient Http => _http ?? throw new InvalidOperationException(Loc.F($"{Name} n'est pas connecté"));
    /// <summary>Adresse de base de l'API (le réglage caché « baseurl » la remplace, pour les tests).</summary>
    protected abstract string DefaultBaseUrl { get; }
    /// <summary>Jeton du service, en clair, jamais écrit au journal.</summary>
    protected string Token { get; private set; } = "";

    /// <summary>Message affiché quand aucun jeton n'est enregistré.</summary>
    protected virtual string MissingToken => Loc.F($"Renseigne le jeton {Name} dans les réglages de l'intégration");
    /// <summary>Message affiché quand le service est injoignable (pas de réseau, nom introuvable).</summary>
    protected string Unreachable => Loc.F($"{Name} est injoignable : vérifie la connexion Internet, puis réessaie");
    /// <summary>Message affiché quand le service ne répond pas à temps.</summary>
    protected string NoAnswer => Loc.F($"{Name} ne répond pas : réessaie dans un instant");

    /// <summary>Prépare les en-têtes d'authentification et de version du service.</summary>
    protected abstract void Configure(HttpClient http, string token);
    /// <summary>Complète une requête juste avant l'envoi (jeton d'accès à renouveler). Par défaut, rien : les en-têtes fixes de <see cref="Configure"/> suffisent.</summary>
    protected virtual Task AuthorizeAsync(HttpRequestMessage request, CancellationToken cancellation) => Task.CompletedTask;
    /// <summary>Vérifie le jeton et lit ce qu'il faut garder (utilisateur, équipe). Lève une exception à message clair en cas d'échec.</summary>
    protected abstract Task VerifyAsync(IntegrationSettings settings, CancellationToken cancellation);

    /// <inheritdoc/>
    protected sealed override async Task ConnectCoreAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        Token = settings.Secret("token");
        if (Token.Length == 0) throw new InvalidOperationException(MissingToken);
        var baseUrl = settings.GetLocalOverride("baseurl", DefaultBaseUrl).TrimEnd('/') + "/";
        _http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(15) };
        Configure(_http, Token);
        try { await VerifyAsync(settings, cancellation); }
        catch { _http.Dispose(); _http = null; throw; }
    }

    /// <summary>Envoie une requête JSON et retourne la réponse analysée (objet vide si le service ne répond rien).</summary>
    protected async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : path.TrimStart('/'));
        await AuthorizeAsync(request, cancellation);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, cancellation); }
        catch (HttpRequestException ex) { throw new InvalidOperationException(Unreachable, ex); }
        catch (TaskCanceledException) when (!cancellation.IsCancellationRequested) { throw new InvalidOperationException(NoAnswer); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellation);
            if (response.IsSuccessStatusCode)
            {
                if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
                try { return JsonNode.Parse(text) ?? new JsonObject(); }
                catch (JsonException) { throw new InvalidOperationException(Loc.F($"{Name} a répondu autre chose que du JSON")); }
            }
            throw new InvalidOperationException(Describe(response, text));
        }
    }

    /// <summary>
    /// Message pour une réponse d'erreur : la cause et ce qu'il faut faire (jeton à refaire, droit manquant, attente, panne du service), sinon le message du
    /// service. Les dérivés précisent les cas propres à leur service. Jamais le jeton.
    /// </summary>
    protected virtual string Describe(HttpResponseMessage response, string body)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return Loc.F($"{Name} refuse le jeton : il a expiré ou a été révoqué. Crées-en un autre et colle-le dans Paramètres › Intégrations › {Name}");
            case HttpStatusCode.Forbidden:
                return Loc.F($"{Name} refuse l'accès : il manque un droit au jeton (les droits nécessaires sont dans l'aide de l'intégration)");
            case HttpStatusCode.TooManyRequests:
                return RetryDelay(response) is { } wait ? Loc.F($"{Name} limite le nombre de requêtes : réessaie dans {(int)Math.Ceiling(wait.TotalSeconds)} s") : Loc.F($"{Name} limite le nombre de requêtes : réessaie dans un instant");
            case >= HttpStatusCode.InternalServerError:
                return Loc.F($"{Name} est en panne ou en maintenance (code {(int)response.StatusCode}) : réessaie dans quelques minutes");
        }
        var detail = ErrorDetail(body);
        return detail.Length > 0 ? Loc.F($"{Name} : {detail}") : Loc.F($"{Name} a répondu {(int)response.StatusCode}");
    }

    /// <summary>Attente demandée par le service (en-tête <c>Retry-After</c>, en secondes ou en date), ou null.</summary>
    protected virtual TimeSpan? RetryDelay(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? header?.Date - DateTimeOffset.UtcNow;
        return wait > TimeSpan.Zero ? wait : null;
    }

    /// <summary>Explication donnée par le service dans le corps de l'erreur (300 caractères au plus, sans le jeton), ou vide.</summary>
    protected string ErrorDetail(string body)
    {
        string detail = "";
        try
        {
            if (JsonNode.Parse(body) is JsonObject json)
                detail = json["err"]?.ToString() ?? (json["error"] is JsonObject error ? error["message"]?.ToString() : json["message"]?.ToString() ?? json["error"]?.ToString()) ?? "";
        }
        catch (JsonException) { /* corps non JSON */ }
        if (Token.Length > 0) detail = detail.Replace(Token, LogRedactor.Mask, StringComparison.Ordinal);
        detail = LogRedactor.Redact(detail).Trim();
        return detail.Length > 300 ? detail[..300] + "…" : detail;
    }

    /// <inheritdoc/>
    protected override Task DisconnectCoreAsync()
    {
        _http?.Dispose();
        _http = null;
        return Task.CompletedTask;
    }

    /// <summary>Libère le client HTTP.</summary>
    public void Dispose()
    {
        DisconnectCoreAsync().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    /// <summary>Découpe « gauche=droite » (premier signe égal) ou lève une erreur qui montre le format attendu.</summary>
    protected static (string Left, string Right) SplitPair(string? argument, string format)
    {
        var text = RequireArgument(argument, format);
        var eq = text.IndexOf('=');
        if (eq <= 0 || eq == text.Length - 1) throw new ArgumentException(Loc.F($"Écris {format}"));
        return (text[..eq].Trim(), text[(eq + 1)..].Trim());
    }
}
