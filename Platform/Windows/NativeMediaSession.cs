using System;
using System.Threading.Tasks;

namespace StreamDak.Platform.Windows;

/// <summary>Média relevé dans la session courante de Windows ; <paramref name="AppId"/> est l'identifiant brut de l'application (« Spotify.exe »).</summary>
internal sealed record NativeMedia(string Title, string Artist, string AppId, bool Playing);

/// <summary>Commandes comprises par une session média.</summary>
internal enum NativeMediaCommand { PlayPause, Next, Previous }

/// <summary>
/// Média en cours (GlobalSystemMediaTransportControlsSessionManager) par appel direct des interfaces WinRT, sans la projection .NET
/// (Microsoft.Windows.SDK.NET.dll : 55 Mo pour ces dix méthodes, ADR 0053). Les numéros de méthode viennent de windows.media.control.h (SDK Windows) ;
/// une interface WinRT publiée ne change jamais. Les objets sont tenus par <see cref="WinRtObject"/>.
/// </summary>
internal sealed class NativeMediaSession : IDisposable
{
    const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    // Rang dans la table des méthodes : 0 à 2 IUnknown, 3 à 5 IInspectable, puis l'interface
    const int StaticsRequestAsync = 6;
    const int ManagerGetCurrentSession = 6;
    const int SessionGetAppId = 6, SessionGetPropertiesAsync = 7, SessionGetPlaybackInfo = 9, SessionSkipNextAsync = 16, SessionSkipPreviousAsync = 17, SessionTogglePlayPauseAsync = 20;
    const int PropertiesGetTitle = 6, PropertiesGetArtist = 9;
    const int PlaybackGetStatus = 7, PlaybackPlaying = 4;
    const int OperationGetResults = 8;
    const int InfoGetStatus = 7, InfoGetErrorCode = 8, InfoCancel = 9;
    const int AsyncStarted = 0, AsyncCompleted = 1, AsyncCanceled = 2;

    /// <summary>Temps laissé à Windows pour répondre : une application qui publie un média peut être figée.</summary>
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    WinRtObject? _manager;
    bool _disposed;
    readonly object _gate = new();

    /// <summary>Média de la session courante, ou null si aucune application n'en publie.</summary>
    public Task<NativeMedia?> ReadAsync() => RunAsync<NativeMedia?>(async session =>
    {
        if (session == null) return null;
        using var operation = session.Object(SessionGetPropertiesAsync);
        await CompleteAsync(operation);
        using var properties = operation.Object(OperationGetResults);
        using var playback = session.Object(SessionGetPlaybackInfo);
        return new NativeMedia(properties.Text(PropertiesGetTitle), properties.Text(PropertiesGetArtist), session.Text(SessionGetAppId), playback.Int(PlaybackGetStatus) == PlaybackPlaying);
    });

    /// <summary>Envoie une commande à la session courante ; false s'il n'y en a pas ou si l'application la refuse.</summary>
    public Task<bool> SendAsync(NativeMediaCommand command) => RunAsync(async session =>
    {
        if (session == null) return false;
        using var operation = session.Object(command switch
        {
            NativeMediaCommand.Next => SessionSkipNextAsync,
            NativeMediaCommand.Previous => SessionSkipPreviousAsync,
            _ => SessionTogglePlayPauseAsync,
        });
        await CompleteAsync(operation);
        return operation.Bool(OperationGetResults);
    });

    /// <summary>
    /// Exécute sur le pool de threads (appartement COM multithread, jamais celui de l'interface). Après une erreur, le gestionnaire est oublié :
    /// le service de Windows a pu redémarrer, l'appel suivant en redemande un.
    /// </summary>
    Task<T> RunAsync<T>(Func<WinRtObject?, Task<T>> use) => Task.Run(async () =>
    {
        var manager = await ManagerAsync();
        try
        {
            using var session = manager.OptionalObject(ManagerGetCurrentSession);
            return await use(session);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            Forget(manager);
            throw;
        }
    });

    async Task<WinRtObject> ManagerAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_manager != null) return _manager;
        }
        using var factory = WinRtObject.Factory(ManagerClass, ManagerStatics);
        using var operation = factory.Object(StaticsRequestAsync);
        await CompleteAsync(operation);
        var manager = operation.Object(OperationGetResults);
        lock (_gate)
        {
            if (_disposed) { manager.Dispose(); throw new ObjectDisposedException(nameof(NativeMediaSession)); }
            if (_manager == null) return _manager = manager;
            manager.Dispose();   // demandé deux fois en même temps : le premier arrivé sert à tous
            return _manager;
        }
    }

    void Forget(WinRtObject manager)
    {
        lock (_gate) if (_manager == manager) _manager = null;
        manager.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _manager?.Dispose();
            _manager = null;
        }
    }

    // ---------------------------------------------------------------- opération asynchrone

    /// <summary>
    /// Attend la fin d'une IAsyncOperation en relisant son état : quelques millisecondes en pratique, et aucun objet .NET à exposer à COM.
    /// </summary>
    static async Task CompleteAsync(WinRtObject operation)
    {
        using var info = operation.Query(AsyncInfo);
        long started = Environment.TickCount64;
        int status;
        while ((status = info.Int(InfoGetStatus)) == AsyncStarted)
        {
            if (Environment.TickCount64 - started > Timeout.TotalMilliseconds)
            {
                info.TryCall(InfoCancel);
                throw new TimeoutException("La session média de Windows ne répond pas");
            }
            await Task.Delay(1);
        }
        if (status == AsyncCompleted) return;
        throw new InvalidOperationException(status == AsyncCanceled ? "Demande annulée par Windows" : $"La session média de Windows a échoué (0x{info.Int(InfoGetErrorCode):X8})");
    }
}
