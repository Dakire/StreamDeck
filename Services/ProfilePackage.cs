using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace StreamDak;

/// <summary>Contenu vérifié d'un fichier .streamdak, prêt à être installé. Rien n'est écrit sur le disque avant <see cref="ProfilePackage.InstallIcons"/>.</summary>
public sealed record PackageContents(
    DeckProfile? Profile, DeckConfig? Config, int RiskyActions, IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, byte[]> Icons);

/// <summary>
/// Export et import de profils ou de configurations complètes : une archive zip (manifest.json, profile.json ou config.json,
/// icons/*.png). Tout est borné et validé : taille, nombre d'entrées, profondeur, types d'actions, noms d'images.
/// </summary>
public static class ProfilePackage
{
    /// <summary>Extension des archives de profil ou de configuration.</summary>
    public const string Extension = ".streamdak";
    /// <summary>Filtre de la boîte de dialogue des profils.</summary>
    public static string DialogFilter => Loc.T("Profil ou configuration StreamDak|*.streamdak;*.touchdeck|Tous les fichiers|*.*");
    /// <summary>Filtre de la boîte de dialogue de configuration (archive ou JSON brut).</summary>
    public static string ConfigDialogFilter => Loc.T("Configuration StreamDak|*.streamdak;*.touchdeck;*.json|Tous les fichiers|*.*");

    /// <summary>Taille maximale du JSON d'une archive (protection contre les archives piégées).</summary>
    public const long MaxJsonBytes = 10 * 1024 * 1024;
    /// <summary>Taille maximale d'une archive.</summary>
    public const long MaxFileBytes = 60 * 1024 * 1024;
    /// <summary>Nombre maximal d'images dans une archive.</summary>
    public const int MaxIcons = 600;
    /// <summary>Nombre maximal de boutons importés.</summary>
    public const int MaxButtons = 5000;
    /// <summary>Nombre maximal de pages importées.</summary>
    public const int MaxPages = 200;
    /// <summary>Nombre maximal de profils importés.</summary>
    public const int MaxProfiles = 100;
    /// <summary>Longueur maximale d'un texte importé (titre, valeur, arguments).</summary>
    public const int MaxStringLength = 8192;

    /// <summary>
    /// Écrit un profil et ses images dans une archive .streamdak. Les secrets des requêtes web (webhooks, jetons) sont masqués dans la copie exportée
    /// (<see cref="ExportRedactor"/>) ; rend leur nombre.
    /// </summary>
    public static int ExportProfile(DeckProfile profile, string path)
    {
        var copy = JsonSerializer.Deserialize<DeckProfile>(JsonSerializer.Serialize(profile, ConfigStore.Options), ConfigStore.Options)!;
        int masked = ExportRedactor.Redact(new[] { copy });
        Write(path, "profile", "profile.json", JsonSerializer.Serialize(copy, ConfigStore.Options), IconNames(new[] { copy }));
        return masked;
    }

    /// <summary>Écrit toute la configuration et ses images dans une archive .streamdak, secrets des requêtes web masqués ; rend leur nombre.</summary>
    public static int ExportConfig(DeckConfig cfg, string path)
    {
        var copy = ConfigStore.Parse(ConfigStore.Serialize(cfg), out _);
        int masked = ExportRedactor.Redact(copy.Profiles);
        Write(path, "config", "config.json", ConfigStore.Serialize(copy), IconNames(copy.Profiles));
        return masked;
    }

    /// <summary>Avertissement d'import pour les valeurs masquées à l'export, ou null.</summary>
    static string? MaskedWarning(IEnumerable<DeckProfile> profiles) => ExportRedactor.CountMarkers(profiles) switch
    {
        0 => null,
        1 => Loc.T("1 requête web a une adresse ou un jeton masqué à l'export : ressaisis-le dans le bouton (repéré par A_RESSAISIR)"),
        var n => Loc.F($"{n} requêtes web ont une adresse ou un jeton masqué à l'export : ressaisis-les dans les boutons (repérés par A_RESSAISIR)"),
    };

    static HashSet<string> IconNames(IEnumerable<DeckProfile> profiles) =>
        profiles.SelectMany(p => p.Pages).SelectMany(p => DeckDocument.AllButtons(p.Buttons))
            .Select(b => b.ImagePath).Where(IconStore.IsValidName).Select(n => n!).ToHashSet();

    static void Write(string path, string kind, string jsonName, string json, HashSet<string> icons)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            Add(zip, "manifest.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { format = "streamdak", kind, version = 1 })));
            Add(zip, jsonName, Encoding.UTF8.GetBytes(json));
            foreach (var name in icons)
            {
                var file = IconStore.Resolve(name);
                if (file != null && File.Exists(file)) Add(zip, "icons/" + name, File.ReadAllBytes(file));
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    static void Add(ZipArchive zip, string name, byte[] data)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = e.Open();
        s.Write(data, 0, data.Length);
    }

    /// <summary>Lit et valide un fichier. Lève <see cref="InvalidDataException"/> avec un message affichable.</summary>
    public static PackageContents Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidDataException(Loc.T("Le fichier n'existe pas"));
        if (info.Length > MaxFileBytes) throw new InvalidDataException(Loc.T("Fichier trop volumineux"));

        byte[] head = new byte[2];
        using (var fs = File.OpenRead(path)) { _ = fs.Read(head, 0, 2); }
        bool isZip = head[0] == (byte)'P' && head[1] == (byte)'K';

        var warnings = new List<string>();
        var icons = new Dictionary<string, byte[]>();
        string? profileJson = null, configJson = null;

        if (isZip)
        {
            try
            {
                using var zip = ZipFile.OpenRead(path);
                if (zip.Entries.Count > MaxIcons + 10) throw new InvalidDataException(Loc.T("Archive invalide : trop d'entrées"));
                long total = 0;
                foreach (var e in zip.Entries)
                {
                    if (e.FullName == "profile.json") profileJson = Encoding.UTF8.GetString(ReadBounded(e, MaxJsonBytes, ref total));
                    else if (e.FullName == "config.json") configJson = Encoding.UTF8.GetString(ReadBounded(e, MaxJsonBytes, ref total));
                    else if (e.FullName.StartsWith("icons/", StringComparison.Ordinal))
                    {
                        var name = e.FullName[6..];
                        if (!IconStore.IsValidName(name)) { warnings.Add(Loc.F($"Image ignorée (nom non valide) : {Truncate(name)}")); continue; }
                        var data = ReadBounded(e, IconStore.MaxStoredBytes, ref total);
                        if (!IconStore.LooksLikePng(data)) { warnings.Add(Loc.F($"Image ignorée (pas un PNG) : {name}")); continue; }
                        icons[name] = data;
                    }
                    // toute autre entrée est ignorée : on n'extrait jamais par nom, donc pas de « zip slip »
                }
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException(Loc.T("Archive illisible ou corrompue"), ex);
            }
        }
        else
        {
            if (info.Length > MaxJsonBytes) throw new InvalidDataException(Loc.T("Fichier JSON trop volumineux"));
            configJson = File.ReadAllText(path);
        }

        if (profileJson != null)
        {
            DeckProfile? profile;
            try { profile = JsonSerializer.Deserialize<DeckProfile>(profileJson, ConfigStore.Options); }
            catch (JsonException ex) { throw new InvalidDataException(Loc.T("profile.json invalide : ") + ex.Message, ex); }
            if (profile == null) throw new InvalidDataException(Loc.T("Profil vide"));
            var holder = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, Profiles = { profile } };
            var norm = ConfigNormalizer.Normalize(holder);
            warnings.AddRange(norm.Warnings);
            profile = holder.Profiles[0];
            var risky = Validate(holder, warnings);
            CheckIcons(holder, icons, warnings);
            if (MaskedWarning(holder.Profiles) is { } maskedProfile) warnings.Insert(0, maskedProfile);
            return new PackageContents(profile, null, risky, warnings, icons);
        }
        if (configJson != null)
        {
            var cfg = ConfigStore.Parse(configJson, out var norm);
            warnings.AddRange(norm.Warnings);
            var risky = Validate(cfg, warnings);
            CheckIcons(cfg, icons, warnings);
            if (MaskedWarning(cfg.Profiles) is { } maskedConfig) warnings.Insert(0, maskedConfig);
            return new PackageContents(null, cfg, risky, warnings, icons);
        }
        throw new InvalidDataException(Loc.T("Ce fichier ne contient ni profil ni configuration StreamDak"));
    }

    /// <summary>Écrit les images du paquet dans le dossier Icons (après confirmation de l'utilisateur).</summary>
    public static void InstallIcons(PackageContents pkg)
    {
        foreach (var (name, data) in pkg.Icons)
        {
            var stored = IconStore.StoreBytes(data);
            if (stored != name) throw new InvalidDataException(Loc.F($"L'image {name} ne correspond pas à son contenu"));
        }
    }

    static byte[] ReadBounded(ZipArchiveEntry e, long max, ref long total)
    {
        if (e.Length > max) throw new InvalidDataException(Loc.F($"Entrée trop volumineuse : {Truncate(e.FullName)}"));
        using var s = e.Open();
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            ms.Write(buf, 0, n);
            total += n;
            if (ms.Length > max || total > MaxFileBytes) throw new InvalidDataException(Loc.T("Archive invalide : contenu plus grand que prévu"));
        }
        return ms.ToArray();
    }

    /// <summary>Vérifie les bornes et les types d'actions ; retourne le nombre d'actions qui lancent du code.</summary>
    static int Validate(DeckConfig cfg, List<string> warnings)
    {
        if (cfg.Profiles.Count > MaxProfiles) throw new InvalidDataException(Loc.F($"Trop de profils (maximum {MaxProfiles})"));
        int buttons = 0, risky = 0;
        foreach (var p in cfg.Profiles)
        {
            Check(p.Name, Loc.T("nom de profil"));
            if (p.Pages.Count > MaxPages) throw new InvalidDataException(Loc.F($"Trop de pages dans « {p.Name} » (maximum {MaxPages})"));
            foreach (var page in p.Pages)
            {
                Check(page.Name, Loc.T("nom de page"));
                Check(page.Url ?? "", Loc.T("adresse de page"));
                foreach (var b in DeckDocument.AllButtons(page.Buttons))
                {
                    if (++buttons > MaxButtons) throw new InvalidDataException(Loc.F($"Trop de boutons (maximum {MaxButtons})"));
                    Check(b.Label, Loc.T("libellé")); Check(b.Icon, Loc.T("icône"));
                    Check(b.States?.Alternate?.Label ?? "", Loc.T("libellé")); Check(b.States?.Alternate?.Icon ?? "", Loc.T("icône"));
                    foreach (var a in DeckDocument.ActionsOf(b))
                    {
                        if (!ActionValidator.KnownTypes.Contains(a.Type.ToLowerInvariant()))
                            throw new InvalidDataException(Loc.F($"Action de type inconnu : « {Truncate(a.Type)} » (bouton « {Truncate(b.Label)} »)"));
                        Check(a.Value, Loc.T("valeur d'action")); Check(a.Args ?? "", Loc.T("arguments d'action"));
                        if (ActionValidator.IsRisky(a)) risky++;
                    }
                    if (b.ImagePath != null && !IconStore.IsValidName(b.ImagePath))
                    {
                        warnings.Add(Loc.F($"Image invalide ignorée sur « {Truncate(b.Label)} »"));
                        b.ImagePath = null;
                    }
                }
            }
        }
        return risky;
    }

    static void Check(string s, string what)
    {
        if (s.Length > MaxStringLength) throw new InvalidDataException(Loc.F($"Un {what} dépasse {MaxStringLength} caractères"));
    }

    static void CheckIcons(DeckConfig cfg, Dictionary<string, byte[]> icons, List<string> warnings)
    {
        foreach (var name in IconNames(cfg.Profiles))
        {
            if (icons.ContainsKey(name)) continue;
            var file = IconStore.Resolve(name);
            if (file == null || !File.Exists(file)) warnings.Add(Loc.F($"Image manquante dans le fichier : {name}"));
        }
    }

    static string Truncate(string s) => s.Length <= 60 ? s : s[..60] + "…";
}
