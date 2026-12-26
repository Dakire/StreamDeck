using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace StreamDak;

/// <summary>Chiffrement d'un texte pour l'utilisateur courant (DPAPI sous Windows, factice dans les tests). Lève une exception en cas d'échec.</summary>
public interface ISecretProtector
{
    /// <summary>Texte chiffré, sans retour à la ligne ni caractère que JSON doive échapper.</summary>
    string Protect(string value);
    /// <summary>Texte d'origine ; lève une exception s'il a été chiffré par un autre compte ou s'il est abîmé.</summary>
    string Unprotect(string value);
}

/// <summary>
/// Secrets des requêtes web dans <c>config.json</c> (ADR 0050) : l'adresse, les en-têtes et le corps d'une étape <c>http</c> sont chiffrés sur le disque
/// (<see cref="Prefix"/> suivi du texte chiffré) et en clair en mémoire. Une valeur en clair écrite à la main est acceptée puis chiffrée. Une valeur
/// indéchiffrable (autre compte, autre PC) est gardée telle quelle : jamais effacée, jamais envoyée.
/// </summary>
public static class ConfigSecrets
{
    /// <summary>
    /// Début d'une valeur chiffrée. Sans deux-points ni espace : une version antérieure n'y voit ni une adresse ni un en-tête valide, et refuse la requête au lieu de l'envoyer.
    /// </summary>
    public const string Prefix = "$protected$1$";

    /// <summary>Chiffrement de la plateforme, posé par la racine de composition ; null : rien n'est chiffré ni déchiffré.</summary>
    public static ISecretProtector? Protector { get; set; }

    /// <summary>
    /// false : aucune <em>nouvelle</em> valeur n'est chiffrée pour l'instant (premier démarrage d'une mise à jour non confirmé : la version précédente, si elle
    /// revient, doit retrouver son fichier, ADR 0038). Une valeur déjà chiffrée sur le disque le reste.
    /// </summary>
    public static Func<bool> MayEncrypt { get; set; } = () => true;

    /// <summary>Message d'une étape dont les valeurs ne se déchiffrent pas.</summary>
    public static string LockedMessage => Loc.T("Adresse ou en-têtes chiffrés pour un autre compte Windows ou un autre PC : ressaisis-les dans le bouton");
    /// <summary>Message affiché quand le chiffrement échoue.</summary>
    public static string FailedMessage => Loc.T("Windows n'a pas pu chiffrer les adresses des requêtes web : elles restent lisibles dans config.json. Nouvel essai au prochain enregistrement.");

    /// <summary>En-têtes sans secret : seuls, ils restent lisibles dans le fichier.</summary>
    static readonly HashSet<string> PlainHeaders = new(StringComparer.OrdinalIgnoreCase) { "Accept", "Accept-Language", "Cache-Control", "Content-Type", "User-Agent" };

    const int MaxKnown = 512;
    static readonly object Gate = new();
    /// <summary>
    /// Forme chiffrée déjà écrite de chaque valeur. DPAPI donne un résultat différent à chaque appel : sans cette mémoire, chaque enregistrement changerait le fichier.
    /// </summary>
    static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal);
    static bool _failing, _failureToReport;

    /// <summary>Oublie les formes chiffrées et l'état d'échec (changement de dossier de configuration, tests).</summary>
    internal static void Forget() { lock (Gate) { Known.Clear(); _failing = _failureToReport = false; } }

    /// <summary>true si le texte est une valeur chiffrée.</summary>
    public static bool IsProtected(string? value) => value != null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>true si l'étape porte une valeur restée chiffrée : elle n'a pas pu être lue sur ce compte, il faut la ressaisir.</summary>
    public static bool IsLocked(DeckAction a) => IsHttp(a) && (IsProtected(a.Value) || IsProtected(a.Headers) || IsProtected(a.Args));

    static bool IsHttp(DeckAction a) => string.Equals(a.Type, ActionTypes.Http, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// true si l'adresse est à chiffrer. Un webhook inconnu ne se distingue pas d'une adresse ordinaire : seules restent lisibles une adresse vide, réduite à
    /// son serveur, ou masquée à l'export.
    /// </summary>
    static bool IsSecretAddress(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0 || v is "https://" or "http://" || IsProtected(v) || v.Contains(ExportRedactor.Marker, StringComparison.Ordinal)) return false;
        return !(Uri.TryCreate(v, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.PathAndQuery is "/" or "" && uri.Fragment.Length == 0);
    }

    static bool AreSecretHeaders(string? headers) =>
        !string.IsNullOrWhiteSpace(headers) && !IsProtected(headers)
        && headers.Split('\n').Select(l => l.Trim()).Any(l => l.Length > 0 && !l.EndsWith(ExportRedactor.Marker, StringComparison.Ordinal)
            && !(l.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon && PlainHeaders.Contains(l[..colon].Trim())));

    /// <summary>true si le corps contient ce qui ressemble à un mot de passe ou à un jeton (mêmes règles que le journal).</summary>
    internal static bool IsSecretBody(string? body) => !string.IsNullOrEmpty(body) && !IsProtected(body) && LogRedactor.Redact(body) != body;

    /// <summary>Les valeurs d'une étape à chiffrer sur le disque.</summary>
    static IEnumerable<string> PlainSecrets(DeckAction a)
    {
        if (!IsHttp(a)) yield break;
        if (IsSecretAddress(a.Value)) yield return a.Value;
        if (AreSecretHeaders(a.Headers)) yield return a.Headers!;
        if (IsSecretBody(a.Args)) yield return a.Args!;
    }

    /// <summary>Toutes les étapes, y compris celles de l'état B d'une bascule et des dossiers ; supporte une configuration non normalisée.</summary>
    internal static IEnumerable<DeckAction> EveryAction(IEnumerable<DeckPage?>? pages)
    {
        foreach (var page in pages ?? [])
            foreach (var a in Walk(page?.Buttons)) yield return a;

        static IEnumerable<DeckAction> Walk(IEnumerable<DeckButton?>? buttons)
        {
            foreach (var b in buttons ?? [])
            {
                if (b == null) continue;
                foreach (var a in b.Actions ?? []) if (a != null) yield return a;
                foreach (var a in b.States?.Alternate?.Actions ?? []) if (a != null) yield return a;
                foreach (var a in Walk(b.Children)) yield return a;
            }
        }
    }

    static IEnumerable<DeckAction> EveryAction(DeckConfig cfg) =>
        EveryAction((cfg.Profiles ?? []).Where(p => p != null).SelectMany(p => p.Pages ?? []).Concat(cfg.Pages ?? []));

    /// <summary>Déchiffre sur place les valeurs lues dans le fichier ; rend le nombre d'étapes restées indéchiffrables (valeurs gardées telles quelles).</summary>
    internal static int Unprotect(DeckConfig cfg)
    {
        int locked = 0;
        string? why = null;
        foreach (var a in EveryAction(cfg))
        {
            if (!IsLocked(a)) continue;
            a.Value = Read(a.Value, ref why)!;
            a.Headers = Read(a.Headers, ref why);
            a.Args = Read(a.Args, ref why);
            if (IsLocked(a)) locked++;
        }
        if (locked > 0) Log.Warn($"{locked} requête(s) web illisible(s) pour ce compte Windows, valeurs chiffrées conservées ({why ?? "chiffrement indisponible"})");
        return locked;
    }

    static string? Read(string? value, ref string? why)
    {
        if (!IsProtected(value) || Protector is not { } protector) return value;
        try
        {
            var plain = protector.Unprotect(value![Prefix.Length..]);
            lock (Gate) { if (Known.Count < MaxKnown) Known.TryAdd(plain, value); }
            return plain;
        }
        // Quelle que soit la panne, la valeur chiffrée reste dans la configuration ; le journal n'a que le type d'erreur
        catch (Exception ex) { why = ex.GetType().Name; return value; }
    }

    /// <summary>Forme écrite sur le disque : chiffrée si possible, en clair sinon (aucune valeur n'est perdue).</summary>
    static string Store(string plain)
    {
        lock (Gate)
        {
            if (Known.TryGetValue(plain, out var known)) return known;
            if (Protector is not { } protector || !MayEncrypt()) return plain;
            try
            {
                var body = protector.Protect(plain);
                if (protector.Unprotect(body) != plain) throw new InvalidDataException("verification");   // vérifié avant de remplacer la valeur en clair
                if (Known.Count >= MaxKnown) Known.Clear();
                _failing = false;
                return Known[plain] = Prefix + body;
            }
            catch (Exception ex)
            {
                if (!_failing) { _failing = _failureToReport = true; Log.Error($"Chiffrement d'une requête web impossible ({ex.GetType().Name}) : valeur laissée en clair"); }
                return plain;
            }
        }
    }

    /// <summary>true une seule fois par panne de chiffrement : l'appelant affiche <see cref="FailedMessage"/>.</summary>
    public static bool TakeFailure() { lock (Gate) { var report = _failureToReport; _failureToReport = false; return report; } }

    /// <summary>true si une valeur de cette configuration n'a encore jamais été chiffrée.</summary>
    public static bool HasUnprotected(DeckConfig cfg)
    {
        if (Protector == null) return false;
        var secrets = EveryAction(cfg).SelectMany(PlainSecrets).ToList();
        lock (Gate) return secrets.Any(s => !Known.ContainsKey(s));
    }

    /// <summary>JSON du fichier, secrets chiffrés. La configuration en mémoire n'est pas modifiée.</summary>
    internal static string Serialize(DeckConfig cfg) =>
        JsonSerializer.Serialize(cfg, Protector != null && HasPlain(cfg) ? DiskOptions.Value : ConfigStore.Options);

    /// <summary>true si ce texte de configuration contient un secret en clair ; false s'il est illisible.</summary>
    internal static bool HasPlainSecret(string json) => ReadRaw(json) is { } cfg && HasPlain(cfg);

    /// <summary>true si une étape a un secret en clair (configuration telle que lue, avant déchiffrement).</summary>
    internal static bool HasPlain(DeckConfig cfg) => EveryAction(cfg).SelectMany(PlainSecrets).Any();

    /// <summary>Le même fichier, secrets chiffrés ; null s'il est illisible, n'en a pas, ou si tous n'ont pas pu être chiffrés.</summary>
    internal static string? ProtectText(string json)
    {
        if (!HasPlainSecret(json)) return null;
        var result = Serialize(ReadRaw(json)!);
        return HasPlainSecret(result) ? null : result;
    }

    static DeckConfig? ReadRaw(string json)
    {
        try { return JsonSerializer.Deserialize<DeckConfig>(json, ConfigStore.Options); }
        catch (JsonException) { return null; }
    }

    /// <summary>Options du format, où les valeurs secrètes d'une étape sont lues sous leur forme chiffrée.</summary>
    static readonly Lazy<JsonSerializerOptions> DiskOptions = new(() =>
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Type != typeof(DeckAction)) return;
            foreach (var p in type.Properties)
                p.Get = p.Name switch
                {
                    nameof(DeckAction.Value) => o => o is DeckAction a && IsHttp(a) && IsSecretAddress(a.Value) ? Store(a.Value) : ((DeckAction)o).Value,
                    nameof(DeckAction.Headers) => o => o is DeckAction a && IsHttp(a) && AreSecretHeaders(a.Headers) ? Store(a.Headers!) : ((DeckAction)o).Headers,
                    nameof(DeckAction.Args) => o => o is DeckAction a && IsHttp(a) && IsSecretBody(a.Args) ? Store(a.Args!) : ((DeckAction)o).Args,
                    _ => p.Get,
                };
        });
        return new JsonSerializerOptions(ConfigStore.Options) { TypeInfoResolver = resolver };
    });
}
