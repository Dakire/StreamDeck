using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows.Threading;
using StreamDak.Integrations;
using StreamDak.Remote;

namespace StreamDak;

/// <summary>
/// Allume et éteint la télécommande d'après la configuration, et suit les changements de réseau. À utiliser depuis le thread d'interface.
/// Rien n'écoute avant <see cref="Start"/> : construire le conteneur (tests, seconde instance) n'ouvre aucun port.
/// </summary>
public sealed class RemoteService : IDisposable
{
    readonly DeckDocument _doc;
    readonly ISecretStore _store;
    readonly RemoteDeck _deck;
    readonly Func<IReadOnlyList<IPAddress>> _addresses;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    RemoteServer? _server;
    volatile RemoteIdentity? _identity;
    (bool Enabled, int Port) _applied;
    bool _started;

    /// <summary>Télécommande du document partagé.</summary>
    public RemoteService(DeckDocument doc, ISecretStore store, RemoteDeck deck, RemoteAccess access) : this(doc, store, deck, access, LocalNetwork.Addresses) { }

    internal RemoteService(DeckDocument doc, ISecretStore store, RemoteDeck deck, RemoteAccess access, Func<IReadOnlyList<IPAddress>> addresses)
    {
        _doc = doc;
        _store = store;
        _deck = deck;
        Access = access;
        _addresses = addresses;
        Access.Paired += OnPaired;
    }

    /// <summary>Appairage et téléphones.</summary>
    public RemoteAccess Access { get; }

    /// <summary>true si la télécommande écoute.</summary>
    public bool IsRunning => _server != null;

    /// <summary>Raison pour laquelle elle n'a pas pu démarrer, ou null.</summary>
    public string? Error { get; private set; }

    /// <summary>Adresses à ouvrir sur le téléphone, la plus probable d'abord ; vide si la télécommande est éteinte ou sans réseau.</summary>
    public IReadOnlyList<string> Urls { get; private set; } = Array.Empty<string>();

    /// <summary>Empreinte de l'autorité de certification, ou null si la télécommande est éteinte.</summary>
    public string? Fingerprint => _identity?.Fingerprint;

    /// <summary>true si ce téléphone est connecté en ce moment.</summary>
    public bool IsConnected(string phoneId) => _server?.Connected.Contains(phoneId) == true;

    /// <summary>L'état, les adresses ou les connexions ont changé (sur le thread d'interface).</summary>
    public event Action? Changed;

    /// <summary>Applique la configuration, puis la suit.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _doc.Changed += OnDocumentChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        Apply();
    }

    void OnDocumentChanged(DocumentChange change)
    {
        if (!change.InPlace && _applied != Wanted()) Apply();
    }

    (bool, int) Wanted() => (_doc.Config.RemoteEnabled, _doc.Config.RemotePort == 0 ? RemoteServer.DefaultPort : _doc.Config.RemotePort);

    void Apply()
    {
        Stop();
        _applied = Wanted();
        Error = null;
        if (_applied.Enabled)
        {
            try
            {
                RefreshIdentity();
                var server = new RemoteServer(Access, _deck, () => _identity ?? throw new ObjectDisposedException(nameof(RemoteService)), _applied.Port);
                try { server.Start(); }
                catch { server.Dispose(); throw; }
                server.ConnectionsChanged += RaiseChanged;
                _server = server;
            }
            catch (Exception ex) when (ex is SocketException or CryptographicException or IOException or UnauthorizedAccessException)
            {
                Urls = Array.Empty<string>();
                Error = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied }
                    ? Loc.F($"Le port {_applied.Port} est déjà pris par un autre programme : choisis-en un autre.")
                    : Loc.T("La télécommande n'a pas pu démarrer : ") + ex.Message;
                Log.Error("Télécommande non démarrée", ex);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Certificat et adresses du réseau actuel. L'ancien certificat n'est pas libéré tout de suite : une connexion en cours d'ouverture peut encore le lire.</summary>
    void RefreshIdentity()
    {
        var addresses = _addresses();
        _identity = RemoteIdentity.LoadOrCreate(_store, addresses, DateTimeOffset.UtcNow);
        var urls = new List<string>();
        foreach (var address in addresses) urls.Add($"https://{address}:{_applied.Port}/");
        Urls = urls;
    }

    // Une carte réseau qui se connecte lève l'événement plusieurs fois, hors du thread d'interface
    void OnNetworkChanged(object? sender, EventArgs e) => _ui.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_server == null) return;
        try { RefreshIdentity(); }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { Log.Error("Télécommande : certificat du nouveau réseau", ex); }
        Changed?.Invoke();
    });

    void OnPaired(RemotePhone phone) => _ui.BeginInvoke(() =>
    {
        Notifier.Success(Loc.F($"« {phone.Name} » peut maintenant piloter le deck"));
        Changed?.Invoke();
    });

    void RaiseChanged() => _ui.BeginInvoke(() => Changed?.Invoke());

    void Stop()
    {
        if (_server is { } server)
        {
            server.ConnectionsChanged -= RaiseChanged;
            server.Dispose();
            _server = null;
            Log.Info("Télécommande arrêtée");
        }
        Access.CancelPairing();
        Urls = Array.Empty<string>();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _doc.Changed -= OnDocumentChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        Access.Paired -= OnPaired;
        Stop();
        _identity?.Dispose();
        _identity = null;
    }
}
