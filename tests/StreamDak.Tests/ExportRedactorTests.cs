using System;
using System.IO;
using StreamDak.Actions;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Secrets des requêtes web masqués à l'export (AUDIT-3 7.4, Q1 option 2) ; config.json local inchangé.</summary>
public class ExportRedactorTests
{
    [Theory]
    [InlineData("https://discord.com/api/webhooks/1234/abcDEF-secret", "https://discord.com/api/webhooks/A_RESSAISIR")]
    [InlineData("https://hooks.slack.com/services/T000/B000/XXXX", "https://hooks.slack.com/services/A_RESSAISIR")]
    [InlineData("https://contoso.webhook.office.com/webhookb2/abc@def/IncomingWebhook/x/y", "https://contoso.webhook.office.com/webhookb2/A_RESSAISIR")]
    [InlineData("https://prod-01.westeurope.logic.azure.com/workflows/1/triggers/manual/paths/invoke?api-version=2016&sig=SECRET", "https://prod-01.westeurope.logic.azure.com/workflows/1/triggers/manual/paths/invoke?api-version=2016&sig=A_RESSAISIR")]
    [InlineData("http://192.168.1.10:8123/api/webhook/x?token=abc&room=salon", "http://192.168.1.10:8123/api/webhook/x?token=A_RESSAISIR&room=salon")]
    public void KnownWebhooksAndSecretParametersAreMasked(string url, string expected)
    {
        int count = 0;
        Assert.Equal(expected, ExportRedactor.RedactUrl(url, ref count));
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("https://api.example.org/lights?room=salon&code=FR")]
    [InlineData("https://")]
    [InlineData("pas une adresse")]
    public void OrdinaryAddressesAreLeftAlone(string url)
    {
        int count = 0;
        Assert.Equal(url, ExportRedactor.RedactUrl(url, ref count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void SecretHeadersKeepTheirNameButLoseTheirValue()
    {
        int count = 0;
        var headers = "Authorization: Bearer abc\nContent-Type: application/json\nx-api-key: k123";
        Assert.Equal("Authorization: A_RESSAISIR\nContent-Type: application/json\nx-api-key: A_RESSAISIR", ExportRedactor.RedactHeaders(headers, ref count));
        Assert.Equal(2, count);
    }

    static DeckProfile Profile() => new()
    {
        Name = "Webhooks",
        Pages =
        {
            new DeckPage { Name = "A", Buttons =
            {
                new DeckButton { Label = "Discord", Actions = { new DeckAction { Type = ActionTypes.Http, Value = "https://discord.com/api/webhooks/1/tok", Args = "{\"content\":\"hi\"}" } } },
                new DeckButton { Label = "API", Actions = { new DeckAction { Type = ActionTypes.Http, Value = "https://api.example.org/x", Headers = "Authorization: Bearer s3cret" } } },
                new DeckButton { Label = "Copier", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } },
            } },
        },
    };

    [Fact]
    public void AnExportedProfileContainsNoSecretAndTheImportAsksToReenterThem()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sd-redact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var original = Profile();
            var file = Path.Combine(dir, "p.streamdak");
            Assert.Equal(2, ProfilePackage.ExportProfile(original, file));
            Assert.Equal("https://discord.com/api/webhooks/1/tok", original.Pages[0].Buttons[0].Actions[0].Value);   // l'original n'est pas touché

            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
            using (var reader = new StreamReader(zip.GetEntry("profile.json")!.Open()))
            {
                var json = reader.ReadToEnd();
                Assert.DoesNotContain("tok", json, StringComparison.Ordinal);
                Assert.DoesNotContain("s3cret", json, StringComparison.Ordinal);
            }
            var pkg = ProfilePackage.Read(file);
            Assert.StartsWith("2 requêtes web", pkg.Warnings[0], StringComparison.Ordinal);
            var discord = pkg.Profile!.Pages[0].Buttons[0].Actions[0];
            Assert.True(ExportRedactor.HasMarker(discord));
            Assert.Contains(ActionValidator.Validate(discord, new DeckConfig(), null), i => i.Message.Contains("A_RESSAISIR", StringComparison.Ordinal));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async System.Threading.Tasks.Task AMaskedRequestIsNeverSent()
    {
        var action = new DeckAction { Type = ActionTypes.Http, Value = "https://discord.com/api/webhooks/A_RESSAISIR" };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new HttpAction().ExecuteAsync(action, null!, default));
        Assert.Contains("masqué", ex.Message, StringComparison.Ordinal);
    }
}
