using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations.Notion;

/// <summary>
/// Notion par son API (https://developers.notion.com/reference) : ajouter une ligne à une base de données et changer le statut d'une page.
/// Jeton d'une intégration interne ; l'intégration doit être connectée à la base (menu « ⋯ › Connexions »). Notion limite à
/// environ 3 requêtes par seconde : au-delà, le délai à attendre est affiché.
/// </summary>
public sealed class NotionIntegration : RestIntegrationBase
{
    /// <summary>Identifiant et type d'action.</summary>
    public const string IntegrationId = "notion";
    string _database = "", _titleProperty = "Name", _statusProperty = "Status";

    /// <inheritdoc/>
    public override string Id => IntegrationId;
    /// <inheritdoc/>
    public override string Name => "Notion";
    /// <inheritdoc/>
    public override string Category => "Notion";
    /// <inheritdoc/>
    public override string Icon => "Notebook24";
    /// <inheritdoc/>
    public override string Help => Loc.T("Crée une intégration interne sur notion.so/my-integrations, copie son jeton ici, puis connecte-la à ta base de données (⋯ › Connexions). L'identifiant de la base est le long nombre de son adresse.");
    /// <inheritdoc/>
    protected override string DefaultBaseUrl => "https://api.notion.com/v1";

    /// <inheritdoc/>
    public override IReadOnlyList<SettingField> Fields { get; } = new[]
    {
        new SettingField("token", Loc.T("Jeton de l'intégration"), SettingKind.Secret, null, Loc.T("Commence par ntn_ ou secret_.")),
        new SettingField("database", Loc.T("Base de données"), SettingKind.Text, null, Loc.T("Identifiant de la base où ajouter des lignes.")),
        new SettingField("titleprop", Loc.T("Propriété du titre"), SettingKind.Text, "Name", Loc.T("Nom de la colonne titre de la base (« Nom » dans une base en français).")),
        new SettingField("statusprop", Loc.T("Propriété du statut"), SettingKind.Text, "Status", Loc.T("Nom de la colonne de type Statut.")),
    };

    /// <inheritdoc/>
    public override IReadOnlyList<IntegrationCommand> Commands { get; } = new[]
    {
        new IntegrationCommand("page", Loc.T("Nouvelle ligne"), Loc.T("Ajoute une ligne à la base de données."), Loc.T("le titre de la ligne"), true, null, "DocumentAdd24", "#334155"),
        new IntegrationCommand("status", Loc.T("Changer le statut"), Loc.T("Change la propriété Statut d'une page."), Loc.T("« identifiant de la page=statut »"), true, null, "CheckmarkCircle24", "#334155"),
    };

    /// <inheritdoc/>
    protected override void Configure(HttpClient http, string token)
    {
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + token);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Notion-Version", "2022-06-28");
    }

    /// <inheritdoc/>
    protected override async Task VerifyAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        _database = settings.Get("database");
        _titleProperty = settings.Get("titleprop", "Name");
        _statusProperty = settings.Get("statusprop", "Status");
        await SendAsync(HttpMethod.Get, "users/me", null, cancellation);
    }

    /// <inheritdoc/>
    protected override string Describe(HttpResponseMessage response, string body) => response.StatusCode switch
    {
        HttpStatusCode.NotFound => Loc.T("Notion ne trouve pas la base ou la page : vérifie son identifiant, et connecte l'intégration à la base (⋯ › Connexions)"),
        HttpStatusCode.Forbidden => Loc.T("Notion refuse l'accès : donne à l'intégration le droit d'insérer et de modifier du contenu sur notion.so/my-integrations"),
        HttpStatusCode.Conflict => Loc.T("Notion est occupé par une autre modification : réessaie dans un instant"),
        HttpStatusCode.BadRequest when ErrorDetail(body) is { Length: > 0 } detail => Loc.F($"Notion refuse la demande ({detail}) : vérifie l'identifiant et le nom des colonnes dans les réglages Notion"),
        _ => base.Describe(response, body),
    };

    /// <inheritdoc/>
    public override async Task<string?> ExecuteAsync(string command, string? argument, CancellationToken cancellation)
    {
        switch (command.ToLowerInvariant())
        {
            case "page":
            {
                var title = RequireArgument(argument, Loc.T("le titre de la ligne"));
                if (_database.Length == 0) throw new InvalidOperationException(Loc.T("Renseigne la base de données dans les réglages Notion"));
                var body = new JsonObject
                {
                    ["parent"] = new JsonObject { ["database_id"] = _database },
                    ["properties"] = new JsonObject
                    {
                        [_titleProperty] = new JsonObject { ["title"] = new JsonArray(new JsonObject { ["text"] = new JsonObject { ["content"] = title } }) },
                    },
                };
                await SendAsync(HttpMethod.Post, "pages", body, cancellation);
                return Loc.F($"Ligne ajoutée : {title}");
            }
            case "status":
            {
                var (page, status) = SplitPair(argument, Loc.T("identifiant de la page=statut"));
                var body = new JsonObject
                {
                    ["properties"] = new JsonObject { [_statusProperty] = new JsonObject { ["status"] = new JsonObject { ["name"] = status } } },
                };
                await SendAsync(HttpMethod.Patch, $"pages/{Uri.EscapeDataString(page)}", body, cancellation);
                return Loc.F($"Statut « {status} »");
            }
            default: throw new ArgumentException(Loc.F($"Commande Notion inconnue : « {command} »"));
        }
    }
}
