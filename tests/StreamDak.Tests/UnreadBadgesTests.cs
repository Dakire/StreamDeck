using System.Collections.Generic;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Nombres non lus des touches, des onglets et du total, sans fenêtre.</summary>
public class UnreadBadgesTests
{
    const string Gmail = "https://mail.google.com/mail/u/0/", Chat = "https://chat.google.com/";
    readonly Dictionary<string, string> _values = new();
    bool _enabled = true;

    UnreadBadges Badges => new(new NotificationProviders(), () => _enabled, k => _values.GetValueOrDefault(k));

    static DeckPage Page(string url) => new() { Name = "P", Kind = "web", Url = url };
    static DeckButton Button(string url) => new() { Label = "B", Actions = { new DeckAction { Type = "url", Value = url } } };

    [Fact]
    public void AButtonOrAPageShowsTheCountOfItsServiceOrTheActivityDot()
    {
        _values["notify.gmail"] = "3";
        _values["notify.gchat.activity"] = "1";
        Assert.Equal("3", Badges.For(Button(Gmail)));
        Assert.Equal("3", Badges.For(Page(Gmail)));
        Assert.Equal(NotificationBadge.ActivityText, Badges.For(Page(Chat)));
        Assert.Null(Badges.For(Button("https://exemple.fr/")));
        Assert.Null(Badges.For(new DeckPage { Name = "Touches", Buttons = { Button(Gmail) } }));   // page de touches : pas de badge d'onglet

        var hidden = Page(Gmail);
        hidden.BadgeEnabled = false;
        Assert.Null(Badges.For(hidden));

        _enabled = false;
        Assert.Null(Badges.For(Button(Gmail)));
        Assert.NotNull(Badges.SourceOf(Button(Gmail)));
        Assert.Equal(0, Badges.Total(new[] { new DeckProfile { Name = "A", Pages = { Page(Gmail) } } }));
    }

    [Fact]
    public void TheTotalCountsAServiceOnceAndSkipsExcludedPages()
    {
        _values["notify.gmail"] = "3";
        _values["notify.gchat"] = "4";
        var excluded = Page(Chat);
        excluded.BadgeExcludeFromTotal = true;
        var profiles = new[]
        {
            new DeckProfile { Name = "A", Pages = { Page(Gmail), excluded } },
            new DeckProfile { Name = "B", Pages = { Page(Gmail) } },
        };
        Assert.Equal(3, Badges.Total(profiles));
        excluded.BadgeExcludeFromTotal = false;
        Assert.Equal(7, Badges.Total(profiles));
    }
}
