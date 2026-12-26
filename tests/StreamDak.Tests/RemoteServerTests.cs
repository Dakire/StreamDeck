using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using StreamDak.Remote;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Deck factice : retient les demandes reçues et publie des vues à la demande.</summary>
sealed class FakeRemoteDeck : IRemoteDeck
{
    public List<RemoteCommand> Commands { get; } = new();
    public bool Accept { get; set; } = true;
    public volatile bool Watched;
    public event Action<string>? Changed;
    public void Publish(string view) => Changed?.Invoke(view);
    public volatile string View = "{\"profile\":\"Bureau\"}";
    public int Snapshots;
    public Task<string> SnapshotAsync() { System.Threading.Interlocked.Increment(ref Snapshots); return Task.FromResult(View); }
    public Task<bool> ExecuteAsync(RemoteCommand command) { lock (Commands) Commands.Add(command); return Task.FromResult(Accept); }
    public void SetWatched(bool watched) => Watched = watched;
    public byte[]? Image(string name) => name == "a.png" ? new byte[] { 1, 2, 3 } : null;
    public byte[] IconFont => new byte[] { 0, 1, 0, 0 };
}

/// <summary>Serveur de la télécommande sur l'adresse de bouclage : vraie connexion TLS, vrai HTTP, deck factice.</summary>
public sealed class RemoteServerTests : IDisposable
{
    readonly MemorySecrets _store = new();
    readonly FakeRemoteDeck _deck = new();
    readonly RemoteAccess _access;
    readonly RemoteIdentity _identity;
    readonly RemoteServer _server;
    readonly string _host;

    public RemoteServerTests()
    {
        _access = new RemoteAccess(_store);
        _identity = RemoteIdentity.LoadOrCreate(_store, Array.Empty<IPAddress>(), DateTimeOffset.UtcNow);
        _server = new RemoteServer(_access, _deck, () => _identity, 0, IPAddress.Loopback);
        _server.Start();
        _host = $"127.0.0.1:{_server.Port}";
    }

    public void Dispose() { _server.Dispose(); _identity.Dispose(); }

    static X509ChainPolicy Trusting(RemoteIdentity identity)
    {
        var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        policy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(identity.AuthorityBytes));
        return policy;
    }

    /// <summary>Navigateur du téléphone : n'accepte le serveur que par l'autorité installée, garde les cookies.</summary>
    HttpClient Phone() => new(new SocketsHttpHandler { SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = Trusting(_identity) } }) { BaseAddress = new Uri($"https://{_host}/") };

    HttpRequestMessage Post(string path, string json, string? origin = "same", string type = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, type) };
        if (origin != null) request.Headers.Add("Origin", origin == "same" ? "https://" + _host : origin);
        return request;
    }

    async Task<HttpClient> PairedAsync()
    {
        var phone = Phone();
        var reply = await phone.SendAsync(Post("api/appairer", $"{{\"code\":\"{_access.StartPairing()}\"}}"));
        Assert.Equal(HttpStatusCode.NoContent, reply.StatusCode);
        return phone;
    }

    [Fact]
    public async Task ThePageIsServedWithAStrictPolicyAndNoInlineScript()
    {
        using var phone = Phone();
        var page = await phone.GetAsync("");
        var policy = string.Join(' ', page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
        var html = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain("style=", html);
        Assert.DoesNotContain("onclick", html);
        foreach (var path in new[] { "app.js", "style.css", "manifest.webmanifest", "icone.png", "police.ttf", "certificat", "streamdak.crt", "aide" })
            Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(path)).StatusCode);
        Assert.Equal("application/x-x509-ca-cert", (await phone.GetAsync("streamdak.crt")).Content.Headers.ContentType!.MediaType);
        var help = await phone.GetStringAsync("aide");
        Assert.DoesNotContain("<script", help);
        Assert.DoesNotContain("style=", help);
        Assert.DoesNotContain("innerHTML", await phone.GetStringAsync("app.js"));   // tout texte reçu passe par textContent
    }

    [Fact]
    public async Task WithoutPairingNothingOfTheDeckIsReadableOrPressable()
    {
        using var phone = Phone();
        foreach (var path in new[] { "api/etat", "api/flux", "image/a.png" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(Post("api/commande", "{\"do\":\"press\",\"n\":1}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync("config.json")).StatusCode);
        Assert.Empty(_deck.Commands);
    }

    [Fact]
    public async Task ACodePairsOnePhoneOnlyAndItsKeyStaysOutOfReachOfScripts()
    {
        using var phone = Phone();
        var code = _access.StartPairing();
        var body = $"{{\"code\":\"{code[..4].ToLowerInvariant()}-{code[4..]}\"}}";   // recopié à la main : minuscules et tiret acceptés
        var reply = await phone.SendAsync(Post("api/appairer", body));
        var cookie = Assert.Single(reply.Headers.GetValues("Set-Cookie"));
        foreach (var flag in new[] { "__Host-", "Secure", "HttpOnly", "SameSite=Strict" }) Assert.Contains(flag, cookie);
        Assert.Contains("Bureau", await phone.GetStringAsync("api/etat"));

        using var second = Phone();
        Assert.Equal(HttpStatusCode.Forbidden, (await second.SendAsync(Post("api/appairer", body))).StatusCode);
        Assert.Single(_access.Phones);
        Assert.DoesNotContain(cookie.Split('=', ';')[1].Split('.')[1], _store.Get("remote.phones"));   // seule l'empreinte est gardée
    }

    [Fact]
    public async Task TheOnlyOrdersAreTheFiveKnownOnes()
    {
        using var phone = await PairedAsync();
        foreach (var ok in new[] { "{\"do\":\"press\",\"n\":7}", "{\"do\":\"page\",\"n\":0}", "{\"do\":\"sub\",\"n\":1}", "{\"do\":\"profile\",\"name\":\"Jeux\"}", "{\"do\":\"back\"}" })
            Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(Post("api/commande", ok))).StatusCode);
        Assert.Equal(new[] { RemoteCommandKind.Press, RemoteCommandKind.Page, RemoteCommandKind.Sub, RemoteCommandKind.Profile, RemoteCommandKind.Back }, _deck.Commands.Select(c => c.Kind));

        // Les commandes de l'API locale (action libre, édition) n'existent pas ici
        foreach (var bad in new[] { "{\"cmd\":\"run\",\"action\":{\"type\":\"launch\",\"value\":\"calc\"}}", "{\"do\":\"run\",\"action\":{\"type\":\"launch\",\"value\":\"calc\"}}",
                     "{\"do\":\"edit\"}", "{\"do\":\"press\"}", "{\"do\":\"press\",\"n\":-1}", "{\"do\":\"press\",\"n\":\"7\"}", "[]", "", "{" })
            Assert.Equal(HttpStatusCode.BadRequest, (await phone.SendAsync(Post("api/commande", bad))).StatusCode);
        Assert.Equal(5, _deck.Commands.Count);

        _deck.Accept = false;   // bouton qui n'est plus affiché
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(Post("api/commande", "{\"do\":\"press\",\"n\":7}"))).StatusCode);
    }

    [Fact]
    public async Task AnotherSiteOpenedOnThePhoneCannotPressAnything()
    {
        using var phone = await PairedAsync();
        const string press = "{\"do\":\"press\",\"n\":1}";
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.SendAsync(Post("api/commande", press, "https://exemple.org"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.SendAsync(Post("api/commande", press, null))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await phone.SendAsync(Post("api/commande", press, type: "text/plain"))).StatusCode);   // envoi permis sans autorisation préalable
        Assert.Empty(_deck.Commands);
    }

    [Fact]
    public async Task AForeignNamePointedAtThePcIsRefused() =>   // DNS rebinding : le nom étranger reste dans Host
        Assert.StartsWith("HTTP/1.1 421", await RawAsync($"GET / HTTP/1.1\r\nHost: exemple.org:{_server.Port}\r\n\r\n"));

    /// <summary>Première ligne de la réponse à une requête écrite telle quelle.</summary>
    async Task<string?> RawAsync(string raw)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _server.Port);
        await using var tls = new SslStream(client.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1", CertificateChainPolicy = Trusting(_identity) });
        await tls.WriteAsync(Encoding.ASCII.GetBytes(raw));
        using var reader = new StreamReader(tls);
        return await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    static async Task<string?> NextViewAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) is { } line)
            if (line.StartsWith("data: ", StringComparison.Ordinal)) return line[6..];
        return null;
    }

    [Fact]
    public async Task ChangesArriveLiveAndARevokedPhoneIsCutAtOnce()
    {
        using var phone = await PairedAsync();
        using var stream = new StreamReader(await phone.GetStreamAsync("api/flux"));
        Assert.Contains("Bureau", await NextViewAsync(stream));
        Assert.True(_deck.Watched);
        Assert.Single(_server.Connected);

        _deck.Publish("{\"profile\":\"Jeux\"}");
        Assert.Contains("Jeux", await NextViewAsync(stream));

        _access.Revoke(_access.Phones[0].Id);
        string? after;
        try { after = await NextViewAsync(stream); } catch (IOException) { after = null; }   // coupée net, ou terminée
        Assert.Null(after);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("api/etat")).StatusCode);
        Assert.Empty(new RemoteAccess(_store).Phones);   // toujours retiré après un redémarrage
        for (int i = 0; i < 100 && _deck.Watched; i++) await Task.Delay(20);
        Assert.False(_deck.Watched);
    }

    [Theory]
    [InlineData("GET / HTTP/1.1\r\nHost: {0}\r\nTransfer-Encoding: chunked\r\n\r\n")]
    [InlineData("POST /api/commande HTTP/1.1\r\nHost: {0}\r\nContent-Length: 999999\r\n\r\n")]
    [InlineData("POST /api/commande HTTP/1.1\r\nHost: {0}\r\nContent-Length: 2\r\nContent-Length: 3\r\n\r\n{{}}")]
    [InlineData("GET / HTTP/1.1\r\nHost: {0}\r\n Suite: repli\r\n\r\n")]
    [InlineData("n'importe quoi\r\n\r\n")]
    public async Task AmbiguousOrOversizedRequestsAreRefused(string raw) =>
        Assert.StartsWith("HTTP/1.1 400", await RawAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, raw, _host)));

    [Fact]
    public async Task TheSignOfLifeIsAnEventThePageCanWatch()
    {
        using var sent = new MemoryStream();
        await new HttpWire(sent).WriteEventAsync(null, System.Threading.CancellationToken.None);
        Assert.Equal("event: vie\ndata:1\n\n", Encoding.UTF8.GetString(sent.ToArray()));
        using var phone = Phone();
        Assert.Contains("addEventListener('vie'", await phone.GetStringAsync("app.js"));
    }

    [Fact]
    public async Task PlainHttpGetsNoAnswer()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri($"http://{_host}/")));
    }

    [Fact]
    public void NeitherTheCodeNorTheKeyReachesTheLog()
    {
        var code = _access.StartPairing();
        var key = _access.Pair(code, "iPhone")!;
        var log = string.Join('\n', Log.Recent());
        Assert.DoesNotContain(code, log);
        Assert.DoesNotContain(key.Split('.')[1], log);
    }
}

/// <summary>Appairage, certificats et adresses, sans réseau.</summary>
public class RemoteAccessTests
{
    [Fact]
    public void ACodeExpiresAndIsCancelledAfterTooManyMistakes()
    {
        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var access = new RemoteAccess(new MemorySecrets(), () => now);
        Assert.Null(access.Pair("", "x"));              // aucun code en cours
        var code = access.StartPairing();
        now += RemoteAccess.CodeLifetime;
        Assert.Null(access.CodeRemaining);
        Assert.Null(access.Pair(code, "x"));

        code = access.StartPairing();
        for (int i = 0; i < RemoteAccess.MaxAttempts - 1; i++) Assert.Null(access.Pair("22222222", "x"));
        Assert.NotNull(access.CodeRemaining);
        Assert.Null(access.Pair("22222222", "x"));
        Assert.Null(access.Pair(code, "x"));            // même le bon code ne vaut plus rien
        Assert.Empty(access.Phones);
    }

    [Fact]
    public void ANewCodeReplacesTheOldOneAndPhonesAreLimited()
    {
        var access = new RemoteAccess(new MemorySecrets());
        var old = access.StartPairing();
        var code = access.StartPairing();
        Assert.Null(access.Pair(old, "x"));
        Assert.NotNull(access.Pair(code, "x"));
        for (int i = 1; i < RemoteAccess.MaxPhones; i++) Assert.NotNull(access.Pair(access.StartPairing(), "x"));
        Assert.Null(access.Pair(access.StartPairing(), "de trop"));
        Assert.Equal(RemoteAccess.MaxPhones, access.Phones.Count);
    }

    [Fact]
    public void AKeyOpensOnlyItsOwnPhone()
    {
        var access = new RemoteAccess(new MemorySecrets());
        var a = access.Pair(access.StartPairing(), "A")!;
        var b = access.Pair(access.StartPairing(), "B")!;
        Assert.Equal("A", access.Authenticate(a)!.Name);
        Assert.Null(access.Authenticate(a.Split('.')[0] + "." + b.Split('.')[1]));
        foreach (var bad in new[] { null, "", ".", "x.", a.Split('.')[0], a + "0", new string('a', 5000) }) Assert.Null(access.Authenticate(bad));
    }

    [Theory]
    [InlineData("192.168.1.20", true)] [InlineData("10.3.4.5", true)] [InlineData("172.16.0.1", true)] [InlineData("172.31.255.1", true)] [InlineData("169.254.7.7", true)]
    [InlineData("127.0.0.1", true)] [InlineData("::ffff:192.168.1.20", true)]
    [InlineData("172.32.0.1", false)] [InlineData("192.169.1.1", false)] [InlineData("8.8.8.8", false)] [InlineData("100.64.0.1", false)] [InlineData("2001:db8::1", false)] [InlineData("::ffff:8.8.8.8", false)]
    public void OnlyPrivateAddressesAreLocal(string address, bool local) => Assert.Equal(local, LocalNetwork.IsLocal(IPAddress.Parse(address)));

    static bool Trusted(RemoteIdentity identity)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(identity.AuthorityBytes));
        return chain.Build(identity.Server);
    }

    [Fact]
    public void TheAuthorityIsWorthlessOutsideTheLocalNetwork()
    {
        using var home = RemoteIdentity.LoadOrCreate(new MemorySecrets(), new[] { IPAddress.Parse("192.168.1.20") }, DateTimeOffset.UtcNow);
        Assert.True(Trusted(home));
        using var abroad = RemoteIdentity.LoadOrCreate(new MemorySecrets(), new[] { IPAddress.Parse("8.8.8.8") }, DateTimeOffset.UtcNow);
        Assert.False(Trusted(abroad));   // signé, mais refusé : l'autorité est bornée aux adresses privées
    }

    [Fact]
    public void CertificatesAreKeptUntilTheNetworkOrTheDateRequiresNewOnes()
    {
        var store = new MemorySecrets();
        var now = DateTimeOffset.UtcNow;
        var home = new[] { IPAddress.Parse("192.168.1.20") };
        string server, authority;
        using (var first = RemoteIdentity.LoadOrCreate(store, home, now)) (server, authority) = (first.Server.Thumbprint, first.Fingerprint);
        using (var again = RemoteIdentity.LoadOrCreate(store, home, now)) Assert.Equal(server, again.Server.Thumbprint);
        using (var office = RemoteIdentity.LoadOrCreate(store, new[] { IPAddress.Parse("10.0.0.5") }, now))
        {
            Assert.NotEqual(server, office.Server.Thumbprint);
            Assert.Equal(authority, office.Fingerprint);   // une autorité installée sur le téléphone reste valable
            server = office.Server.Thumbprint;
        }
        using (var back = RemoteIdentity.LoadOrCreate(store, home, now)) Assert.Equal(server, back.Server.Thumbprint);   // les deux réseaux sont couverts
        using (var later = RemoteIdentity.LoadOrCreate(store, home, now.AddDays(380)))
        {
            Assert.NotEqual(server, later.Server.Thumbprint);
            Assert.Equal(authority, later.Fingerprint);
        }
    }
}
