using System;
using System.Collections.Generic;
using StreamDak.Remote;

namespace StreamDak;

/// <summary>Ce que les paramètres lisent du PC : logiciels présents et pare-feu. Lecture seule, locale, sans droits administrateur ; à appeler hors du thread d'interface.</summary>
public interface IPcInspector
{
    /// <summary>Identifiants des intégrations dont le logiciel est installé (« obs », « discord »…). Quelques fichiers connus sont cherchés, rien n'est lancé ni envoyé.</summary>
    IReadOnlySet<string> InstalledSoftware();

    /// <summary>Ce que le pare-feu de Windows fait d'une connexion entrante vers ce programme.</summary>
    FirewallReport Firewall(string program, int port);
}

/// <summary>PC simulé (tests, <c>--simulate</c>) : rien n'est lu sur la machine.</summary>
public sealed class SimulatedPcInspector : IPcInspector
{
    /// <summary>Logiciels annoncés.</summary>
    public HashSet<string> Installed { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>État annoncé du pare-feu.</summary>
    public FirewallReport Report { get; set; } = FirewallReport.Unknown;

    /// <inheritdoc/>
    public IReadOnlySet<string> InstalledSoftware() => Installed;
    /// <inheritdoc/>
    public FirewallReport Firewall(string program, int port) => Report;
}
