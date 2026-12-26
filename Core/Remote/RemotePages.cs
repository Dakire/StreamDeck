using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamDak.Remote;

/// <summary>Fichiers de la page du téléphone, incorporés à l'assembly : rien n'est lu sur le disque, aucun chemin reçu n'est ouvert.</summary>
static partial class RemotePages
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
        if (type.StartsWith("image/", System.StringComparison.Ordinal)) return new Page(type, memory.ToArray());
        return new Page(type, Encoding.UTF8.GetBytes(Translate(Encoding.UTF8.GetString(memory.ToArray()), script: name.EndsWith(".js", System.StringComparison.Ordinal))));
    }

    [GeneratedRegex(@"\[\[(.+?)\]\]", RegexOptions.CultureInvariant)]
    internal static partial Regex Token();

    /// <summary>Remplace chaque <c>[[texte français]]</c> par sa traduction, et <c>{lang}</c> par le code de la langue. Dans un script, le texte est dans une chaîne entre apostrophes.</summary>
    internal static string Translate(string source, bool script) =>
        Token().Replace(source, m => script ? Loc.T(m.Groups[1].Value).Replace("\\", "\\\\", System.StringComparison.Ordinal).Replace("'", "\\'", System.StringComparison.Ordinal) : Loc.T(m.Groups[1].Value))
            .Replace("{lang}", Loc.Current, System.StringComparison.Ordinal);
}
