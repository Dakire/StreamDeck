using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using StreamDak.Integrations;
using StreamDak.Integrations.Notion;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Notion contre un faux serveur : authentification, requêtes envoyées, erreurs lisibles, limite de débit.</summary>
public class TaskServiceTests
{
    const string Token = "pk_secret_de_test";

    static IntegrationSettings For(FakeHttpServer server, params (string, string)[] more)
    {
        var values = new Dictionary<string, string> { ["baseurl"] = $"http://localhost:{server.Port}/api" };
        foreach (var (k, v) in more) values[k] = v;
        return new IntegrationSettings { Values = values, Secrets = new Dictionary<string, string> { ["token"] = Token } };
    }

    static SeenRequest Last(FakeHttpServer server, string pathStart) => server.Requests.Last(r => r.PathAndQuery.StartsWith(pathStart, StringComparison.Ordinal));

    // ---------------------------------------------------------------- Notion

    [Fact]
    public async Task NotionAddsRowsAndChangesStatusWithTheConfiguredPropertyNames()
    {
        using var server = new FakeHttpServer();
        server.Handler = r => r.PathAndQuery switch
        {
            "/api/users/me" => (200, """{"object":"user"}"""),
            "/api/pages" => (200, """{"id":"p1"}"""),
            "/api/pages/page-1" => (200, "{}"),
            _ => (404, "{}"),
        };
        using var notion = new NotionIntegration();
        await notion.ConnectAsync(For(server, ("database", "db-1"), ("titleprop", "Nom"), ("statusprop", "Statut")), CancellationToken.None);

        var me = Last(server, "/api/users/me");
        Assert.Equal("Bearer " + Token, me.Headers["Authorization"]);
        Assert.Equal("2022-06-28", me.Headers["Notion-Version"]);

        Assert.Equal("Ligne ajoutée : Réunion lundi", await notion.ExecuteAsync("page", "Réunion lundi", default));
        var created = JsonNode.Parse(Last(server, "/api/pages").Body)!;
        Assert.Equal("db-1", created["parent"]!["database_id"]!.GetValue<string>());
        Assert.Equal("Réunion lundi", created["properties"]!["Nom"]!["title"]![0]!["text"]!["content"]!.GetValue<string>());

        await notion.ExecuteAsync("status", "page-1=Terminé", default);
        var patch = Last(server, "/api/pages/page-1");
        Assert.Equal("PATCH", patch.Method);
        Assert.Equal("Terminé", JsonNode.Parse(patch.Body)!["properties"]!["Statut"]!["status"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task NotionTellsHowLongToWaitWhenRateLimited()
    {
        using var server = new FakeHttpServer();
        int calls = 0;
        server.Handler = r => r.PathAndQuery == "/api/users/me" ? (200, "{}") : (++calls == 1 ? (429, "{}") : (200, "{}"));
        using var notion = new NotionIntegration();
        await notion.ConnectAsync(For(server, ("database", "db")), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ExecuteAsync("page", "x", default));
        Assert.Contains("limite le nombre de requêtes", ex.Message);
    }

    [Fact]
    public async Task ARefusedTokenFailsTheConnectionWithoutEchoingTheToken()
    {
        using var server = new FakeHttpServer();
        server.Handler = _ => (401, """{"message":"API token is invalid."}""");
        using var notion = new NotionIntegration();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ConnectAsync(For(server), CancellationToken.None));
        Assert.Contains("refuse le jeton", ex.Message);
        Assert.DoesNotContain(Token, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, notion.Error ?? "", StringComparison.Ordinal);
        Assert.Equal(ConnectionState.Error, notion.State);
    }

    [Theory]
    [InlineData(503, "<html>", "en panne ou en maintenance (code 503)")]
    [InlineData(401, """{"code":"unauthorized","message":"API token is invalid. pk_secret_de_test"}""", "a expiré ou a été révoqué")]
    [InlineData(403, """{"code":"restricted_resource","message":"x"}""", "notion.so/my-integrations")]
    [InlineData(404, """{"code":"object_not_found","message":"x"}""", "connecte l'intégration à la base")]
    [InlineData(409, "{}", "réessaie")]
    [InlineData(400, """{"code":"validation_error","message":"Nom is not a property that exists. pk_secret_de_test"}""", "(Nom is not a property that exists. ***)")]
    [InlineData(400, "[]", "Notion a répondu 400")]
    public async Task EveryNotionFailureSaysWhatToDoWithoutEchoingTheToken(int status, string body, string expected)
    {
        using var server = new FakeHttpServer { Handler = _ => (200, "{}") };
        using var notion = new NotionIntegration();
        await notion.ConnectAsync(For(server, ("database", "db")), CancellationToken.None);
        server.Handler = _ => (status, body);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ExecuteAsync("page", "x", default));
        Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain(Token, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotionRepeatsTheWaitAskedByTheServiceAndReportsALostNetwork()
    {
        var server = new FakeHttpServer { Handler = _ => (200, "{}") };
        using var notion = new NotionIntegration();
        await notion.ConnectAsync(For(server, ("database", "db")), CancellationToken.None);
        server.Handler = _ => (429, "{}");
        server.ReplyHeaders["Retry-After"] = "7";
        Assert.Contains("réessaie dans 7 s", (await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ExecuteAsync("page", "x", default))).Message);
        server.Dispose();
        Assert.Contains("vérifie la connexion Internet", (await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ExecuteAsync("page", "x", default))).Message);
    }

    [Fact]
    public async Task ConnectingWithoutATokenAsksForIt()
    {
        using var notion = new NotionIntegration();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => notion.ConnectAsync(new IntegrationSettings(), CancellationToken.None));
        Assert.Contains("jeton", ex.Message);
    }

    [Fact]
    public void EveryCommandIsDescribedAndTheirTokensAreSecrets()
    {
        foreach (IIntegration i in new IIntegration[] { new NotionIntegration() })
        {
            Assert.All(i.Commands, c => { Assert.NotEmpty(c.Label); Assert.NotEmpty(c.Description); Assert.True(Enum.TryParse(c.Icon, out Wpf.Ui.Controls.SymbolRegular _), $"{i.Id}.{c.Name} : icône {c.Icon}"); });
            Assert.Equal(SettingKind.Secret, i.Fields.First(f => f.Key == "token").Kind);
            (i as IDisposable)?.Dispose();
        }
    }
}
