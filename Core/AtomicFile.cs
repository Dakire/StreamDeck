using System;
using System.IO;
using System.Text;
using System.Threading;

namespace StreamDak;

/// <summary>
/// Écriture d'un petit fichier en entier ou pas du tout : le contenu va dans un fichier voisin (<c>.tmp</c>), est poussé jusqu'au disque, puis prend la place
/// de l'original. Un arrêt ou une coupure de courant en cours de route laisse l'ancien contenu, jamais un fichier tronqué. Un fichier tenu un instant par un
/// autre programme (antivirus, sauvegarde) est réessayé.
/// </summary>
public static class AtomicFile
{
    const int Attempts = 5;
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(40);

    /// <summary>Écrit un texte en UTF-8 sans marque d'ordre des octets.</summary>
    public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));

    /// <summary>Écrit des octets. Lève <see cref="IOException"/> ou <see cref="UnauthorizedAccessException"/> si le fichier reste inaccessible : l'original est alors intact.</summary>
    public static void WriteAllBytes(string path, byte[] content)
    {
        var tmp = path + ".tmp";
        Retry(() =>
        {
            using var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
            return true;
        });
        Retry(() =>
        {
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            return true;
        });
    }

    /// <summary>Lit un texte, en réessayant s'il est tenu un instant par un autre programme.</summary>
    public static string ReadAllText(string path) => Retry(() => File.ReadAllText(path));

    static T Retry<T>(Func<T> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not (FileNotFoundException or DirectoryNotFoundException) && attempt < Attempts)
            {
                Thread.Sleep(Pause);
            }
        }
    }
}
