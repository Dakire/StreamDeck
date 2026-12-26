using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak.Remote;

/// <summary>Types de réseau de Windows, avec les valeurs de <c>NET_FW_PROFILE_TYPE2</c>.</summary>
[Flags]
public enum FirewallProfiles
{
    /// <summary>Aucun.</summary>
    None = 0,
    /// <summary>Réseau d'entreprise.</summary>
    Domain = 1,
    /// <summary>Réseau privé (maison).</summary>
    Private = 2,
    /// <summary>Réseau public.</summary>
    Public = 4,
}

/// <summary>Ce que le pare-feu de Windows fait d'une connexion entrante vers un programme.</summary>
public enum FirewallVerdict
{
    /// <summary>Illisible : rien n'est affirmé.</summary>
    Unknown,
    /// <summary>La connexion passe.</summary>
    Open,
    /// <summary>Une règle la bloque (souvent un refus à la demande de Windows).</summary>
    Blocked,
    /// <summary>Aucune règle ne l'autorise : Windows la refuse.</summary>
    NotAllowed,
}

/// <summary>État du pare-feu de Windows pour un programme et un port.</summary>
/// <param name="Verdict">Ce qui arrive à la connexion.</param>
/// <param name="IsPublic">true si Windows range le réseau actuel parmi les réseaux publics (et seulement là).</param>
public sealed record FirewallReport(FirewallVerdict Verdict, bool IsPublic)
{
    /// <summary>État inconnu.</summary>
    public static readonly FirewallReport Unknown = new(FirewallVerdict.Unknown, false);
}

/// <summary>
/// Lecture des règles du pare-feu de Windows telles qu'il les enregistre (<c>v2.31|Action=Allow|Active=TRUE|Dir=In|App=…|</c>, grammaire publiée dans MS-GPFAS).
/// Lecture seule : StreamDak n'ajoute ni ne modifie aucune règle (ADR 0045).
/// </summary>
public static class FirewallRules
{
    /// <summary>Conditions que StreamDak ne sait pas évaluer (service, application du Store, utilisateur, carte réseau…) : la règle est laissée de côté.</summary>
    static readonly string[] Conditions = ["Svc", "PFN", "AppPkgId", "LUOwn", "LUAuth", "RUAuth", "RMAuth", "RPort", "RPort2_10", "IF", "IFType", "LA4", "LA42", "Security", "Security2"];

    /// <summary>
    /// Verdict pour <paramref name="program"/> à l'écoute sur <paramref name="port"/> (TCP). Un blocage l'emporte sur une autorisation. Avec plusieurs réseaux
    /// à la fois (VPN), le plus favorable compte : rien n'indique par lequel passe le téléphone.
    /// </summary>
    /// <param name="rules">Règles enregistrées.</param>
    /// <param name="program">Chemin du programme.</param>
    /// <param name="port">Port écouté.</param>
    /// <param name="current">Types des réseaux actuels.</param>
    /// <param name="filtered">Types de réseau où le pare-feu est allumé.</param>
    /// <param name="closed">Types de réseau où il refuse toute connexion entrante, quelles que soient les règles.</param>
    public static FirewallReport Judge(IEnumerable<string> rules, string program, int port, FirewallProfiles current, FirewallProfiles filtered, FirewallProfiles closed = FirewallProfiles.None)
    {
        if (current == FirewallProfiles.None) return FirewallReport.Unknown;
        var matching = rules.Select(r => Match(r, program, port)).Where(r => r.Applies).ToList();
        var verdicts = new[] { FirewallProfiles.Domain, FirewallProfiles.Private, FirewallProfiles.Public }.Where(p => current.HasFlag(p)).Select(p =>
        {
            if (!filtered.HasFlag(p)) return FirewallVerdict.Open;
            if (closed.HasFlag(p)) return FirewallVerdict.Blocked;
            var here = matching.Where(r => r.Profiles.HasFlag(p)).ToList();
            return here.Any(r => r.Blocks) ? FirewallVerdict.Blocked : here.Count > 0 ? FirewallVerdict.Open : FirewallVerdict.NotAllowed;
        }).ToList();
        var best = verdicts.Contains(FirewallVerdict.Open) ? FirewallVerdict.Open : verdicts.Contains(FirewallVerdict.NotAllowed) ? FirewallVerdict.NotAllowed : FirewallVerdict.Blocked;
        return new FirewallReport(best, current == FirewallProfiles.Public);
    }

    static (bool Applies, bool Blocks, FirewallProfiles Profiles) Match(string rule, string program, int port)
    {
        var fields = rule.Split('|').Select(f => f.Split('=', 2)).Where(f => f.Length == 2).ToLookup(f => f[0], f => f[1], StringComparer.OrdinalIgnoreCase);
        bool Is(string key, string value) => fields[key].Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        if (!Is("Active", "TRUE") || !Is("Dir", "In") || !(Is("Action", "Allow") || Is("Action", "Block"))) return default;
        if (fields["Protocol"].Any() && !Is("Protocol", "6")) return default;
        if (Conditions.Any(fields.Contains) || fields["RA4"].Any(a => !string.Equals(a, "LocalSubnet", StringComparison.OrdinalIgnoreCase)) || fields.Contains("RA42")) return default;
        if (fields["App"].Any() && !fields["App"].Any(a => string.Equals(Environment.ExpandEnvironmentVariables(a), program, StringComparison.OrdinalIgnoreCase))) return default;
        var ports = fields["LPort"].Concat(fields["LPort2_10"]).ToList();
        if (ports.Count > 0 && !ports.Any(p => Covers(p, port))) return default;
        var profiles = FirewallProfiles.None;
        foreach (var name in fields["Profile"]) if (Enum.TryParse<FirewallProfiles>(name, true, out var profile)) profiles |= profile;
        return (true, Is("Action", "Block"), profiles == FirewallProfiles.None ? FirewallProfiles.Domain | FirewallProfiles.Private | FirewallProfiles.Public : profiles);
    }

    static bool Covers(string ports, int port)
    {
        var bounds = ports.Split('-');
        return int.TryParse(bounds[0], out int first) && int.TryParse(bounds[^1], out int last) && port >= first && port <= last;
    }
}
