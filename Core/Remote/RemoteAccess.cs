using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StreamDak.Integrations;

namespace StreamDak.Remote;

/// <summary>Téléphone appairé. Seule l'empreinte de sa clé est gardée : la clé elle-même n'existe que sur le téléphone.</summary>
/// <param name="Id">Identifiant public.</param>
/// <param name="Name">Nom affiché dans les paramètres (« iPhone »).</param>
/// <param name="KeyHash">Empreinte SHA-256 de la clé.</param>
/// <param name="PairedAt">Date de l'appairage (UTC).</param>
public sealed record RemotePhone(string Id, string Name, string KeyHash, DateTime PairedAt);

/// <summary>
/// Qui a le droit d'utiliser la télécommande : code d'appairage à usage unique et de courte durée, une clé par téléphone, révocation immédiate.
/// Utilisable depuis plusieurs threads (serveur et paramètres).
/// </summary>
public sealed class RemoteAccess
{
    const string StoreKey = "remote.phones";
    // Sans 0/O, 1/I/L ni U : un code recopié à la main ne prête pas à confusion. 30 signes sur 8 positions : environ 39 bits, pour cinq essais
    const string Alphabet = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
    /// <summary>Longueur du code, sans le tiret.</summary>
    public const int CodeLength = 8;
    /// <summary>Codes faux acceptés avant que le code en cours ne soit annulé.</summary>
    public const int MaxAttempts = 5;
    /// <summary>Nombre maximal de téléphones appairés.</summary>
    public const int MaxPhones = 10;
    /// <summary>Durée de vie d'un code.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);

    readonly ISecretStore _store;
    readonly Func<DateTime> _now;
    readonly object _gate = new();
    List<RemotePhone>? _phones;
    string? _code;
    DateTime _codeUntil;
    int _attempts;

    /// <summary>Accès enregistrés dans <paramref name="store"/> ; <paramref name="now"/> (UTC) est remplacé par les tests.</summary>
    public RemoteAccess(ISecretStore store, Func<DateTime>? now = null) { _store = store; _now = now ?? (() => DateTime.UtcNow); }

    /// <summary>Un téléphone vient d'être appairé (levé hors du thread d'interface).</summary>
    public event Action<RemotePhone>? Paired;
    /// <summary>Un téléphone vient d'être révoqué (identifiant) : ses connexions ouvertes doivent être coupées.</summary>
    public event Action<string>? Revoked;
    /// <summary>Le code en cours a changé de validité (annulé après trop d'essais).</summary>
    public event Action? CodeCancelled;

    /// <summary>Téléphones appairés, dans l'ordre d'appairage.</summary>
    public IReadOnlyList<RemotePhone> Phones { get { lock (_gate) return Load().ToList(); } }

    /// <summary>Temps restant du code en cours, ou null s'il n'y en a pas.</summary>
    public TimeSpan? CodeRemaining { get { lock (_gate) return _code != null && _codeUntil > _now() ? _codeUntil - _now() : null; } }

    /// <summary>Crée un nouveau code (l'ancien ne vaut plus rien) et le retourne sans tiret.</summary>
    public string StartPairing()
    {
        lock (_gate)
        {
            _code = RandomNumberGenerator.GetString(Alphabet, CodeLength);
            _codeUntil = _now() + CodeLifetime;
            _attempts = 0;
            return _code;
        }
    }

    /// <summary>Annule le code en cours.</summary>
    public void CancelPairing() { lock (_gate) _code = null; }

    /// <summary>
    /// Appaire un téléphone si le code est le bon : retourne sa clé (à lui remettre une seule fois), ou null. Le code sert une fois ; il est annulé après
    /// <see cref="MaxAttempts"/> erreurs.
    /// </summary>
    public string? Pair(string? code, string name)
    {
        RemotePhone phone;
        string key;
        bool cancelled = false;
        lock (_gate)
        {
            if (_code == null || _codeUntil <= _now()) { _code = null; return null; }
            var typed = new string((code ?? "").Where(char.IsAsciiLetterOrDigit).Take(CodeLength + 1).ToArray()).ToUpperInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(typed), Encoding.ASCII.GetBytes(_code)))
            {
                if (++_attempts >= MaxAttempts) { _code = null; cancelled = true; }
                key = ""; phone = null!;
            }
            else
            {
                var phones = Load();
                if (phones.Count >= MaxPhones) { Log.Warn($"Télécommande : {MaxPhones} téléphones déjà appairés, appairage refusé"); return null; }
                _code = null;   // usage unique, même si la suite échoue
                var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                phone = new RemotePhone(Convert.ToHexString(RandomNumberGenerator.GetBytes(6)), name, Hash(secret), _now());
                var updated = phones.Append(phone).ToList();
                Save(updated);
                key = phone.Id + "." + secret;
            }
        }
        if (cancelled) { Log.Warn("Télécommande : trop de codes faux, code d'appairage annulé"); CodeCancelled?.Invoke(); }
        if (key.Length == 0) return null;
        Log.Info($"Télécommande : « {phone.Name} » appairé");
        Paired?.Invoke(phone);
        return key;
    }

    /// <summary>Téléphone qui possède cette clé, ou null (clé absente, fausse ou révoquée).</summary>
    public RemotePhone? Authenticate(string? key)
    {
        if (key == null || key.Length > 128 || key.IndexOf('.') is not (> 0 and var dot)) return null;
        lock (_gate)
        {
            var phone = Load().FirstOrDefault(p => p.Id == key[..dot]);
            return phone != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(key[(dot + 1)..])), Encoding.ASCII.GetBytes(phone.KeyHash)) ? phone : null;
        }
    }

    /// <summary>Retire un téléphone : sa clé ne vaut plus rien. Lève une exception d'entrée-sortie si le retrait ne peut pas être enregistré (il vaut alors jusqu'à l'arrêt).</summary>
    public void Revoke(string id)
    {
        lock (_gate)
        {
            var kept = Load().Where(p => p.Id != id).ToList();
            _phones = kept;   // d'abord en mémoire : refusé tout de suite, même si le disque ne suit pas
        }
        Revoked?.Invoke(id);   // hors du verrou : les connexions coupées peuvent rappeler Authenticate
        lock (_gate) Save(Load());
        Log.Info("Télécommande : téléphone révoqué");
    }

    static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    List<RemotePhone> Load()
    {
        if (_phones != null) return _phones;
        try { return _phones = _store.Get(StoreKey) is { Length: > 0 } json ? JsonSerializer.Deserialize<List<RemotePhone>>(json) ?? new() : new(); }
        catch (JsonException ex) { Log.Warn("Téléphones appairés illisibles : " + ex.Message); return _phones = new(); }
    }

    void Save(List<RemotePhone> phones)
    {
        _store.Set(StoreKey, phones.Count == 0 ? null : JsonSerializer.Serialize(phones));
        _phones = phones;
    }
}
