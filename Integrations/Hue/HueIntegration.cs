using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations.Hue;

/// <summary>
/// Philips Hue par l'API CLIP v2 du pont (HTTPS local, en-tête <c>hue-application-key</c>) : allumer, éteindre, régler la
/// luminosité d'une lumière ou d'une pièce, activer une scène. L'état (allumé ou éteint) est relevé toutes les 2 s.
/// Documentation : https://developers.meethue.com/develop/hue-api-v2/. Le pont présente un certificat signé par l'autorité Hue,
/// que Windows ne connaît pas : il est accepté pour l'adresse du pont configurée, et uniquement pour elle.
/// </summary>
public sealed class HueIntegration : PolledHttpIntegration, IPairableIntegration
{
    /// <summary>Identifiant et type d'action.</summary>
    public const string IntegrationId = "hue";
    sealed record Target(string Kind, string Id, string Name, bool On, int? Brightness);

    string _origin = "";
    IntegrationSettings? _settings;
    List<Target> _targets = new();
    Dictionary<string, string> _scenes = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public override string Id => IntegrationId;
    /// <inheritdoc/>
    public override string Name => "Philips Hue";
    /// <inheritdoc/>
    public override string Category => "Philips Hue";
    /// <inheritdoc/>
    public override string Icon => "Lightbulb24";
    /// <inheritdoc/>
    public override string Help => Loc.T("Indique l'adresse IP du pont Hue (application Hue ou routeur), puis clique sur « Associer » après avoir appuyé sur le gros bouton du pont. Nécessite un pont Hue de deuxième génération (carré) à jour.");
    /// <inheritdoc/>
    protected override TimeSpan PollInterval => TimeSpan.FromSeconds(2);

    /// <inheritdoc/>
    public override IReadOnlyList<SettingField> Fields { get; } = new[]
    {
        new SettingField("host", Loc.T("Adresse IP du pont"), SettingKind.Text, null, Loc.T("Exemple : 192.168.1.20.")),
        new SettingField("appkey", Loc.T("Clé d'application"), SettingKind.Secret, null, Loc.T("Remplie par le bouton « Associer ».")),
    };

    /// <inheritdoc/>
    public override IReadOnlyList<IntegrationCommand> Commands { get; } = new[]
    {
        new IntegrationCommand("toggle", Loc.T("Allumer / éteindre"), Loc.T("Bascule une lumière ou une pièce ; le voyant est plein quand elle est allumée."), Loc.T("le nom de la lumière ou de la pièce"), true, "on.{arg}", "Lightbulb24", "#B45309"),
        new IntegrationCommand("on", Loc.T("Allumer"), Loc.T("Allume une lumière ou une pièce."), Loc.T("le nom de la lumière ou de la pièce"), true, "on.{arg}", "Lightbulb24", "#B45309"),
        new IntegrationCommand("off", Loc.T("Éteindre"), Loc.T("Éteint une lumière ou une pièce."), Loc.T("le nom de la lumière ou de la pièce"), true, null, "LightbulbFilament24", "#334155"),
        new IntegrationCommand("brightness", Loc.T("Luminosité"), Loc.T("Règle la luminosité de 0 à 100 d'une lumière ou d'une pièce, ou la change de façon relative."), Loc.T("« nom=valeur » (Salon=40, Salon=+10)"), true, null, "BrightnessHigh24", "#B45309"),
        new IntegrationCommand("scene", Loc.T("Activer une scène"), Loc.T("Active une scène Hue."), Loc.T("le nom de la scène"), true, null, "Color24", "#7C3AED"),
    };

    /// <inheritdoc/>
    public string PairLabel => Loc.T("Associer au pont");
    /// <inheritdoc/>
    public string PairHelp => Loc.T("Appuie sur le bouton du pont Hue, puis clique sur « Associer » dans les 30 secondes.");
    /// <inheritdoc/>
    public string PairedSecretField => "appkey";

    /// <summary>https toujours, sauf « http » demandé pour la machine locale (essais) : la clé d'application ne circule jamais en clair sur le réseau.</summary>
    internal static string SchemeFor(IntegrationSettings settings)
    {
        var host = settings.Get("host");
        bool local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (System.Net.IPAddress.TryParse(host, out var ip) && System.Net.IPAddress.IsLoopback(ip));
        return local && settings.Get("scheme").Equals("http", StringComparison.OrdinalIgnoreCase) ? "http" : "https";
    }

    static string Origin(IntegrationSettings settings) => $"{SchemeFor(settings)}://{settings.Get("host")}{(settings.Get("port").Length > 0 ? ":" + settings.Get("port") : "")}";

    /// <inheritdoc/>
    protected override HttpClient CreateClient(IntegrationSettings settings)
    {
        var host = settings.Get("host");
        if (host.Length == 0) throw new InvalidOperationException(Loc.T("Indique l'adresse IP du pont Hue"));
        var handler = new HttpClientHandler
        {
            // Certificat de l'autorité Hue : accepté pour l'adresse du pont configurée, et pour elle seule
            ServerCertificateCustomValidationCallback = (message, _, _, _) => string.Equals(message.RequestUri?.Host, host, StringComparison.OrdinalIgnoreCase),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        if (settings.Secret("appkey").Length == 0) { client.Dispose(); throw new InvalidOperationException(Loc.T("Clé d'application manquante : clique sur « Associer » après avoir appuyé sur le bouton du pont")); }
        client.DefaultRequestHeaders.Add("hue-application-key", settings.Secret("appkey"));
        return client;
    }

    /// <inheritdoc/>
    protected override string Unreachable(HttpRequestException ex) => ex.StatusCode switch
    {
        null => Loc.T("Le pont Hue ne répond pas. Vérifie son adresse IP et qu'il est sur le même réseau que ce PC."),
        System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized => Loc.T("Clé d'application refusée : refais l'association (bouton du pont puis « Associer »)"),
        System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable => Loc.T("Le pont Hue reçoit trop de demandes : réessaie dans un instant"),
        System.Net.HttpStatusCode.NotFound => Loc.T("Cet appareil ne connaît pas l'API Hue v2 : vérifie l'adresse IP, puis mets le pont à jour dans l'application Hue"),
        { } code => Loc.F($"Le pont Hue a répondu {(int)code} : redémarre-le s'il ne revient pas tout seul"),
    };

    static JsonNode? Parse(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException ex) { throw new InvalidOperationException(Loc.T("Cet appareil n'est pas un pont Hue : vérifie l'adresse IP"), ex); }
    }

    async Task<JsonArray> GetAsync(string resource, CancellationToken cancellation)
    {
        using var response = await Http.GetAsync($"{_origin}/clip/v2/resource/{resource}", cancellation);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(cancellation))?["data"]?.AsArray() ?? new JsonArray();
    }

    /// <inheritdoc/>
    protected override async Task PollAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        _settings = settings;
        _origin = Origin(settings);
        var lights = await GetAsync("light", cancellation);
        var rooms = await GetAsync("room", cancellation);
        var groups = await GetAsync("grouped_light", cancellation);
        var scenes = await GetAsync("scene", cancellation);

        var targets = new List<Target>();
        foreach (var light in lights)
            if (light?["metadata"]?["name"]?.GetValue<string>() is { } name)
                targets.Add(new Target("light", light["id"]!.GetValue<string>(), name, light["on"]?["on"]?.GetValue<bool>() == true, (int?)light["dimming"]?["brightness"]?.GetValue<double>()));
        var groupById = groups.Where(g => g != null).ToDictionary(g => g!["id"]!.GetValue<string>(), g => g!);
        foreach (var room in rooms)
        {
            var name = room?["metadata"]?["name"]?.GetValue<string>();
            var rid = room?["services"]?.AsArray().FirstOrDefault(s => s?["rtype"]?.GetValue<string>() == "grouped_light")?["rid"]?.GetValue<string>();
            if (name != null && rid != null && groupById.TryGetValue(rid, out var group))
                targets.Add(new Target("grouped_light", rid, name, group["on"]?["on"]?.GetValue<bool>() == true, (int?)group["dimming"]?["brightness"]?.GetValue<double>()));
        }
        _targets = targets;
        _scenes = scenes.Where(s => s?["metadata"]?["name"] != null).GroupBy(s => s!["metadata"]!["name"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First()!["id"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase);

        var values = new List<KeyValuePair<string, string>> { KeyValuePair.Create("anyon", targets.Any(t => t.On) ? "true" : "false") };
        foreach (var t in targets)
        {
            values.Add(KeyValuePair.Create("on." + t.Name, t.On ? "true" : "false"));
            if (t.Brightness is { } b) values.Add(KeyValuePair.Create("brightness." + t.Name, b.ToString(CultureInfo.InvariantCulture)));
        }
        SetValues(values);
    }

    Target Find(string name) =>
        _targets.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(Loc.F($"Lumière ou pièce introuvable : « {name} ». Disponibles : {string.Join(", ", _targets.Select(t => t.Name).Take(12))}"));

    async Task PutAsync(string path, JsonObject body, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{_origin}/clip/v2/resource/{path}") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, cancellation);
        var text = await response.Content.ReadAsStringAsync(cancellation);
        if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
            response.EnsureSuccessStatusCode();   // message de Unreachable : clé à refaire, attente
        var errors = Parse(text)?["errors"]?.AsArray();
        if (!response.IsSuccessStatusCode || errors is { Count: > 0 })
            throw new InvalidOperationException(Loc.T("Le pont Hue a refusé : ") + (errors?.FirstOrDefault()?["description"]?.GetValue<string>() ?? $"code {(int)response.StatusCode}"));
    }

    static string PathOf(Target t) => $"{t.Kind}/{t.Id}";

    /// <inheritdoc/>
    public override Task<string?> ExecuteAsync(string command, string? argument, CancellationToken cancellation) => TranslateAsync(() => RunAsync(command, argument, cancellation), cancellation);

    async Task<string?> RunAsync(string command, string? argument, CancellationToken cancellation)
    {
        string message;
        switch (command.ToLowerInvariant())
        {
            case "toggle":
            {
                var t = Find(RequireArgument(argument, Loc.T("le nom de la lumière ou de la pièce")));
                await PutAsync(PathOf(t), new JsonObject { ["on"] = new JsonObject { ["on"] = !t.On } }, cancellation);
                message = t.On ? Loc.F($"{t.Name} éteint") : Loc.F($"{t.Name} allumé"); break;
            }
            case "on":
            case "off":
            {
                var t = Find(RequireArgument(argument, Loc.T("le nom de la lumière ou de la pièce")));
                bool on = command.Equals("on", StringComparison.OrdinalIgnoreCase);
                await PutAsync(PathOf(t), new JsonObject { ["on"] = new JsonObject { ["on"] = on } }, cancellation);
                message = on ? Loc.F($"{t.Name} allumé") : Loc.F($"{t.Name} éteint"); break;
            }
            case "brightness":
            {
                var spec = RequireArgument(argument, Loc.T("« nom=valeur »"));
                var cut = spec.LastIndexOf('=');
                if (cut <= 0 || cut == spec.Length - 1) throw new ArgumentException(Loc.T("Écris « nom=valeur », par exemple Salon=40 ou Salon=+10"));
                var t = Find(spec[..cut].Trim());
                var text = spec[(cut + 1)..].Trim();
                if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) throw new ArgumentException(Loc.T("La luminosité doit être un nombre de 0 à 100 (ou +10, -10)"));
                var level = Math.Clamp(text.StartsWith('+') || text.StartsWith('-') ? (t.Brightness ?? 0) + n : n, 0, 100);
                var body = new JsonObject { ["dimming"] = new JsonObject { ["brightness"] = level } };
                if (level > 0 && !t.On) body["on"] = new JsonObject { ["on"] = true };
                await PutAsync(PathOf(t), body, cancellation);
                message = Loc.F($"{t.Name} : {level} %"); break;
            }
            case "scene":
            {
                var name = RequireArgument(argument, Loc.T("le nom de la scène"));
                if (!_scenes.TryGetValue(name, out var id)) throw new InvalidOperationException(Loc.F($"Scène introuvable : « {name} ». Disponibles : {string.Join(", ", _scenes.Keys.Take(12))}"));
                await PutAsync($"scene/{id}", new JsonObject { ["recall"] = new JsonObject { ["action"] = "active" } }, cancellation);
                message = Loc.F($"Scène : {_scenes.Keys.First(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))}"); break;
            }
            default: throw new ArgumentException(Loc.F($"Commande Hue inconnue : « {command} »"));
        }
        if (_settings != null) await RefreshNowAsync(_settings, cancellation);
        return message;
    }

    /// <inheritdoc/>
    public async Task<string> PairAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        var host = settings.Get("host");
        if (host.Length == 0) throw new InvalidOperationException(Loc.T("Indique d'abord l'adresse IP du pont Hue"));
        using var http = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (message, _, _, _) => string.Equals(message.RequestUri?.Host, host, StringComparison.OrdinalIgnoreCase),
        }) { Timeout = TimeSpan.FromSeconds(8) };
        var body = new JsonObject { ["devicetype"] = "streamdak#" + Environment.MachineName, ["generateclientkey"] = true };
        string text;
        try
        {
            using var response = await http.PostAsync($"{Origin(settings)}/api", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), cancellation);
            text = await response.Content.ReadAsStringAsync(cancellation);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellation.IsCancellationRequested) { throw new InvalidOperationException(Loc.T("Le pont Hue ne répond pas. Vérifie son adresse IP et qu'il est sur le même réseau que ce PC."), ex); }
        var first = (Parse(text) as JsonArray)?.FirstOrDefault();
        if (first?["success"]?["username"]?.GetValue<string>() is { Length: > 0 } key) return key;
        var type = first?["error"]?["type"]?.GetValue<int>();
        throw new InvalidOperationException(type == 101 ? Loc.T("Le bouton du pont n'a pas été pressé : appuie dessus, puis réessaie dans les 30 secondes.")
            : first?["error"]?["description"]?.GetValue<string>() ?? Loc.T("Le pont Hue a refusé l'association"));
    }
}