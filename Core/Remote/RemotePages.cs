using System.Collections.Generic;
using System.IO;

namespace StreamDak.Remote;

/// <summary>Fichiers de la page du téléphone, incorporés à l'assembly : rien n'est lu sur le disque, aucun chemin reçu n'est ouvert.</summary>
static class RemotePages
{
    /// <summary>Fichier servi.</summary>
    public sealed record Page(string Type, byte[] Body);

    static readonly Dictionary<string, Page> Pages = new()
    {
        ["/"] = Load("index.html", "text/html; charset=utf-8"),
        ["/aide"] = Load("aide.html", "text/html; charset=utf-8"),
        ["/app.js"] = Load("app.js", "text/javascript; charset=utf-8"),
        ["/style.css"] = Load("style.css", "text/css; charset=utf-8"),
        ["/manifest.webmanifest"] = Load("manifest.webmanifest", "application/manifest+json"),
        ["/icone.png"] = Load("icone.png", "image/png"),
    };

    /// <summary>Fichier à cette adresse, ou null.</summary>
    public static Page? Find(string path) => Pages.GetValueOrDefault(path);

    static Page Load(string name, string type)
    {
        using var stream = typeof(RemotePages).Assembly.GetManifestResourceStream("StreamDak.Remote.Web." + name) ?? throw new FileNotFoundException(name);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new Page(type, memory.ToArray());
    }
}
