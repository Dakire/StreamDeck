using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace StreamDak.Remote;

/// <summary>
/// Serveur de la télécommande : HTTPS seulement, réseau local seulement, une page et trois points d'accès. Il ne connaît que <see cref="IRemoteDeck"/>,
/// donc ni le document, ni le moteur d'actions, ni l'API locale. Défenses contre une page web malveillante ouverte sur le réseau : en-tête <c>Host</c> égal à
/// l'adresse réellement jointe (DNS rebinding), <c>Origin</c> exigée sur les demandes, cookie <c>SameSite=Strict</c>. Voir ADR 0045.
/// </summary>
public sealed class RemoteServer : IDisposable
{
    /// <summary>Port par défaut.</summary>
    public const int DefaultPort = 47800;
    const string CookieName = "__Host-streamdak";
    const int MaxConnections = 48, MaxConnectionsPerAddress = 12;
    static readonly TimeSpan HangUpTimeout = TimeSpan.FromSeconds(1);
    static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
    // Téléphone associé : la connexion reste ouverte entre deux appuis, sinon chacun repaierait l'établissement TLS (plusieurs allers-retours en Wi-Fi)
    static readonly TimeSpan PairedIdleTimeout = TimeSpan.FromMinutes(5);
    static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    readonly RemoteAccess _access;
    readonly IRemoteDeck _deck;
    readonly Func<RemoteIdentity> _identity;
    readonly CancellationTokenSource _stop = new();
    readonly TcpListener _listener;
    readonly ConcurrentDictionary<Watcher, byte> _watchers = new();
    readonly Dictionary<IPAddress, int> _connections = new();
    readonly object _watchGate = new();
    int _disposed;
    volatile Tuple<X509Certificate2, SslStreamCertificateContext>? _tls;

    /// <summary>Contexte TLS du certificat actuel, gardé d'une connexion à l'autre : le reconstruire à chaque fois ralentissait chaque ouverture et empêchait la reprise de session.</summary>
    SslStreamCertificateContext TlsContext()
    {
        var certificate = _identity().Server;
        if (_tls is { } known && ReferenceEquals(known.Item1, certificate)) return known.Item2;
        var context = SslStreamCertificateContext.Create(certificate, null, offline: true);
        _tls = Tuple.Create(certificate, context);
        return context;
    }

    /// <summary>Téléphone qui regarde le deck en ce moment.</summary>
    sealed class Watcher : IDisposable
    {
        public required RemotePhone Phone { get; init; }
        public required CancellationTokenSource Cancellation { get; init; }
        // Une seule vue en attente : un téléphone lent reçoit la plus récente, jamais un retard qui s'accumule
        public Channel<string> Views { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        public void Dispose() => Cancellation.Dispose();
    }

    /// <summary>Serveur sur le port <paramref name="port"/> (0 : port libre, pour les tests) ; <paramref name="identity"/> est relue à chaque connexion.</summary>
    public RemoteServer(RemoteAccess access, IRemoteDeck deck, Func<RemoteIdentity> identity, int port, IPAddress? address = null)
    {
        _access = access;
        _deck = deck;
        _identity = identity;
        _listener = new TcpListener(address ?? IPAddress.Any, port) { ExclusiveAddressUse = true };
    }

    /// <summary>Port écouté.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Identifiants des téléphones connectés en ce moment.</summary>
    public IReadOnlySet<string> Connected => _watchers.Keys.Select(w => w.Phone.Id).ToHashSet();

    /// <summary>Un téléphone s'est connecté ou est parti (levé hors du thread d'interface).</summary>
    public event Action? ConnectionsChanged;

    /// <summary>Commence à écouter. Lève <see cref="SocketException"/> si le port est pris.</summary>
    public void Start()
    {
        _listener.Start();
        _deck.Changed += Publish;
        _access.Revoked += Disconnect;
        _ = Task.Run(AcceptLoopAsync);
        Log.Info($"Télécommande à l'écoute sur le port {Port} (réseau local, chiffré)");
    }

    async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
            catch (SocketException ex)
            {
                if (_stop.IsCancellationRequested) return;
                Log.Warn("Télécommande : connexion perdue avant d'être acceptée : " + ex.Message);
                try { await Task.Delay(250, _stop.Token); } catch (OperationCanceledException) { return; }
                continue;
            }
            // Refusé avant tout échange : une adresse hors du réseau local n'apprend même pas ce qui écoute ici
            var from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            if (from == null || !LocalNetwork.IsLocal(from) || !TryEnter(from)) { client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await ServeAsync(client); }
                finally { client.Dispose(); Leave(from); }
            }, CancellationToken.None);
        }
    }

    bool TryEnter(IPAddress from)
    {
        lock (_connections)
        {
            int own = _connections.GetValueOrDefault(from);
            if (own >= MaxConnectionsPerAddress || _connections.Values.Sum() >= MaxConnections) return false;
            _connections[from] = own + 1;
            return true;
        }
    }

    void Leave(IPAddress from)
    {
        lock (_connections)
        {
            if (_connections[from] <= 1) _connections.Remove(from); else _connections[from]--;
        }
    }

    async Task ServeAsync(TcpClient client)
    {
        try
        {
            client.NoDelay = true;
            await using var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            using (var handshake = Deadline(HandshakeTimeout))
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificateContext = TlsContext(),
                    ClientCertificateRequired = false,
                    ApplicationProtocols = new List<SslApplicationProtocol> { SslApplicationProtocol.Http11 },
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,   // aucun certificat client n'est demandé
                }, handshake.Token);
            }
            var host = client.Client.LocalEndPoint!.ToString()!;   // « 192.168.1.20:47800 »
            var wire = new HttpWire(tls);
            bool paired = false;
            while (!_stop.IsCancellationRequested)
            {
                HttpRequest? request;
                try
                {
                    using var idle = Deadline(paired ? PairedIdleTimeout : IdleTimeout);
                    request = await wire.ReadAsync(idle.Token);
                }
                catch (BadRequestException) { await RespondAsync(wire, 400, close: true); break; }
                if (request == null) return;
                paired = _access.Authenticate(request.Cookie(CookieName)) != null;
                if (!await RouteAsync(wire, request, host)) break;
            }
            await HangUpAsync(tls, client);
        }
        // Client parti, trop lent, ou qui refuse le certificat : rien à signaler, un téléphone en veille coupe à tout moment
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception ex) { Log.Error("Télécommande : requête en échec", ex); }
    }

    /// <summary>
    /// Raccroche proprement : fermer avec des octets reçus mais non lus (corps d'une requête refusée) ferait couper la connexion par Windows avant que la réponse n'arrive.
    /// </summary>
    async Task HangUpAsync(SslStream tls, TcpClient client)
    {
        using var limit = Deadline(HangUpTimeout);
        await tls.ShutdownAsync();
        client.Client.Shutdown(SocketShutdown.Send);
        var rest = new byte[4096];
        while (await client.Client.ReceiveAsync(rest, limit.Token) > 0) { }
    }

    CancellationTokenSource Deadline(TimeSpan delay)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        source.CancelAfter(delay);
        return source;
    }

    async Task RespondAsync(HttpWire wire, int status, string? type = null, byte[]? body = null, string cache = "no-store", string? cookie = null, bool close = false)
    {
        using var limit = Deadline(WriteTimeout);
        await wire.WriteAsync(status, type, body ?? Array.Empty<byte>(), limit.Token, cache, cookie, close);
    }

    static string Cookie(string key) => $"{CookieName}={key}; Path=/; Max-Age=34560000; Secure; HttpOnly; SameSite=Strict";

    /// <summary>Répond à une requête ; false si la connexion doit être fermée.</summary>
    async Task<bool> RouteAsync(HttpWire wire, HttpRequest request, string host)
    {
        // Un nom de domaine étranger pointé vers cette adresse (DNS rebinding) garde son propre nom dans Host : refusé avant tout le reste
        if (request.Header("Host") != host) { await RespondAsync(wire, 421, close: true); return false; }
        return request.Method switch
        {
            "GET" => await GetAsync(wire, request),
            "POST" => await PostAsync(wire, request, host),
            _ => await Done(RespondAsync(wire, 405)),
        };
    }

    static async Task<bool> Done(Task response) { await response; return true; }

    async Task<bool> GetAsync(HttpWire wire, HttpRequest request)
    {
        if (RemotePages.Find(request.Path) is { } page) return await Done(RespondAsync(wire, 200, page.Type, page.Body, "no-cache"));
        if (request.Path == "/police.ttf") return await Done(RespondAsync(wire, 200, "font/ttf", _deck.IconFont, "public, max-age=604800"));
        // Partie publique de l'autorité : l'installer sur le téléphone supprime l'avertissement du navigateur
        if (request.Path is "/certificat" or "/streamdak.crt") return await Done(RespondAsync(wire, 200, "application/x-x509-ca-cert", _identity().AuthorityBytes));

        var key = request.Cookie(CookieName);
        if (_access.Authenticate(key) is not { } phone) return await Done(RespondAsync(wire, request.Path is "/api/etat" or "/api/flux" || request.Path.StartsWith("/image/", StringComparison.Ordinal) ? 401 : 404));
        if (request.Path == "/api/etat") return await Done(RespondAsync(wire, 200, "application/json", System.Text.Encoding.UTF8.GetBytes(await _deck.SnapshotAsync()), cookie: Cookie(key!)));
        if (request.Path == "/api/flux") { await StreamAsync(wire, phone); return false; }
        if (request.Path.StartsWith("/image/", StringComparison.Ordinal) && _deck.Image(request.Path["/image/".Length..]) is { } image)
            return await Done(RespondAsync(wire, 200, "image/png", image, "private, max-age=31536000, immutable"));   // le nom est l'empreinte du contenu
        return await Done(RespondAsync(wire, 404));
    }

    async Task<bool> PostAsync(HttpWire wire, HttpRequest request, string host)
    {
        // Une autre page ouverte sur le téléphone ne peut rien envoyer : son origine diffère, et le JSON l'oblige à demander une permission jamais accordée
        if (request.Header("Origin") != "https://" + host) return await Done(RespondAsync(wire, 403));
        if (request.Header("Content-Type")?.Split(';')[0].Trim() != "application/json") return await Done(RespondAsync(wire, 415));

        if (request.Path == "/api/appairer")
        {
            var key = _access.Pair(CodeOf(request.Body), NameOf(request.Header("User-Agent")));
            return await Done(key == null ? RespondAsync(wire, 403) : RespondAsync(wire, 204, cookie: Cookie(key)));
        }
        if (_access.Authenticate(request.Cookie(CookieName)) == null) return await Done(RespondAsync(wire, 401));
        if (request.Path != "/api/commande") return await Done(RespondAsync(wire, 404));
        if (RemoteCommand.Parse(request.Body) is not { } command) return await Done(RespondAsync(wire, 400));
        return await Done(RespondAsync(wire, await _deck.ExecuteAsync(command) ? 204 : 409));
    }

    static string? CodeOf(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Nom du téléphone d'après son navigateur : une liste fermée, jamais le texte reçu.</summary>
    internal static string NameOf(string? agent)
    {
        bool Has(string word) => agent?.Contains(word, StringComparison.Ordinal) == true;
        return Has("iPhone") ? "iPhone" : Has("iPad") ? "iPad" : Has("Android") ? Has("Mobile") ? Loc.T("Téléphone Android") : Loc.T("Tablette Android") : Loc.T("Navigateur");
    }

    // ---------- vue en direct ----------

    async Task StreamAsync(HttpWire wire, RemotePhone phone)
    {
        using var watcher = new Watcher { Phone = phone, Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token) };
        var cancellation = watcher.Cancellation.Token;
        AddWatcher(watcher);
        try
        {
            // Révoqué entre la vérification de la clé et l'inscription : Disconnect ne l'a pas vu
            if (_access.Phones.All(p => p.Id != phone.Id)) return;
            await LimitedAsync(c => wire.StartEventsAsync(null, c), cancellation);
            watcher.Views.Writer.TryWrite(await _deck.SnapshotAsync());
            while (true)
            {
                string? view;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    wait.CancelAfter(Heartbeat);
                    try { view = await watcher.Views.Reader.ReadAsync(wait.Token); }
                    catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { view = null; }   // rien de neuf : signe de vie
                }
                await LimitedAsync(c => wire.WriteEventAsync(view, c), cancellation);
            }
        }
        finally { RemoveWatcher(watcher); }
    }

    static async Task LimitedAsync(Func<CancellationToken, Task> write, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(WriteTimeout);
        await write(limit.Token);
    }

    void AddWatcher(Watcher watcher)
    {
        lock (_watchGate)
        {
            _watchers[watcher] = 0;
            if (_watchers.Count == 1) _deck.SetWatched(true);
        }
        ConnectionsChanged?.Invoke();
    }

    void RemoveWatcher(Watcher watcher)
    {
        lock (_watchGate)
        {
            _watchers.TryRemove(watcher, out _);
            if (_watchers.IsEmpty) _deck.SetWatched(false);
        }
        ConnectionsChanged?.Invoke();
    }

    void Publish(string view)
    {
        foreach (var watcher in _watchers.Keys) watcher.Views.Writer.TryWrite(view);
    }

    void Disconnect(string phoneId)
    {
        foreach (var watcher in _watchers.Keys.Where(w => w.Phone.Id == phoneId))
        {
            try { watcher.Cancellation.Cancel(); }
            catch (ObjectDisposedException) { /* il vient de partir de lui-même */ }
        }
    }

    /// <summary>Arrête l'écoute et coupe les téléphones connectés.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _deck.Changed -= Publish;
        _access.Revoked -= Disconnect;
        _stop.Cancel();
        _listener.Dispose();
        // _stop n'est pas libéré : des connexions en cours de fermeture lisent encore son jeton
    }
}
