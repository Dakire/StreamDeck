using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StreamDak.Integrations.Notifications;

namespace StreamDak;

/// <summary>
/// Nombres non lus à afficher (touches, onglets, barre des tâches), lus dans les valeurs publiées par le connecteur de notifications. Sans fenêtre ni état.
/// </summary>
/// <param name="providers">Services de notifications reconnus.</param>
/// <param name="isEnabled">true si le connecteur de notifications est allumé.</param>
/// <param name="value">Valeur publiée d'une clé (<c>notify.gmail</c>), ou null.</param>
internal sealed class UnreadBadges(NotificationProviders providers, Func<bool> isEnabled, Func<string, string?> value)
{
    /// <summary>Identifiant du connecteur de notifications, préfixe de ses valeurs.</summary>
    public const string ConnectorId = "notify";

    /// <summary>true si cette clé de valeur vient du connecteur de notifications.</summary>
    public static bool IsKey(string key) => key.StartsWith(ConnectorId + ".", StringComparison.OrdinalIgnoreCase);

    /// <summary>Service de notifications dont une étape « url » du bouton porte l'adresse, ou null.</summary>
    public INotificationProvider? SourceOf(DeckButton button) =>
        button.IsFolder ? null : button.Actions.Where(a => string.Equals(a.Type, ActionTypes.Url, StringComparison.OrdinalIgnoreCase))
            .Select(a => providers.ForUrl(a.Value)).FirstOrDefault(p => p != null);

    /// <summary>Texte du badge rouge d'un bouton « site web » (« 3 », « 99+ »), ou null : connecteur éteint, service inconnu, rien de non lu.</summary>
    public string? For(DeckButton button) => SourceOf(button) is { } provider && isEnabled() ? Text(provider) : null;

    /// <summary>Texte du badge d'une page web du deck, ou null : mêmes raisons, ou badge masqué pour la page (<see cref="DeckPage.BadgeEnabled"/>).</summary>
    public string? For(DeckPage page) => page.IsWeb && page.BadgeEnabled && providers.ForUrl(page.Url) is { } provider && isEnabled() ? Text(provider) : null;

    /// <summary>
    /// Total de toutes les pages web de tous les profils. Un service suivi par plusieurs pages n'est compté qu'une fois (même compteur), par la première
    /// page non exclue ; une simple activité (point) ne compte pas.
    /// </summary>
    public int Total(IEnumerable<DeckProfile> profiles)
    {
        var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<(int? Count, bool Excluded)>();
        bool enabled = isEnabled();
        foreach (var page in profiles.SelectMany(p => p.Pages).Where(p => p.IsWeb))
        {
            var provider = enabled ? providers.ForUrl(page.Url) : null;
            bool excluded = page.BadgeExcludeFromTotal || !page.BadgeEnabled || provider == null;
            int? count = provider == null ? null : Count(provider);
            if (!excluded && count is > 0 && !counted.Add(provider!.Id)) excluded = true;   // déjà compté pour ce service
            items.Add((count, excluded));
        }
        return NotificationBadge.Total(items);
    }

    int? Count(INotificationProvider provider) =>
        int.TryParse(value($"{ConnectorId}.{provider.Id}"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Nombre publié par le connecteur pour ce service, ou le point d'activité à défaut de nombre ; null si rien à afficher.</summary>
    string? Text(INotificationProvider provider) =>
        NotificationBadge.Text(Count(provider), value($"{ConnectorId}.{NotificationIntegration.ActivityKey(provider.Id)}") == "1");
}
