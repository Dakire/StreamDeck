using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.Actions;
using Xunit;

namespace StreamDak.Tests;

[CollectionDefinition("ui", DisableParallelization = true)]
public class UiCollection : ICollectionFixture<WpfHost> { }

/// <summary>Collecte les erreurs de liaison de données WPF : une propriété mal nommée dans un XAML n'échoue pas, elle s'affiche vide.</summary>
public sealed class BindingErrors : TraceListener
{
    public List<string> Messages { get; } = new();
    public override void Write(string? message) { }
    public override void WriteLine(string? message)
    {
        if (message != null && (message.Contains("BindingExpression") || message.Contains("Cannot find") || message.Contains("not found")))
            lock (Messages) Messages.Add(message);
    }
}

/// <summary>
/// Une application WPF réelle sur un thread STA dédié, sans aucune fenêtre affichée : les fenêtres sont construites,
/// mises en page et rendues hors écran (RenderTargetBitmap). Rien ne touche au bureau de l'utilisateur ni à sa configuration.
/// </summary>
public sealed class WpfHost : IDisposable
{
    readonly Thread _thread;
    readonly string _dir;
    ServiceProvider? _app;
    public Dispatcher Dispatcher { get; private set; } = null!;
    /// <summary>Conteneur de services de l'application, construit comme en production mais en simulation.</summary>
    public IServiceProvider Services => _app!;
    public DeckDocument Document => Services.GetRequiredService<DeckDocument>();
    public ActionEngine Engine => Services.GetRequiredService<ActionEngine>();
    public ConfigPersistence Persistence => Services.GetRequiredService<ConfigPersistence>();
    public BindingErrors Bindings { get; } = new();
    public string ShotDir { get; }

    public WpfHost()
    {
        _dir = Path.Combine(Path.GetTempPath(), "streamdak-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ShotDir = Environment.GetEnvironmentVariable("STREAMDAK_SHOTS") is { Length: > 0 } s ? s : Path.Combine(_dir, "shots");
        Directory.CreateDirectory(ShotDir);
        ConfigStore.UseDirectory(_dir);
        // Pas un premier lancement : sinon, sur un poste à plusieurs écrans, chaque deck s'ouvrirait sur le menu « Sur quel écran afficher le deck ? »
        ConfigStore.Save(ConfigStore.DefaultConfig());

        var ready = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() =>
        {
            try
            {
                // Headless : le démarrage normal (vraie fenêtre du deck, plateforme Windows) ne s'exécute pas
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown, Headless = true };
                app.InitializeComponent();
                System.Diagnostics.PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(Bindings);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
                _app = AppHost.Build(new AppOptions(Simulate: true));   // aucun raccourci envoyé, aucun programme lancé pendant les tests
                Dispatcher = Dispatcher.CurrentDispatcher;
            }
            catch (Exception ex) { failure = ex; }
            ready.Set();
            if (failure == null) Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF test host" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        if (failure != null) throw new InvalidOperationException("Démarrage WPF impossible : " + failure, failure);
    }

    public T Run<T>(Func<T> f) => Dispatcher.Invoke(f);
    public void Run(Action a) => Dispatcher.Invoke(a);

    /// <summary>Laisse WPF traiter la mise en page, les liaisons et les tâches d'arrière-plan.</summary>
    public void Settle() => Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Repart d'une configuration propre pour chaque scénario.</summary>
    public void Reset(DeckConfig? cfg = null)
    {
        Run(() =>
        {
            // Les decks des scénarios précédents restent abonnés au document partagé et gardent leurs minuteries : libérés ici, ils ne se reconstruisent
            // plus à chaque modification des scénarios suivants (la suite ralentissait et les mesures de durée n'avaient plus de sens)
            foreach (var created in _created) created.Dispose();
            _created.Clear();
            // État partagé du gestionnaire d'intégrations : un scénario « deck masqué » ne doit pas laisser les suivants en arrière-plan
            Services.GetRequiredService<StreamDak.Integrations.IntegrationManager>().SetBackground(false);
            // Une version annoncée, ignorée ou repoussée par un scénario ne suit pas dans le suivant (l'ordre des classes change d'une exécution à l'autre)
            var updates = Services.GetRequiredService<UpdateService>();
            (updates.Release, updates.Ignored, updates.Dismissed) = (null, false, false);
            // Le presse-papiers survit à un rechargement (voulu en production) : on le vide pour que les scénarios restent indépendants
            typeof(DeckDocument).GetProperty(nameof(DeckDocument.Clipboard))!.SetValue(Document, null);
            Document.Reset(cfg ?? ConfigStore.DefaultConfig());
            Document.UpdateSettings(c => c.Theme = "dark");
        });
        Settle();
        lock (Bindings.Messages) Bindings.Messages.Clear();
    }

    public void SetTheme(string theme) { Run(() => Document.UpdateSettings(c => c.Theme = theme)); Settle(); }

    /// <summary>Construit un objet par le conteneur (fenêtre, ViewModel), les arguments donnés complétant les services.</summary>
    public T Create<T>(params object[] args) where T : class
    {
        var created = ActivatorUtilities.CreateInstance<T>(Services, args);
        if (created is ViewModels.MainViewModel deck) _created.Add(deck);   // libéré au prochain Reset
        return created;
    }

    readonly List<IDisposable> _created = new();

    /// <summary>Met en page une fenêtre sans l'afficher et la rend en PNG ; retourne le chemin de l'image.</summary>
    public string Render(Window window, string name, double width, double height)
    {
        return Run(() =>
        {
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            // WPF-UI ne colore ces boutons qu'à l'événement Loaded, jamais levé hors écran : ils resteraient noirs sur les rendus sombres
            foreach (var b in Descendants<Wpf.Ui.Controls.TitleBarButton>(root)) b.RenderButtonsForeground = b.ButtonsForeground;
            root.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var path = Path.Combine(ShotDir, name + ".png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
            return path;
        });
    }

    /// <summary>
    /// Bord gauche hors écran propre à ce processus, pour les tests qui demandent à Windows quelle fenêtre est sous un point : à −30000, celle d'une autre
    /// suite de tests lancée au même moment sur la machine peut recouvrir la nôtre. Moins loin que −30000 : avec un écran agrandi, Windows ramène tout à −32768 pixels.
    /// </summary>
    public static double OwnOffScreenLeft { get; } = -20000 + 1200 * (Environment.ProcessId / 4 % 10);

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }

    /// <summary>À qui est une fenêtre et où elle est : pour comprendre un échec de « quelle fenêtre est sous ce point ».</summary>
    public static string DescribeWindow(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint process);
        GetWindowRect(window, out var b);
        return $"fenêtre {window} du processus {process} (test : {Environment.ProcessId}), {b.Left},{b.Top} à {b.Right},{b.Bottom}";
    }

    public void Dispose()
    {
        try { Dispatcher.Invoke(() => { _app?.Dispose(); Dispatcher.InvokeShutdown(); }); } catch { }
        try { Directory.Delete(_dir, true); } catch { }
    }

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }
}
