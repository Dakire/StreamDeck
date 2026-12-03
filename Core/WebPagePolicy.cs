using System;
using System.Collections.Generic;

namespace StreamDak;

/// <summary>
/// Règles des pages web affichées dans le deck (AUDIT-3 7.1 à 7.3, décisions Q2 et Q3) : boîtes JavaScript, liens vers des programmes externes,
/// cadres internes (iframes). Logique pure, testée sans WebView2.
/// </summary>
public static class WebPagePolicy
{
    /// <summary>
    /// Schémas de programmes qu'une page peut ouvrir, après confirmation dans le deck (Q3) : rejoindre une réunion, ouvrir une conversation ou un titre.
    /// Liste fermée : tout autre schéma (<c>ms-settings</c>, <c>ms-msdt</c>, <c>search-ms</c>, <c>file</c>…) est refusé.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ExternalApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["msteams"] = "Microsoft Teams",
        ["zoommtg"] = "Zoom",
        ["slack"] = "Slack",
        ["discord"] = "Discord",
        ["spotify"] = "Spotify",
    };

    /// <summary>
    /// true si la page peut proposer d'ouvrir ce programme : schéma de la liste, et lien venu d'une page https du site saisi (ou d'un sous-domaine),
    /// comme les droits caméra et micro (ADR 0018).
    /// </summary>
    public static bool MayLaunch(Uri target, string? initiatingOrigin, Uri configured, out string appName)
    {
        appName = "";
        if (!ExternalApps.TryGetValue(target.Scheme, out var name)) return false;
        if (!Uri.TryCreate(initiatingOrigin, UriKind.Absolute, out var origin) || !WebPermissions.MayUseDevices(origin, configured)) return false;
        appName = name;
        return true;
    }

    /// <summary>
    /// Adresse permise dans un cadre interne (iframe) : http et https comme le cadre principal, plus les documents vides que les pages créent elles-mêmes
    /// (<c>about:blank</c>, <c>about:srcdoc</c>). Tout autre schéma (<c>file</c>, <c>javascript</c>, un programme) est refusé.
    /// </summary>
    public static bool IsFrameAddressAllowed(string? uri) =>
        uri is "about:blank" or "about:srcdoc" || WidgetTypes.IsWebAddress(uri, out _);

    /// <summary>Plus de boîtes JavaScript affichées par minute et par cadre : au-delà, la page qui en ouvre en boucle est refusée sans rien afficher.</summary>
    public const int MaxDialogsPerMinute = 3;
}

/// <summary>Limite des boîtes JavaScript d'un cadre : au plus <see cref="WebPagePolicy.MaxDialogsPerMinute"/> sur une minute glissante.</summary>
public sealed class DialogRateLimiter
{
    readonly Queue<DateTime> _shown = new();

    /// <summary>true si une boîte peut être affichée maintenant (elle est comptée).</summary>
    public bool TryTake(DateTime now)
    {
        while (_shown.Count > 0 && now - _shown.Peek() >= TimeSpan.FromMinutes(1)) _shown.Dequeue();
        if (_shown.Count >= WebPagePolicy.MaxDialogsPerMinute) return false;
        _shown.Enqueue(now);
        return true;
    }
}
