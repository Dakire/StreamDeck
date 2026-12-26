using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace StreamDak;

/// <summary>Lecture et écriture de config.json : migration, écriture atomique, sauvegardes automatiques.</summary>
public static class ConfigStore
{
    /// <summary>Nombre de sauvegardes conservées ; les plus anciennes sont supprimées.</summary>
    public const int MaxBackups = 15;

    /// <summary>
    /// Dossier de configuration : %APPDATA%\StreamDak, ou le dossier de la variable STREAMDAK_DATA_DIR (essais, installation portable).
    /// L'ancienne variable TOUCHDECK_DATA_DIR reste acceptée. Aucun accès disque ici : voir <see cref="MigrateLegacyDirectory()"/>.
    /// </summary>
    public static string Dir { get; private set; } = DefaultDirectory(
        Environment.GetEnvironmentVariable("STREAMDAK_DATA_DIR"),
        Environment.GetEnvironmentVariable("TOUCHDECK_DATA_DIR"),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>Une variable d'environnement l'emporte (la nouvelle avant l'ancienne), sinon %APPDATA%\StreamDak.</summary>
    internal static string DefaultDirectory(string? env, string? legacyEnv, string appData) =>
        env is { Length: > 0 } ? Path.GetFullPath(env)
        : legacyEnv is { Length: > 0 } ? Path.GetFullPath(legacyEnv)
        : Path.Combine(appData, "StreamDak");

    /// <summary>
    /// À appeler une fois au démarrage, avant tout accès à la configuration : si le dossier par défaut %APPDATA%\StreamDak n'existe pas et que
    /// l'ancien %APPDATA%\TouchDeck existe, ce dernier est déplacé (configuration, secrets, plugins et images suivent le renommage du produit).
    /// Si le déplacement échoue (dossier tenu par une ancienne instance), l'ancien dossier reste utilisé. Sans effet quand le dossier est imposé
    /// par une variable d'environnement. Retourne true si un déplacement a eu lieu.
    /// </summary>
    public static bool MigrateLegacyDirectory() => MigrateLegacyDirectory(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    internal static bool MigrateLegacyDirectory(string appData)
    {
        var current = Path.Combine(appData, "StreamDak");
        var legacy = Path.Combine(appData, "TouchDeck");
        if (!string.Equals(Path.GetFullPath(Dir), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase)) return false;
        if (Directory.Exists(current) || !Directory.Exists(legacy)) return false;
        try { Directory.Move(legacy, current); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dir = legacy;
            return false;
        }
    }

    /// <summary>Chemin de config.json.</summary>
    public static string FilePath => Path.Combine(Dir, "config.json");
    /// <summary>Dossier des images importées (noms de hachage, voir IconStore).</summary>
    public static string IconsDir => Path.Combine(Dir, "Icons");
    /// <summary>Dossier des sauvegardes automatiques.</summary>
    public static string BackupsDir => Path.Combine(Dir, "Backups");
    /// <summary>Copie du dernier fichier aux secrets en clair, faite avant leur premier chiffrement et supprimée au démarrage suivant s'ils se relisent (ADR 0050).</summary>
    public static string PlainCopyPath => Path.Combine(Dir, "config.avant-chiffrement.json");
    static string LegacyBackupPath => Path.Combine(Dir, "config.v1.backup.json");

    /// <summary>Change le dossier de configuration (tests).</summary>
    public static void UseDirectory(string dir)
    {
        Dir = dir; _lastWrittenHash = null; _copyBeforeWrite = false; _protectedOnDisk = false; _plainCopyIsNew = false; HasPlainSecretsOnDisk = false;
        ConfigSecrets.Forget();
    }

    /// <summary>Options JSON du format : indentation, clés tolérées sans distinction de casse, valeurs par défaut omises (voir les JsonIgnore de Models.cs).</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 64,
    };

    /// <summary>Clé <c>Language</c> du fichier, lue avant tout le reste (les textes sont fixés au démarrage) ; null si elle est absente ou si le fichier est illisible.</summary>
    public static string? PeekLanguage()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            using var json = JsonDocument.Parse(AtomicFile.ReadAllText(FilePath));
            return json.RootElement.TryGetProperty("Language", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }   // le chargement complet le signalera
    }

    /// <summary>Résultat du chargement de config.json.</summary>
    /// <param name="Config">Configuration normalisée.</param>
    /// <param name="Migrated">true si l'ancien format vient d'être converti (et réécrit).</param>
    /// <param name="Warnings">Réparations effectuées, à signaler à l'utilisateur.</param>
    /// <param name="Created">true si config.json n'existait pas : premier lancement (configuration par défaut).</param>
    /// <param name="LockedActions">Requêtes web chiffrées pour un autre compte ou un autre PC, à ressaisir (expliqué par le premier avertissement).</param>
    public sealed record LoadResult(DeckConfig Config, bool Migrated, IReadOnlyList<string> Warnings, bool Created = false, int LockedActions = 0);

    /// <summary>
    /// true si ce dossier a déjà servi (sauvegarde, copie d'un ancien fichier) : config.json absent n'est alors pas un premier lancement.
    /// À lire avant la sauvegarde du démarrage.
    /// </summary>
    public static bool WasUsedBefore() =>
        ListBackups().Count > 0 || File.Exists(LegacyBackupPath) || File.Exists(PlainCopyPath)
        || (Directory.Exists(Dir) && Directory.EnumerateFiles(Dir, "config.invalide-*.json").Any());

    static string? _lastWrittenHash;

    /// <summary>true si le dernier config.json lu contenait un secret de requête web en clair : il est à réécrire, même si rien d'autre ne change.</summary>
    public static bool HasPlainSecretsOnDisk { get; private set; }

    /// <summary>Charge config.json (créé avec <see cref="DefaultConfig"/> s'il n'existe pas). Lève <see cref="System.IO.InvalidDataException"/> si le fichier est invalide.</summary>
    public static DeckConfig Load() => LoadWithInfo().Config;

    /// <summary>Comme <see cref="Load"/>, en indiquant aussi la migration et les réparations.</summary>
    public static LoadResult LoadWithInfo()
    {
        Directory.CreateDirectory(Dir);
        if (!File.Exists(FilePath))
        {
            var def = DefaultConfig();
            Save(def);
            return new LoadResult(def, false, Array.Empty<string>(), Created: true);
        }
        var text = AtomicFile.ReadAllText(FilePath);
        var cfg = Parse(text, out var info);
        HasPlainSecretsOnDisk = info.PlainSecrets;
        bool finish;
        lock (WriteGate)
        {
            _copyBeforeWrite = false;   // le fichier a été lu : plus rien à mettre de côté
            _protectedOnDisk = text.Contains(ConfigSecrets.Prefix, StringComparison.Ordinal);
            finish = _protectedOnDisk && !_plainCopyIsNew && info.LockedActions == 0 && ConfigSecrets.Protector != null && File.Exists(PlainCopyPath);
        }
        if (info.Migrated)
        {
            // Première lecture d'un ancien fichier : copie intacte avant toute réécriture
            // Au mieux : la migration continue même si la copie échoue, mais l'échec est consigné
            try { if (!File.Exists(LegacyBackupPath)) AtomicFile.WriteAllText(LegacyBackupPath, text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Copie de l'ancien fichier impossible avant migration", ex); }
            // Fichier en lecture seule ou disque plein : la configuration est bien lue, elle sera réécrite à la prochaine modification
            try { Save(cfg); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Configuration migrée, mais pas encore réécrite", ex); }
        }
        if (finish) FinishProtection();
        return new LoadResult(cfg, info.Migrated, info.Warnings, LockedActions: info.LockedActions);
    }

    /// <summary>Analyse un JSON de configuration (ancien ou nouveau format) et le normalise. Lève <see cref="InvalidDataException"/>.</summary>
    public static DeckConfig Parse(string json) => Parse(json, out _);

    /// <summary>Analyse un JSON de configuration et le normalise. Lève <see cref="System.IO.InvalidDataException"/>.</summary>
    /// <param name="json">Contenu du fichier (ancien ou nouveau format).</param>
    /// <param name="info">Migration et réparations effectuées.</param>
    public static DeckConfig Parse(string json, out NormalizeResult info)
    {
        DeckConfig? cfg;
        try { cfg = JsonSerializer.Deserialize<DeckConfig>(json, Options); }
        catch (JsonException ex) { throw new InvalidDataException(Loc.T("JSON invalide : ") + ex.Message, ex); }
        if (cfg == null) throw new InvalidDataException(Loc.T("configuration vide"));
        info = ConfigNormalizer.Normalize(cfg);
        bool plain = ConfigSecrets.HasPlain(cfg);
        int locked = ConfigSecrets.Unprotect(cfg);
        if (locked > 0)
            info = new NormalizeResult(info.Migrated, info.Warnings.Prepend(Loc.F($"{locked} requête(s) web chiffrée(s) pour un autre compte Windows ou un autre PC : ressaisis leur adresse et leurs en-têtes. Les valeurs chiffrées sont conservées.")).ToList())
            { LockedActions = locked };
        info = info with { PlainSecrets = plain };
        return cfg;
    }

    /// <summary>JSON du format config.json, secrets des requêtes web en clair (export, qui les masque lui-même). Pour le disque : <see cref="SerializeForDisk"/>.</summary>
    public static string Serialize(DeckConfig cfg) => JsonSerializer.Serialize(cfg, Options);

    /// <summary>JSON à écrire sur le disque : comme <see cref="Serialize"/>, secrets des requêtes web chiffrés (<see cref="ConfigSecrets"/>).</summary>
    public static string SerializeForDisk(DeckConfig cfg) => ConfigSecrets.Serialize(cfg);

    /// <summary>Écrit dans un fichier temporaire puis le substitue : un arrêt en cours d'écriture ne corrompt jamais config.json.</summary>
    public static void Save(DeckConfig cfg) => SaveJson(SerializeForDisk(cfg));

    static readonly object WriteGate = new();

    /// <summary>
    /// Écrit un JSON déjà sérialisé (instantané pris par l'appelant) : utilisable hors du thread d'interface, les écritures sont sérialisées.
    /// </summary>
    public static void SaveJson(string json)
    {
        lock (WriteGate)
        {
            Directory.CreateDirectory(Dir);
            // Le fichier a déjà ce contenu : pas d'écriture, donc pas de remplacement de fichier ni de rechargement à chaud déclenché
            if (HasSameContent(json)) { Volatile.Write(ref _lastWrittenHash, Hash(json)); return; }
            if (_copyBeforeWrite)
            {
                // Copie impossible : l'erreur remonte, l'appelant garde ses modifications en mémoire et réessaie
                if (File.Exists(FilePath)) Log.Warn($"Fichier de configuration non lu au démarrage, conservé sous {KeepUnreadCopy()}");
                _copyBeforeWrite = false;
            }
            if (!_protectedOnDisk && json.Contains(ConfigSecrets.Prefix, StringComparison.Ordinal))
            {
                KeepPlainCopy();   // impossible : l'erreur remonte, le fichier en clair n'est pas remplacé et l'appelant réessaie
                _protectedOnDisk = true;
            }
            AtomicFile.WriteAllText(FilePath, json);
            Volatile.Write(ref _lastWrittenHash, Hash(json));   // sous le même verrou que l'écriture : voir IsOwnWrite
        }
    }

    static bool _copyBeforeWrite;   // sous WriteGate
    static bool _protectedOnDisk;   // sous WriteGate : le fichier a déjà des valeurs chiffrées
    static bool _plainCopyIsNew;    // sous WriteGate : copie en clair faite pendant cette exécution, le chiffrement n'a pas encore été relu par un autre processus

    static void KeepPlainCopy()
    {
        if (!File.Exists(FilePath)) return;
        var text = AtomicFile.ReadAllText(FilePath);
        if (!ConfigSecrets.HasPlainSecret(text)) return;
        if (!File.Exists(PlainCopyPath)) AtomicFile.WriteAllText(PlainCopyPath, text);
        _plainCopyIsNew = true;
        Log.Info($"Adresses des requêtes web chiffrées dans config.json ; copie du fichier précédent : {Path.GetFileName(PlainCopyPath)}, supprimée au prochain démarrage");
    }

    /// <summary>
    /// Démarrage qui suit le premier chiffrement : les valeurs chiffrées viennent d'être relues, les copies en clair n'ont plus de raison d'être. Les sauvegardes
    /// automatiques sont chiffrées à leur tour, puis la copie est supprimée. Un échec laisse la copie : tout est repris au démarrage suivant.
    /// </summary>
    static void FinishProtection()
    {
        try
        {
            foreach (var backup in ListBackups())
            {
                var text = AtomicFile.ReadAllText(backup.Path);
                if (!ConfigSecrets.HasPlainSecret(text)) continue;
                if (ConfigSecrets.ProtectText(text) is not { } safe) return;   // chiffrement indisponible : réessayé plus tard
                AtomicFile.WriteAllText(backup.Path, safe);
                File.SetLastWriteTime(backup.Path, backup.Time);   // la date affichée reste celle de la sauvegarde
            }
            File.Delete(PlainCopyPath);
            Log.Info("Sauvegardes chiffrées, copie en clair de la configuration supprimée");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Chiffrement des sauvegardes remis au prochain démarrage ({ex.GetType().Name})"); }
    }

    /// <summary>config.json n'a pu être ni lu ni copié (tenu par un autre programme) : il sera copié avant d'être remplacé par le prochain enregistrement.</summary>
    public static void CopyBeforeNextWrite() { lock (WriteGate) _copyBeforeWrite = true; }

    /// <summary>Plus de copies d'un fichier non lu conservées (les plus anciennes sont supprimées).</summary>
    public const int MaxInvalidCopies = 5;

    /// <summary>Copie config.json en <c>config.invalide-&lt;date&gt;.json</c> (sans doublon d'un contenu déjà copié, au plus <see cref="MaxInvalidCopies"/>) ; retourne le nom du fichier.</summary>
    public static string KeepUnreadCopy()
    {
        var content = File.ReadAllBytes(FilePath);
        var existing = new DirectoryInfo(Dir).GetFiles("config.invalide-*.json").OrderByDescending(f => f.Name).ToList();
        foreach (var f in existing)
        {
            try { if (f.Length == content.Length && File.ReadAllBytes(f.FullName).AsSpan().SequenceEqual(content)) return f.Name; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var copy = Path.Combine(Dir, $"config.invalide-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        AtomicFile.WriteAllBytes(copy, content);
        foreach (var old in existing.Skip(MaxInvalidCopies - 1))
        {
            try { old.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"Copie invalide non supprimée ({old.Name}) : {e.Message}"); }
        }
        return Path.GetFileName(copy);
    }

    /// <summary>true si config.json existe déjà avec exactement ce contenu (lecture impossible : on réécrira).</summary>
    static bool HasSameContent(string json)
    {
        try { return File.Exists(FilePath) && new FileInfo(FilePath).Length == Encoding.UTF8.GetByteCount(json) && File.ReadAllText(FilePath) == json; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// true si le fichier sur disque est exactement ce que nous venons d'écrire (le rechargement à chaud l'ignore). Attend la fin d'une écriture en cours :
    /// comparé au milieu, l'ancien contenu passerait pour une modification externe et serait rechargé à la place de la dernière modification.
    /// </summary>
    public static bool IsOwnWrite()
    {
        try
        {
            lock (WriteGate) { var written = Volatile.Read(ref _lastWrittenHash); return written != null && Hash(AtomicFile.ReadAllText(FilePath)) == written; }
        }
        // Fichier en cours de remplacement ou verrouillé par l'éditeur externe : on le relira (ce n'est pas une erreur)
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>Copie profonde par sérialisation JSON : la copie ne partage aucune liste avec l'original (annuler, presse-papiers).</summary>
    public static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    // ---------- sauvegardes ----------

    /// <summary>Fichier de sauvegarde du dossier Backups.</summary>
    /// <param name="Path">Chemin complet.</param>
    /// <param name="Time">Date de dernière écriture.</param>
    /// <param name="Size">Taille en octets.</param>
    public sealed record BackupInfo(string Path, DateTime Time, long Size)
    {
        /// <summary>Nom du fichier, affiché dans les paramètres.</summary>
        public string Name => System.IO.Path.GetFileName(Path);
    }

    /// <summary>Copie la configuration courante dans Backups (sauf si identique à la dernière). Retourne le chemin ou null.</summary>
    public static string? CreateBackup(DeckConfig cfg)
    {
        try
        {
            Directory.CreateDirectory(BackupsDir);
            var json = SerializeForDisk(cfg);
            var last = ListBackups().FirstOrDefault();
            if (last != null && Hash(AtomicFile.ReadAllText(last.Path)) == Hash(json)) return null;
            string path;
            int n = 0;
            do { path = Path.Combine(BackupsDir, $"config-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{n++:00}.json"); }
            while (File.Exists(path));
            AtomicFile.WriteAllText(path, json);
            PruneBackups(LimitOf(cfg));
            return path;
        }
        // La sauvegarde ne doit jamais empêcher l'opération qu'elle précède (import, démarrage) : on consigne et on continue
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Sauvegarde de la configuration impossible", ex); return null; }
    }

    /// <summary>Plus petite et plus grande limite de sauvegardes acceptées.</summary>
    public const int MinBackupLimit = 1, MaxBackupLimit = 100;

    /// <summary>Nombre de sauvegardes à conserver : <see cref="DeckConfig.BackupLimit"/> borné, ou <see cref="MaxBackups"/> par défaut.</summary>
    public static int LimitOf(DeckConfig cfg) => Math.Clamp(cfg.BackupLimit ?? MaxBackups, MinBackupLimit, MaxBackupLimit);

    /// <summary>Supprime les sauvegardes les plus anciennes au-delà de <paramref name="keep"/>. Retourne le nombre supprimé.</summary>
    public static int PruneBackups(int keep)
    {
        int deleted = 0;
        foreach (var old in ListBackups().Skip(Math.Max(0, keep)))
            if (TryDelete(old.Path)) deleted++;
        return deleted;
    }

    /// <summary>Supprime une sauvegarde ; refuse tout fichier hors du dossier Backups (le chemin peut venir de l'interface).</summary>
    public static bool DeleteBackup(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(BackupsDir), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.T("Sauvegarde hors du dossier prévu"));
        return TryDelete(path);
    }

    static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Sauvegarde non supprimée ({System.IO.Path.GetFileName(path)}) : {ex.Message}");
            return false;
        }
    }

    /// <summary>Sauvegardes, de la plus récente à la plus ancienne.</summary>
    public static List<BackupInfo> ListBackups()
    {
        if (!Directory.Exists(BackupsDir)) return new List<BackupInfo>();
        return new DirectoryInfo(BackupsDir).GetFiles("config-*.json")
            .OrderByDescending(f => f.Name)
            .Select(f => new BackupInfo(f.FullName, f.LastWriteTime, f.Length))
            .ToList();
    }

    /// <summary>Lit une sauvegarde ; refuse tout fichier situé hors du dossier Backups (le chemin peut venir de l'interface).</summary>
    public static DeckConfig LoadBackup(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(BackupsDir), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.T("Sauvegarde hors du dossier prévu"));
        return Parse(AtomicFile.ReadAllText(path));
    }

    // ---------- configuration par défaut ----------

    static DeckButton B(string icon, string label, string color, string type, string value, string? args = null) => new()
    {
        Icon = icon, Label = label, Color = color,
        Actions = new List<DeckAction> { new() { Type = type, Value = value, Args = args } },
    };

    /// <summary>Configuration du premier lancement : un profil « Principal » avec une page de raccourcis et une page masquée.</summary>
    public static DeckConfig DefaultConfig() => new()
    {
        Version = ConfigNormalizer.CurrentVersion,
        Theme = "dark",
        ActiveProfile = Loc.T("Principal"),
        Profiles = new List<DeckProfile>
        {
            new()
            {
                Name = Loc.T("Principal"),
                Pages = new List<DeckPage>
                {
                    new()
                    {
                        Name = Loc.T("Média"),
                        Buttons = new List<DeckButton>
                        {
                            B("Play24", Loc.T("Lecture / Pause"), "#047857", ActionTypes.Media, "playpause"),
                            B("Previous24", Loc.T("Précédent"), "#334155", ActionTypes.Media, "prev"),
                            B("Next24", Loc.T("Suivant"), "#334155", ActionTypes.Media, "next"),
                            B("SpeakerMute24", Loc.T("Muet"), "#BE123C", ActionTypes.Media, "mute"),
                            B("Speaker124", Loc.T("Volume -"), "#334155", ActionTypes.Media, "voldown"),
                            B("Speaker224", Loc.T("Volume +"), "#334155", ActionTypes.Media, "volup"),
                            B("Desktop24", Loc.T("Bureau"), "#2563EB", ActionTypes.Hotkey, "win+d"),
                            B("Cut24", Loc.T("Capture"), "#2563EB", ActionTypes.Hotkey, "win+shift+s"),
                            B("DataBarVertical24", Loc.T("Gestionnaire"), "#2563EB", ActionTypes.Hotkey, "ctrl+shift+esc"),
                            B("Wrench24", Loc.T("Outils"), "#7C3AED", ActionTypes.Page, Loc.T("Outils")),
                        }
                    },
                    new()
                    {
                        Name = Loc.T("Outils"),
                        Buttons = new List<DeckButton>
                        {
                            B("Notepad24", Loc.T("Bloc-notes"), "#334155", ActionTypes.Launch, "notepad.exe"),
                            B("Calculator24", Loc.T("Calculatrice"), "#334155", ActionTypes.Launch, "calc.exe"),
                            B("Folder24", Loc.T("Explorateur"), "#334155", ActionTypes.Hotkey, "win+e"),
                            B("Globe24", "Google", "#2563EB", ActionTypes.Url, "https://www.google.com"),
                            B("Keyboard24", Loc.T("Texte"), "#334155", ActionTypes.Text, Loc.T("Bonjour !")),
                            B("Timer24", Loc.T("Minuteur 5 min"), "#7C3AED", ActionTypes.Timer, "300"),
                            B("Home24", Loc.T("Retour"), "#B45309", ActionTypes.Page, PageTargets.Home),
                        }
                    },
                }
            }
        }
    };
}
