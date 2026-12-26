using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using StreamDak.Integrations;

namespace StreamDak;

/// <summary>
/// Version de l'interface de programmation des plugins : c'est celle de <c>StreamDak.Core</c>, que chaque plugin référence. Elle est lue dans les métadonnées
/// de la bibliothèque, sans la charger : un plugin incompatible est refusé avec un message précis au lieu d'échouer sur un type ou une méthode absents.
/// </summary>
public static class PluginApi
{
    /// <summary>
    /// Plus ancienne version dont les plugins fonctionnent encore. À relever à celle qui casse le contrat (membre public retiré ou modifié, membre abstrait
    /// ajouté dans <c>Core/Integrations</c>) ; un ajout avec une valeur par défaut ne la change pas.
    /// </summary>
    public static readonly Version Oldest = new(2, 0, 0);

    /// <summary>Version en cours.</summary>
    public static Version Current { get; } = typeof(IIntegration).Assembly.GetName().Version ?? Oldest;

    /// <summary>Raison pour laquelle cette bibliothèque ne peut pas être un plugin de cette version de StreamDak, ou null.</summary>
    public static string? Incompatibility(byte[] library) => Incompatibility(library, Current);

    internal static string? Incompatibility(byte[] library, Version current)
    {
        Version? built;
        try { built = ReferencedCore(library); }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or OverflowException or ArgumentException) { return Loc.T("ce n'est pas une bibliothèque .NET lisible"); }
        if (built == null) return Loc.T("cette bibliothèque n'utilise pas StreamDak.Core : ce n'est pas un plugin de StreamDak");
        if (Three(built) > Three(current)) return Loc.F($"compilé pour StreamDak {Three(built)}, plus récent que cette version ({Three(current)}) : mets StreamDak à jour");
        if (Three(built) < Oldest) return Loc.F($"compilé pour StreamDak {Three(built)}, trop ancien : il doit être recompilé pour StreamDak {Oldest} ou plus récent");
        return null;
    }

    static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Version de StreamDak.Core référencée, ou null. Lecture des métadonnées seules : aucun code de la bibliothèque ne s'exécute.</summary>
    static Version? ReferencedCore(byte[] library)
    {
        using var pe = new PEReader(new MemoryStream(library, writable: false));
        if (!pe.HasMetadata) throw new BadImageFormatException();
        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.AssemblyReferences)
        {
            var reference = metadata.GetAssemblyReference(handle);
            if (metadata.StringComparer.Equals(reference.Name, "StreamDak.Core")) return reference.Version;
        }
        return null;
    }
}
