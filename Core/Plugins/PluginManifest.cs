using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace StreamDak;

/// <summary>
/// Présentation facultative d'un plugin, <c>plugin.json</c> dans son dossier : <c>{ "name", "author", "version", "description" }</c>. C'est une simple donnée,
/// lue avant l'autorisation et <b>déclarée par le plugin</b> : rien ne la vérifie, elle ne donne aucun droit et n'entre pas dans l'empreinte.
/// </summary>
/// <param name="Name">Nom déclaré.</param>
/// <param name="Author">Auteur déclaré.</param>
/// <param name="Version">Version déclarée.</param>
/// <param name="Description">Description déclarée.</param>
public sealed record PluginManifest(string? Name, string? Author, string? Version, string? Description)
{
    /// <summary>Nom du fichier, dans le dossier du plugin.</summary>
    public const string FileName = "plugin.json";

    const int MaxBytes = 64 * 1024;

    /// <summary>Manifeste du dossier, ou null s'il est absent, illisible ou vide : le plugin marche sans lui.</summary>
    public static PluginManifest? Read(string folder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, FileName));
            if (!file.Exists) return null;
            if (file.Length > MaxBytes) { Log.Warn($"Plugin « {Path.GetFileName(folder)} » : {FileName} trop gros, ignoré"); return null; }
            return Parse(File.ReadAllBytes(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Plugin « {Path.GetFileName(folder)} » : {FileName} illisible, ignoré ({ex.Message})");
            return null;
        }
    }

    internal static PluginManifest? Parse(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 8, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        string? Text(string key, int max) =>
            doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? Clean(value.GetString()!, max) : null;
        var manifest = new PluginManifest(Text("name", 60), Text("author", 60), Text("version", 30), Text("description", 300));
        return manifest is { Name: null, Author: null, Version: null, Description: null } ? null : manifest;
    }

    /// <summary>
    /// Une ligne bornée, sans caractère invisible : un retour à la ligne ou un inverseur de sens d'écriture ne doit pas pouvoir imiter les textes de StreamDak
    /// (état, empreinte) autour de celui-ci.
    /// </summary>
    static string? Clean(string text, int max)
    {
        var clean = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control)
            {
                if (clean.Length > 0 && clean[^1] != ' ') clean.Append(' ');
                continue;
            }
            if (clean.Length + rune.Utf16SequenceLength > max) { clean.Append('…'); break; }
            clean.Append(rune.ToString());
        }
        var result = clean.ToString().Trim();
        return result.Length == 0 ? null : result;
    }
}
