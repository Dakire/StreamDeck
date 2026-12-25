using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using StreamDak.Remote;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>
/// Deck vu par la télécommande : ramène chaque demande sur le thread d'interface. Tant qu'un téléphone regarde, la vue est relue plusieurs fois par seconde et envoyée
/// seulement si elle a changé : une seule règle, qui ne peut oublier aucune des nombreuses sources de changement (tuiles, badges, thème, minuteurs, dossiers).
/// </summary>
public sealed class RemoteDeck : IRemoteDeck
{
    static readonly TimeSpan Period = TimeSpan.FromMilliseconds(150);
    // Juste après un appui, le téléphone attend le résultat (en cours, réussi, voyant) : la vue est relue plus souvent pendant un court moment
    static readonly TimeSpan BusyPeriod = TimeSpan.FromMilliseconds(40);
    const long BusyMilliseconds = 1500;
    long _busyUntil;
    readonly Func<MainViewModel?> _deck;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _timer;
    readonly Lazy<byte[]> _font = new(LoadFont);
    string _last = "";

    /// <summary>Deck de la fenêtre principale.</summary>
    public RemoteDeck() : this(() => (Application.Current?.MainWindow as MainWindow)?.Deck) { }

    internal RemoteDeck(Func<MainViewModel?> deck)
    {
        _deck = deck;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = Period };
        _timer.Tick += (_, _) =>
        {
            PublishIfChanged();
            if (_timer.Interval != Period && Environment.TickCount64 >= _busyUntil) _timer.Interval = Period;
        };
    }

    /// <inheritdoc/>
    public event Action<string>? Changed;

    /// <inheritdoc/>
    public byte[] IconFont => _font.Value;

    string Current() => (_deck()?.RemoteSnapshot() ?? new RemoteView { Blocked = Loc.T("Le deck n'est pas encore prêt.") }).ToJson();

    void PublishIfChanged()
    {
        var view = Current();
        if (view == _last) return;
        _last = view;
        Changed?.Invoke(view);
    }

    /// <inheritdoc/>
    public Task<string> SnapshotAsync() => _ui.InvokeAsync(Current).Task;

    /// <inheritdoc/>
    public Task<bool> ExecuteAsync(RemoteCommand command) => _ui.InvokeAsync(() =>
    {
        if (_deck()?.RemoteExecute(command) != true) return false;
        _busyUntil = Environment.TickCount64 + BusyMilliseconds;
        _timer.Interval = BusyPeriod;
        PublishIfChanged();   // sans attendre la prochaine relecture : le téléphone répond au doigt
        return true;
    }).Task;

    /// <inheritdoc/>
    public void SetWatched(bool watched) => _ui.BeginInvoke(() =>
    {
        _last = "";
        _timer.IsEnabled = watched;
        _deck()?.SetWatched(watched);
    });

    /// <inheritdoc/>
    public byte[]? Image(string name)
    {
        // Seulement un nom d'image de StreamDak (empreinte + .png), jamais un chemin
        if (!IconStore.IsValidName(name) || IconStore.Resolve(name) is not { } path) return null;
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Télécommande : image illisible : " + ex.Message); return null; }
    }

    static byte[] LoadFont()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Wpf.Ui;component/Resources/Fonts/FluentSystemIcons-Regular.ttf"));
        using var stream = resource.Stream;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
