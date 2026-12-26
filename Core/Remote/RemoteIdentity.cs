using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using StreamDak.Integrations;

namespace StreamDak.Remote;

/// <summary>
/// Certificats de la télécommande : une autorité propre à ce PC et le certificat du serveur qu'elle signe. Le téléphone peut accepter l'avertissement du navigateur,
/// ou installer l'autorité une fois pour ne plus jamais le voir. L'autorité est bornée (« name constraints » critiques) aux adresses privées : même volée, elle ne peut
/// se faire passer pour aucun site d'Internet. Les clés privées sont dans le magasin chiffré, jamais dans <c>config.json</c>.
/// </summary>
public sealed class RemoteIdentity : IDisposable
{
    const string AuthorityKey = "remote.authority";
    const string ServerKey = "remote.certificate";
    const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    /// <summary>Au-delà, iOS refuse un certificat de serveur, même signé par une autorité installée (825 jours) ; un an suffit largement.</summary>
    static readonly TimeSpan ServerLifetime = TimeSpan.FromDays(397);
    static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);
    const int MaxAddresses = 12;

    readonly X509Certificate2 _authority;

    RemoteIdentity(X509Certificate2 authority, X509Certificate2 server) { _authority = authority; Server = server; }

    /// <summary>Certificat présenté au téléphone, avec sa clé.</summary>
    public X509Certificate2 Server { get; }

    /// <summary>Autorité à installer sur le téléphone (partie publique seulement).</summary>
    public byte[] AuthorityBytes => _authority.RawData;

    /// <summary>Empreinte SHA-256 de l'autorité, affichée dans les paramètres pour être comparée à celle du téléphone.</summary>
    public string Fingerprint => string.Join(' ', _authority.GetCertHashString(HashAlgorithmName.SHA256).Chunk(4).Select(c => new string(c)));

    /// <summary>
    /// Reprend les certificats enregistrés ou les crée. Le certificat du serveur est gardé tant qu'il couvre les adresses et n'expire pas bientôt :
    /// en changer ferait revenir l'avertissement sur les téléphones qui l'ont accepté.
    /// </summary>
    public static RemoteIdentity LoadOrCreate(ISecretStore store, IReadOnlyList<IPAddress> addresses, DateTimeOffset now)
    {
        var authority = Load(store, AuthorityKey, X509KeyStorageFlags.EphemeralKeySet);
        if (authority == null || authority.NotAfter.ToUniversalTime() < (now + ServerLifetime).UtcDateTime)
        {
            authority?.Dispose();
            store.Set(ServerKey, null);
            using var created = CreateAuthority(now);
            store.Set(AuthorityKey, Convert.ToBase64String(created.Export(X509ContentType.Pkcs12)));
            authority = Load(store, AuthorityKey, X509KeyStorageFlags.EphemeralKeySet) ?? throw new CryptographicException(Loc.T("Autorité de la télécommande illisible"));
        }

        // Clé rangée par Windows et effacée à la libération : Schannel refuse une clé éphémère pour un serveur
        var server = Load(store, ServerKey, X509KeyStorageFlags.DefaultKeySet);
        var covered = server == null ? new List<IPAddress>() : AddressesOf(server);
        if (server == null || server.NotAfter.ToUniversalTime() < (now + RenewBefore).UtcDateTime || addresses.Any(a => !covered.Contains(a)))
        {
            server?.Dispose();
            using var created = CreateServer(authority, addresses.Concat(covered).Append(IPAddress.Loopback).Distinct().Take(MaxAddresses), now);
            store.Set(ServerKey, Convert.ToBase64String(created.Export(X509ContentType.Pkcs12)));
            server = Load(store, ServerKey, X509KeyStorageFlags.DefaultKeySet) ?? throw new CryptographicException(Loc.T("Certificat de la télécommande illisible"));
        }
        return new RemoteIdentity(authority, server);
    }

    static X509Certificate2? Load(ISecretStore store, string key, X509KeyStorageFlags flags)
    {
        if (store.Get(key) is not { Length: > 0 } text) return null;
        try { return X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(text), null, flags); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { Log.Warn("Certificat de la télécommande illisible, recréé : " + ex.Message); return null; }
    }

    static List<IPAddress> AddressesOf(X509Certificate2 certificate) =>
        certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(e => e.EnumerateIPAddresses()).ToList();

    static X509Certificate2 CreateAuthority(DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=StreamDak {Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}, O=StreamDak (ce PC seulement)", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(ServerAuthentication) }, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(PrivateAddressesOnly());
        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
    }

    /// <summary>
    /// Extension « name constraints » (RFC 5280, 4.2.1.10) : seules les adresses privées sont permises. Un type de nom absent ne serait pas limité, d'où le domaine
    /// réservé <c>streamdak.invalid</c>, qui n'existe jamais : aucun nom de domaine ne peut être certifié.
    /// </summary>
    static X509Extension PrivateAddressesOnly()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            foreach (var (address, mask) in LocalNetwork.Ranges)
                using (writer.PushSequence()) writer.WriteOctetString(address.Concat(mask).ToArray(), new Asn1Tag(TagClass.ContextSpecific, 7));
            using (writer.PushSequence()) writer.WriteCharacterString(UniversalTagNumber.IA5String, "streamdak.invalid", new Asn1Tag(TagClass.ContextSpecific, 2));
        }
        return new X509Extension("2.5.29.30", writer.Encode(), true);
    }

    static X509Certificate2 CreateServer(X509Certificate2 authority, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        // Pas de CN : en TLS, Windows le prend pour un nom de domaine, que l'autorité interdit, et refuse tout le certificat
        var request = new CertificateRequest("O=StreamDak", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(ServerAuthentication) }, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));
        var names = new SubjectAlternativeNameBuilder();
        foreach (var address in addresses) names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        using var signed = request.Create(authority, now.AddDays(-1), now + ServerLifetime, RandomNumberGenerator.GetBytes(16));
        return signed.CopyWithPrivateKey(key);
    }

    /// <inheritdoc/>
    public void Dispose() { _authority.Dispose(); Server.Dispose(); }
}
