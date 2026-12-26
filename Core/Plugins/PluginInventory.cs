using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StreamDak;

/// <summary>Accord donné à un plugin trouvé dans le dossier.</summary>
public enum PluginConsent
{
    /// <summary>Jamais autorisé.</summary>
    None,
    /// <summary>Autorisé, mais son contenu a changé depuis : l'accord ne vaut plus.</summary>
    Changed,
    /// <summary>Autorisé pour ce contenu exact.</summary>
    Given,
}

/// <summary>Plugin trouvé dans le dossier, décrit sans exécuter une ligne de son code.</summary>
/// <param name="Name">Nom du dossier : c'est lui qui est autorisé, pas le nom déclaré.</param>
/// <param name="Hash">Empreinte SHA-256 du contenu, ou vide s'il est illisible.</param>
/// <param name="Consent">Accord de l'utilisateur pour cette empreinte.</param>
/// <param name="Problem">Raison pour laquelle il ne peut pas être chargé (fichier absent, version incompatible), ou null.</param>
/// <param name="Manifest">Présentation déclarée par le plugin, non vérifiée, ou null.</param>
public sealed record PluginInfo(string Name, string Hash, PluginConsent Consent, string? Problem, PluginManifest? Manifest);

/// <summary>Contenu du dossier des plugins.</summary>
/// <param name="TrustListIsValid">false si <c>trusted.json</c> est illisible : aucun plugin n'est alors chargé, et rien ne peut être autorisé.</param>
/// <param name="Plugins">Plugins trouvés, par nom.</param>
public sealed record PluginListing(bool TrustListIsValid, IReadOnlyList<PluginInfo> Plugins);

/// <summary>Plugins posés dans le dossier, pour les paramètres (ADR 0051). Lecture de fichiers seulement : rien n'est chargé, autorisé ni modifié.</summary>
public static class PluginInventory
{
    /// <summary>Lit le dossier. Un plugin illisible est listé avec son problème.</summary>
    public static PluginListing Read(string pluginsDir)
    {
        var trust = PluginTrust.Open(pluginsDir);
        if (!Directory.Exists(pluginsDir)) return new PluginListing(trust.IsValid, []);
        return new PluginListing(trust.IsValid, Directory.EnumerateDirectories(pluginsDir)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Select(folder => Describe(folder, trust)).ToList());
    }

    static PluginInfo Describe(string folder, PluginTrust trust)
    {
        var name = Path.GetFileName(folder);
        var manifest = PluginManifest.Read(folder);
        try
        {
            var snapshot = PluginSnapshot.Read(folder);
            var problem = snapshot.Files.TryGetValue(Path.GetFullPath(Path.Combine(folder, name + ".dll")), out var library)
                ? PluginApi.Incompatibility(library)
                : Loc.F($"{name}.dll est introuvable dans son dossier");
            return new PluginInfo(name, snapshot.Hash, trust.ConsentFor(name, snapshot), problem, manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PluginInfo(name, "", PluginConsent.None, Loc.T("fichiers illisibles : ") + ex.Message, manifest);
        }
    }
}

/// <summary>Résultat du chargement des plugins au démarrage : ce qui tourne, et pourquoi le reste a été refusé.</summary>
public sealed class PluginLoadReport
{
    readonly List<LoadedPlugin> _loaded = new();
    readonly Dictionary<string, (string Hash, string Reason)> _problems = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Plugins dont le code est en mémoire jusqu'à la fermeture de StreamDak.</summary>
    public IReadOnlyList<LoadedPlugin> Loaded => _loaded;

    internal void Add(LoadedPlugin plugin) => _loaded.Add(plugin);

    /// <summary>Note un problème du plugin <paramref name="name"/> dans le contenu <paramref name="hash"/>.</summary>
    public void AddProblem(string name, string hash, string reason) => _problems[name] = (hash, reason);

    /// <summary>Problème rencontré au démarrage avec ce contenu exact, ou null.</summary>
    public string? ProblemOf(string name, string hash) =>
        _problems.TryGetValue(name, out var problem) && string.Equals(problem.Hash, hash, StringComparison.OrdinalIgnoreCase) ? problem.Reason : null;
}
