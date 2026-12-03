using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace StreamDak;

/// <summary>
/// Rapport de plantage local (AUDIT-3 4.2) : un fichier texte par plantage dans <c>crashes\</c> du dossier de configuration, passé par
/// <see cref="LogRedactor"/> (aucun secret), au plus <see cref="Kept"/> fichiers. Au démarrage suivant, l'application signale le dernier rapport
/// non lu puis le marque comme lu. Rien n'est envoyé nulle part.
/// </summary>
public static class CrashReport
{
    /// <summary>Nombre de rapports gardés (les plus anciens sont supprimés).</summary>
    public const int Kept = 5;

    const string Prefix = "crash-";
    const string ReadSuffix = ".lu.txt";

    /// <summary>Dossier des rapports dans le dossier de configuration donné.</summary>
    public static string DirectoryIn(string configDir) => Path.Combine(configDir, "crashes");

    /// <summary>Texte du rapport : version, heure, exception et ses causes, pile d'appels ; masqué par <see cref="LogRedactor"/>.</summary>
    public static string Build(Exception? error, string version, DateTime now)
    {
        var sb = new StringBuilder();
        sb.AppendLine("StreamDak : rapport de plantage");
        sb.AppendLine(version);
        sb.AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        sb.AppendLine();
        if (error == null) sb.AppendLine("Erreur inconnue (aucune exception transmise)");
        int depth = 0;
        for (var e = error; e != null && depth < 8; e = e.InnerException, depth++)
        {
            sb.AppendLine(depth == 0 ? "Erreur :" : "Cause :");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {e.GetType().FullName} : {e.Message}");
            if (e.StackTrace is { } stack) sb.AppendLine(stack);
        }
        return LogRedactor.Redact(sb.ToString().TrimEnd());
    }

    /// <summary>Écrit le rapport et ne garde que les <see cref="Kept"/> plus récents. Retourne le chemin, ou null si l'écriture a échoué (disque plein…).</summary>
    public static string? Write(string configDir, string text, DateTime now)
    {
        try
        {
            var dir = DirectoryIn(configDir);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{Prefix}{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.txt");
            File.WriteAllText(path, text, Encoding.UTF8);
            foreach (var old in All(dir).Skip(Kept))
                try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Rapport le plus récent pas encore signalé, ou null.</summary>
    public static string? LatestUnread(string configDir)
    {
        var dir = DirectoryIn(configDir);
        return Directory.Exists(dir) ? All(dir).FirstOrDefault(p => !p.EndsWith(ReadSuffix, StringComparison.OrdinalIgnoreCase)) : null;
    }

    /// <summary>Marque tous les rapports comme lus (ils ne seront plus signalés). Retourne le nouveau chemin de <paramref name="path"/>.</summary>
    public static string MarkRead(string configDir, string path)
    {
        string result = path;
        foreach (var p in All(DirectoryIn(configDir)).Where(p => !p.EndsWith(ReadSuffix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var target = p[..^".txt".Length] + ReadSuffix;
            try
            {
                File.Move(p, target, overwrite: true);
                if (string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) result = target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    /// <summary>Rapports du dossier, du plus récent au plus ancien (le nom porte l'heure).</summary>
    static IEnumerable<string> All(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, Prefix + "*.txt").OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal)
            : Enumerable.Empty<string>();
}
