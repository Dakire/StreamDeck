using System.Collections.Generic;
using System.Linq;
using StreamDak.Integrations;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Discord autorisé mais aucune touche ne l'utilisait : les raccourcis du catalogue deviennent des commandes de l'intégration.</summary>
[Collection("ui")]
public class DiscordButtonsTests
{
    readonly WpfHost _host;
    public DiscordButtonsTests(WpfHost host) { _host = host; }

    static DeckButton Key(string label, string hotkey) =>
        new() { Label = label, Color = "#123456", Actions = new List<DeckAction> { new() { Type = ActionTypes.Hotkey, Value = hotkey } } };

    static List<DeckButton> Discord(DeckDocument doc) =>
        doc.Config.Profiles.SelectMany(p => p.Pages).SelectMany(p => DeckDocument.AllButtons(p.Buttons)).Where(b => b.Actions.Any(a => a.Type == "discord")).ToList();

    [Fact]
    public void TheCatalogueShortcutsBecomeRealCommandsInPlaceAndCanBeUndone()
    {
        var doc = new DeckDocument(ConfigStore.DefaultConfig());
        var buttons = doc.ActiveProfile.Pages[0].Buttons;
        // Les titres et raccourcis viennent du catalogue lui-même : s'il change, ce test le dit
        foreach (var entry in AppShortcutPresets.Entries.Where(e => e.Id.StartsWith("preset.discord.", System.StringComparison.Ordinal)))
            buttons.Add(Key(entry.Label!, entry.Actions[0].Value));
        buttons.Add(Key("Mon raccourci", "ctrl+alt+shift+m"));   // choisi par l'utilisateur : intact
        int count = buttons.Count;

        var result = doc.InstallDiscordButtons();

        Assert.True(result.Ok);
        Assert.StartsWith("2 touches", result.Message);
        Assert.Equal(new[] { "togglemute", "toggledeafen" }, Discord(doc).Select(b => b.Actions.Single().Value));
        Assert.All(Discord(doc), b => Assert.Equal("#123456", b.Color));
        Assert.Equal(count, doc.ActiveProfile.Pages[0].Buttons.Count);
        Assert.Equal(ActionTypes.Hotkey, doc.ActiveProfile.Pages[0].Buttons[^1].Actions[0].Type);
        Assert.False(doc.CanInstallDiscordButtons);
        Assert.True(doc.Undo());
        Assert.Empty(Discord(doc));
    }

    [Fact]
    public void WithoutAnyKeyTheMicrophoneAndDeafenKeysAreAddedOnce()
    {
        var doc = new DeckDocument(ConfigStore.DefaultConfig());
        Assert.True(doc.CanInstallDiscordButtons);
        Assert.Contains("Média", doc.InstallDiscordButtons().Message);
        Assert.Equal(2, Discord(doc).Count);
        Assert.False(doc.CanInstallDiscordButtons);
        Assert.False(doc.InstallDiscordButtons().Ok);
        Assert.Equal(2, Discord(doc).Count);
    }

    [Fact]
    public void TheCommandsExistInTheIntegration()
    {
        var doc = new DeckDocument(ConfigStore.DefaultConfig());
        doc.InstallDiscordButtons();
        var commands = new Integrations.Discord.DiscordIntegration().Commands.Select(c => c.Name).ToList();
        Assert.All(Discord(doc), b => Assert.Contains(b.Actions[0].Value, commands));
    }

    [Fact]
    public void TheSettingsOfferTheKeysOnlyOnceDiscordIsConnected()
    {
        _host.Reset();
        _host.Run(() =>
        {
            var doc = new DeckDocument(ConfigStore.DefaultConfig());
            var secrets = new MemorySecrets();
            using var discord = new Integrations.Discord.DiscordIntegration();
            using var manager = new IntegrationManager(new IIntegration[] { discord }, doc, secrets);
            using var card = new IntegrationCardViewModel(discord, manager, doc, secrets);
            Assert.False(card.CanInstallButtons);              // pas connecté : rien à proposer
            card.InstallButtonsCommand.Execute(null);
            Assert.Contains("ajoutés", card.TestResult);
        });
    }
}
