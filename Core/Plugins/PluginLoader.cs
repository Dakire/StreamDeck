using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using StreamDak.Integrations;

namespace StreamDak;

/// <summary>Un plugin chargé : son nom, son fichier et les intégrations qu'il apporte.</summary>
/// <param name="Name">Nom du dossier du plugin.</param>
/// <param name="Path">Fichier .dll chargé.</param>
/// <param name="Sha256">Empreinte du fichier, écrite au journal : tout changement est visible.</param>
/// <param name="Integrations">Types d'intégration (publics, non abstraits, constructeur sans paramètre).</param>
public sealed record LoadedPlugin(string Name, string Path, string Sha256, IReadOnlyList<Type> Integrations)
{
    /// <summary>Empreinte du dossier au moment du chargement, celle qui a été autorisée.</summary>
    public string ContentHash { get; init; } = "";
}

/// <summary>
/// Chargement des plugins posés par l'utilisateur dans <c>plugins\&lt;nom&gt;\&lt;nom&gt;.dll</c> du dossier de configuration. Un plugin est une
/// bibliothèque .NET 10 qui référence <c>StreamDak.Core</c> et contient une ou plusieurs classes <see cref="IIntegration"/>.
/// Chaque plugin vit dans son contexte de chargement (ses dépendances ne se mélangent pas à celles de StreamDak ni des autres
/// plugins) ; <c>StreamDak.Core</c> est partagé. <b>Un plugin s'exécute avec les droits de l'utilisateur</b> : seul du code de
/// confiance doit être posé dans ce dossier. StreamDak ne télécharge jamais de plugin.
/// </summary>
public static class PluginLoader
{
    /// <summary>Nom du dossier des plugins dans le dossier de configuration.</summary>
    public const string FolderName = "plugins";

    sealed class PluginContext : AssemblyLoadContext
    {
        readonly AssemblyDependencyResolver _resolver;
        readonly PluginSnapshot _snapshot;

        public PluginContext(string mainDll, PluginSnapshot snapshot) : base("plugin:" + Path.GetFileNameWithoutExtension(mainDll), isCollectible: false)
        {
            _snapshot = snapshot;
            // Le résolveur natif lit le .deps.json sur le disque : il ne doit voir que les octets vérifiés, et un JSON mal formé ne doit jamais atteindre le code natif
            var deps = Path.ChangeExtension(mainDll, ".deps.json");
            if (File.Exists(deps))
            {
                if (!snapshot.Files.TryGetValue(Path.GetFullPath(deps), out var verified))
                    throw new InvalidOperationException(Loc.T("fichier .deps.json absent du contenu vérifié"));
                if (!HasSdkShape(verified)) throw new InvalidOperationException(Loc.T("fichier .deps.json illisible ou incomplet"));
                if (!File.ReadAllBytes(deps).AsSpan().SequenceEqual(verified))
                    throw new InvalidOperationException(Loc.T("fichier .deps.json modifié depuis sa vérification"));
            }
            _resolver = new AssemblyDependencyResolver(mainDll);
        }

        /// <summary>Un .deps.json produit par le SDK a toujours un objet « runtimeTarget » et un objet « targets » ; le résolveur natif plante sur un fichier qui ne les a pas.</summary>
        internal static bool HasSdkShape(byte[] json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                return doc.RootElement is { ValueKind: System.Text.Json.JsonValueKind.Object } root
                    && root.TryGetProperty("runtimeTarget", out var rt) && rt.ValueKind == System.Text.Json.JsonValueKind.Object
                    && root.TryGetProperty("targets", out var targets) && targets.ValueKind == System.Text.Json.JsonValueKind.Object;
            }
            catch (System.Text.Json.JsonException) { return false; }
        }

        /// <summary>Charge une bibliothèque depuis les octets déjà lus et vérifiés (jamais une seconde lecture du disque).</summary>
        public Assembly LoadVerified(string path)
        {
            if (!_snapshot.Files.TryGetValue(Path.GetFullPath(path), out var bytes))
                throw new InvalidOperationException(Loc.T("bibliothèque absente du contenu vérifié : ") + Path.GetFileName(path));
            using var stream = new MemoryStream(bytes, writable: false);
            return LoadFromStream(stream);
        }

        protected override Assembly? Load(AssemblyName name)
        {
            // Le contrat (StreamDak.Core) vient de l'application : ainsi un IIntegration du plugin est bien un IIntegration de StreamDak
            if (name.Name == typeof(IIntegration).Assembly.GetName().Name) return null;
            var path = _resolver.ResolveAssemblyToPath(name);
            if (path == null) return null;
            try { return LoadVerified(path); }
            catch (InvalidOperationException ex) { Log.Warn($"Plugin : dépendance « {name.Name} » refusée ({ex.Message})"); return null; }
        }
    }

    /// <summary>Charge tous les plugins du dossier. Un plugin illisible est ignoré et consigné : il ne bloque ni les autres ni le démarrage.</summary>
    public static IReadOnlyList<LoadedPlugin> Load(string pluginsDir, PluginTrust? trust = null) => LoadAll(pluginsDir, trust).Loaded;

    /// <summary>Comme <see cref="Load"/>, avec la raison de chaque refus (Paramètres › Plugins).</summary>
    public static PluginLoadReport LoadAll(string pluginsDir, PluginTrust? trust = null)
    {
        var report = new PluginLoadReport();
        // Liste vide écrite d'avance : une version antérieure à l'ADR 0051 autorise d'office les plugins présents quand le fichier n'existe pas (retour arrière)
        if (trust is { FileExists: false, IsValid: true })
        {
            try { trust.TrustAndSave([]); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Plugins : liste d'autorisation impossible à écrire ({ex.Message})"); }
        }
        if (!Directory.Exists(pluginsDir)) return report;
        var folders = Directory.EnumerateDirectories(pluginsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var folder in folders)
        {
            var name = Path.GetFileName(folder);
            var dll = Path.Combine(folder, name + ".dll");
            if (!File.Exists(dll)) { Log.Warn($"Plugin « {name} » ignoré : {name}.dll est introuvable dans son dossier"); continue; }
            var contentHash = "";
            void Refuse(string reason)
            {
                Log.Warn($"Plugin « {name} » refusé : {reason}");
                report.AddProblem(name, contentHash, reason);
            }
            try
            {
                // Contenu lu une seule fois : les octets vérifiés ci-dessous sont ceux qui sont chargés (LoadFromStream), jamais relus sur le disque
                var snapshot = PluginSnapshot.Read(folder);
                contentHash = snapshot.Hash;
                if (trust != null && !trust.IsTrusted(name, snapshot))
                {
                    // Vérifié avant le chargement : le code d'un plugin non autorisé ne s'exécute jamais
                    Log.Warn($"Plugin « {name} » non chargé : pas autorisé pour ce contenu (empreinte {snapshot.Hash}). L'accord se donne dans Paramètres › Plugins.");
                    continue;
                }
                // Lu dans les métadonnées, avant le chargement : un message précis au lieu d'un type introuvable
                if (!snapshot.Files.TryGetValue(Path.GetFullPath(dll), out var library)) throw new FileNotFoundException(Loc.F($"{name}.dll est introuvable dans son dossier"));
                if (PluginApi.Incompatibility(library) is { } reason) { Refuse(reason); continue; }
                var assembly = new PluginContext(dll, snapshot).LoadVerified(dll);
                var types = FindIntegrations(assembly);
                // Empreinte journalisée = empreinte vérifiée (celle du dossier) ; celle du fichier principal vient des mêmes octets
                var hash = Convert.ToHexString(SHA256.HashData(library));
                if (types.Count == 0) { Refuse(Loc.T("aucune intégration trouvée : il faut une classe IIntegration publique avec un constructeur sans paramètre")); continue; }
                Log.Info($"Plugin « {name} » chargé : {string.Join(", ", types.Select(t => t.Name))} (empreinte vérifiée {snapshot.Hash[..16]}…, {name}.dll SHA-256 {hash[..16]}…)");
                report.Add(new LoadedPlugin(name, dll, hash, types) { ContentHash = snapshot.Hash });
            }
            catch (Exception ex) when (ex is ReflectionTypeLoadException or TypeLoadException or MissingMemberException)
            {
                // Le plugin attend un type ou un membre que cette version n'a pas (ou n'écrit pas un membre devenu obligatoire)
                var detail = ex is ReflectionTypeLoadException { LoaderExceptions: [{ } first, ..] } ? first.Message : ex.Message;
                Refuse(Loc.F($"incompatible avec cette version de StreamDak, à recompiler ({detail})"));
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                Refuse(ex.Message);
            }
        }
        return report;
    }

    /// <summary>Les types d'intégration d'un assembly : publics, non abstraits, avec un constructeur public sans paramètre.</summary>
    public static IReadOnlyList<Type> FindIntegrations(Assembly assembly) =>
        assembly.GetExportedTypes()
            .Where(t => typeof(IIntegration).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) != null)
            .ToList();
}
