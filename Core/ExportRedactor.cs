using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StreamDak;

/// <summary>
/// Secrets des actions « requête web » masqués à l'export (AUDIT-3 7.4, décision Q1 option 2) : une URL de webhook ou un jeton <em>est</em> un secret
/// (qui la possède poste dans le canal). L'archive exportée porte <see cref="Marker"/> à leur place ; l'import le signale et l'action refuse de partir
/// tant que la valeur n'est pas ressaisie. Dans <c>config.json</c>, ces mêmes valeurs sont chiffrées (<see cref="ConfigSecrets"/>).
/// </summary>
public static partial class ExportRedactor
{
    /// <summary>Remplace une valeur secrète dans un fichier exporté.</summary>
    public const string Marker = "A_RESSAISIR";

    /// <summary>En-têtes dont la valeur est masquée.</summary>
    static readonly string[] SecretHeaders = { "Authorization", "X-Api-Key", "Cookie", "Proxy-Authorization" };

    /// <summary>Paramètres d'URL dont la valeur est masquée (comparaison sans casse).</summary>
    static readonly HashSet<string> SecretParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "key", "secret", "password", "sig", "signature", "api_key", "apikey", "access_token",
    };

    /// <summary>Masque les secrets des actions de ces profils (déjà copiés : l'original n'est jamais touché) ; rend le nombre de valeurs masquées.</summary>
    public static int Redact(IEnumerable<DeckProfile> profiles)
    {
        int count = 0;
        foreach (var action in ConfigSecrets.EveryAction(profiles.SelectMany(p => p.Pages)))
        {
            if (!string.Equals(action.Type, ActionTypes.Http, StringComparison.OrdinalIgnoreCase)) continue;
            // Valeur chiffrée pour un autre compte : illisible ici comme chez le destinataire, elle est à ressaisir
            if (ConfigSecrets.IsProtected(action.Value)) { action.Value = Marker; count++; }
            if (ConfigSecrets.IsProtected(action.Headers)) { action.Headers = Marker; count++; }
            if (ConfigSecrets.IsProtected(action.Args)) { action.Args = Marker; count++; }
            var url = RedactUrl(action.Value, ref count);
            action.Value = url;
            if (ConfigSecrets.IsSecretBody(action.Args))
            {
                var masked = action.Args!.Contains(LogRedactor.Mask, StringComparison.Ordinal) ? Marker : LogRedactor.Redact(action.Args).Replace(LogRedactor.Mask, Marker, StringComparison.Ordinal);
                if (masked != action.Args) { action.Args = masked; count++; }
            }
            if (!string.IsNullOrEmpty(action.Headers)) action.Headers = RedactHeaders(action.Headers, ref count);
        }
        return count;
    }

    /// <summary>Nombre de valeurs masquées présentes dans ces profils (import : à ressaisir).</summary>
    public static int CountMarkers(IEnumerable<DeckProfile> profiles) =>
        ConfigSecrets.EveryAction(profiles.SelectMany(p => p.Pages))
            .Count(a => string.Equals(a.Type, ActionTypes.Http, StringComparison.OrdinalIgnoreCase) && HasMarker(a));

    /// <summary>true si l'adresse, les en-têtes ou le corps portent encore une valeur masquée.</summary>
    public static bool HasMarker(DeckAction a) =>
        (a.Value?.Contains(Marker, StringComparison.Ordinal) ?? false) || (a.Headers?.Contains(Marker, StringComparison.Ordinal) ?? false)
        || (a.Args?.Contains(Marker, StringComparison.Ordinal) ?? false);

    /// <summary>
    /// Webhooks connus (Discord, Slack, Teams / Power Automate) : la partie secrète du chemin est remplacée ; paramètres d'URL secrets : leur valeur.
    /// </summary>
    public static string RedactUrl(string? url, ref int count)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return url ?? "";
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;
        string? keep = null;
        if ((host is "discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com") && path.StartsWith("/api/webhooks/", StringComparison.OrdinalIgnoreCase)) keep = "/api/webhooks/";
        else if (host == "hooks.slack.com" && path.StartsWith("/services/", StringComparison.OrdinalIgnoreCase)) keep = "/services/";
        else if (host == "hooks.slack.com" && path.StartsWith("/workflows/", StringComparison.OrdinalIgnoreCase)) keep = "/workflows/";
        else if (host.EndsWith(".webhook.office.com", StringComparison.Ordinal) && path.StartsWith("/webhookb2/", StringComparison.OrdinalIgnoreCase)) keep = "/webhookb2/";
        bool changed = false;
        if (keep != null && path.Length > keep.Length) { path = keep + Marker; changed = true; }
        var query = uri.Query.TrimStart('?');
        if (query.Length > 0)
        {
            var parts = query.Split('&').Select(p =>
            {
                int eq = p.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0 || !SecretParameters.Contains(Uri.UnescapeDataString(p[..eq])) || p[(eq + 1)..] == Marker) return p;
                changed = true;
                return p[..(eq + 1)] + Marker;
            });
            query = string.Join('&', parts);
        }
        if (!changed) return url;
        count++;
        return $"{uri.Scheme}://{uri.Authority}{path}{(query.Length > 0 ? "?" + query : "")}";
    }

    /// <summary>En-têtes « Nom: valeur » (une ligne chacun) : la valeur des en-têtes secrets est remplacée.</summary>
    public static string RedactHeaders(string headers, ref int count)
    {
        int local = 0;
        var result = HeaderLine().Replace(headers, m =>
        {
            var name = m.Groups["name"].Value.Trim();
            if (!SecretHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) || m.Groups["value"].Value.Trim() == Marker) return m.Value;
            local++;
            return $"{m.Groups["name"].Value}: {Marker}";
        });
        count += local;
        return result;
    }

    [GeneratedRegex(@"^(?<name>[^:\r\n]+):(?<value>[^\r\n]*)$", RegexOptions.Multiline)]
    private static partial Regex HeaderLine();
}
