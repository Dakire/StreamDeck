using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Integrations.WindowsSystem;

/// <summary>Média en cours de lecture (session SMTC de Windows).</summary>
public sealed record MediaInfo(string Title, string Artist, string App, bool Playing);

/// <summary>Source des mesures et des commandes média ; remplacée par un faux dans les tests.</summary>
public interface ISystemProbe : IDisposable
{
    /// <summary>Charge du processeur en pourcentage (0 à 100) depuis le relevé précédent.</summary>
    double CpuPercent();
    /// <summary>Mémoire vive utilisée en pourcentage (0 à 100).</summary>
    double MemoryPercent();
    /// <summary>Mémoire vive physique : octets utilisés et octets au total (0, 0 si la mesure est indisponible).</summary>
    (long UsedBytes, long TotalBytes) Memory();
    /// <summary>Média en cours, ou null si aucune application média n'est active.</summary>
    Task<MediaInfo?> GetMediaAsync();
    /// <summary>Envoie une commande à la session média : « playpause », « next » ou « previous ». Retourne false si aucune session.</summary>
    Task<bool> SendMediaAsync(string command);
}

/// <summary>
/// Windows lui-même : charge du processeur (<c>{sys.cpu}</c>), mémoire (<c>{sys.ram}</c> en %, <c>{sys.ram.used}</c> et <c>{sys.ram.total}</c> en Go,
/// lus aussi par les widgets Processeur et Mémoire du deck) et média en cours de lecture
/// (<c>{sys.media.title}</c>, <c>{sys.media.artist}</c>, <c>{sys.media.playing}</c>), quelle que soit l'application (Spotify, navigateur,
/// lecteur vidéo…) grâce aux contrôles de transport multimédia de Windows. Aucun compte ni réglage : l'intégration s'active d'un clic.
/// </summary>
public sealed class WindowsSystemIntegration : IntegrationBase, IBackgroundAware, IDisposable
{
    /// <summary>Identifiant et type d'action.</summary>
    public const string IntegrationId = "sys";
    /// <summary>Intervalle entre deux relevés.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    /// <summary>Intervalle entre deux relevés quand le deck est masqué : personne ne voit les valeurs, seules les actions média en ont besoin (elles relèvent elles-mêmes).</summary>
    public static readonly TimeSpan BackgroundInterval = TimeSpan.FromSeconds(30);

    volatile bool _background;
    volatile bool _mediaFailing;
    CancellationTokenSource? _sleep;

    readonly Func<ISystemProbe> _createProbe;
    ISystemProbe? _probe;
    CancellationTokenSource? _loop;

    /// <summary>Intégration branchée sur Windows.</summary>
    public WindowsSystemIntegration() : this(() => new WindowsProbe()) { }

    /// <summary>Intégration avec une source de mesures donnée (tests).</summary>
    public WindowsSystemIntegration(Func<ISystemProbe> createProbe) { _createProbe = createProbe; }

    /// <inheritdoc/>
    public override string Id => IntegrationId;
    /// <inheritdoc/>
    public override string Name => Loc.T("Système Windows");
    /// <inheritdoc/>
    public override string Category => Loc.T("Système Windows");
    /// <inheritdoc/>
    public override string Icon => "Desktop24";
    /// <inheritdoc/>
    public override string Help => Loc.T("Aucun réglage. Affiche la charge du processeur et de la mémoire, et le média en cours (Spotify, navigateur…) dans les titres des touches : {sys.cpu}, {sys.ram}, {sys.media.title}.");
    /// <inheritdoc/>
    public override IReadOnlyList<SettingField> Fields { get; } = Array.Empty<SettingField>();

    /// <inheritdoc/>
    public override IReadOnlyList<IntegrationCommand> Commands { get; } = new[]
    {
        new IntegrationCommand("playpause", Loc.T("Lecture / pause"), Loc.T("Lecture ou pause du média en cours, quelle que soit l'application."), null, false, "sys.media.playing", "Play24", "#047857"),
        new IntegrationCommand("next", Loc.T("Piste suivante"), Loc.T("Passe au média suivant de l'application en cours."), null, false, null, "Next24", "#047857"),
        new IntegrationCommand("previous", Loc.T("Piste précédente"), Loc.T("Revient au média précédent de l'application en cours."), null, false, null, "Previous24", "#047857"),
    };

    /// <inheritdoc/>
    protected override async Task ConnectCoreAsync(IntegrationSettings settings, CancellationToken cancellation)
    {
        _probe = _createProbe();
        await SampleAsync(_probe);   // le premier relevé du processeur vaut 0 : il amorce le compteur
        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellation);
        await SampleAsync(_probe);
        _loop = new CancellationTokenSource();
        var token = _loop.Token;
        var probe = _probe;
        _ = Task.Run(() => LoopAsync(probe, token), CancellationToken.None);
    }

    /// <inheritdoc/>
    public void SetBackground(bool background)
    {
        _background = background;
        if (background) return;
        // Retour du deck : le relevé en attente est réveillé tout de suite, la valeur affichée n'a pas 30 s de retard
        try { Interlocked.Exchange(ref _sleep, null)?.Cancel(); }
        catch (ObjectDisposedException) { /* la pause venait de se terminer */ }
    }

    async Task LoopAsync(ISystemProbe probe, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await PauseAsync(stop);
                try { await SampleAsync(probe); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Système Windows : relevé en erreur : {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { /* arrêt demandé */ }
    }

    async Task PauseAsync(CancellationToken stop)
    {
        using var sleep = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _sleep = sleep;
        try { await Task.Delay(_background ? BackgroundInterval : PollInterval, sleep.Token); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* réveillé par le retour du deck */ }
        finally { Interlocked.CompareExchange(ref _sleep, null, sleep); }
    }

    async Task SampleAsync(ISystemProbe probe)
    {
        var values = new List<KeyValuePair<string, string>>
        {
            KeyValuePair.Create("cpu", Round(probe.CpuPercent())),
            KeyValuePair.Create("ram", Round(probe.MemoryPercent())),
        };
        var (used, total) = probe.Memory();
        values.Add(KeyValuePair.Create("ram.used", Gigabytes(used)));
        values.Add(KeyValuePair.Create("ram.total", Gigabytes(total)));
        MediaInfo? media = null;
        try { media = await probe.GetMediaAsync(); _mediaFailing = false; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!_mediaFailing) Log.Warn($"Système Windows : média illisible : {ex.Message}");   // une ligne par panne, pas une par seconde
            _mediaFailing = true;
        }
        values.Add(KeyValuePair.Create("media.title", media?.Title ?? ""));
        values.Add(KeyValuePair.Create("media.artist", media?.Artist ?? ""));
        values.Add(KeyValuePair.Create("media.app", media?.App ?? ""));
        values.Add(KeyValuePair.Create("media.playing", media?.Playing == true ? "true" : "false"));
        SetValues(values);
    }

    /// <summary>Go avec une décimale et un point (« 12.4 »), quelle que soit la langue : les widgets la reformatent à l'affichage.</summary>
    static string Gigabytes(long bytes) => (Math.Max(0, bytes) / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture);

    static string Round(double percent) => Math.Clamp((int)Math.Round(percent), 0, 100).ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    protected override Task DisconnectCoreAsync()
    {
        _loop?.Cancel();
        _loop?.Dispose();
        _loop = null;
        _probe?.Dispose();
        _probe = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public override async Task<string?> ExecuteAsync(string command, string? argument, CancellationToken cancellation)
    {
        var probe = _probe ?? throw new InvalidOperationException(Loc.T("Le système Windows n'est pas connecté"));
        if (command is not ("playpause" or "next" or "previous")) throw new ArgumentException(Loc.F($"Commande système inconnue : « {command} »"));
        bool sent;
        try { sent = await probe.SendMediaAsync(command); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Système Windows : commande média en échec : {ex.Message}");
            throw new InvalidOperationException(Loc.T("Windows ne répond pas pour le média en cours : relance l'application qui le lit, puis réessaie"), ex);
        }
        if (!sent) throw new InvalidOperationException(Loc.T("Aucune application ne lit de média pour l'instant : lance la lecture, puis réessaie"));
        await SampleAsync(probe);
        return command switch { "playpause" => Loc.T("Lecture / pause"), "next" => Loc.T("Piste suivante"), _ => Loc.T("Piste précédente") };
    }

    /// <summary>Arrête les relevés.</summary>
    public void Dispose()
    {
        DisconnectCoreAsync().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }
}
