using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Première ouverture des paramètres (TODO 5.1), dans un processus neuf : construction de la fenêtre, puis première mise en page et premier rendu. Désactivée
/// par défaut ; définir <c>STREAMDAK_BENCH</c> (dossier) et ne lancer que cette classe, plusieurs fois : une ligne par lancement dans <c>parametres.csv</c>.
/// </summary>
[Collection("ui")]
public class SettingsOpeningBenchmark
{
    readonly WpfHost _host;
    public SettingsOpeningBenchmark(WpfHost host) => _host = host;

    (double Build, double Render) Open()
    {
        var clock = Stopwatch.StartNew();
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        double total = 0, build = clock.Elapsed.TotalMilliseconds;
        try
        {
            _host.Run(() =>
            {
                // Fenêtre Win32 jamais affichée : le contenu y est chargé (Loaded, modèles, liaisons) comme dans la vraie fenêtre
                var root = (FrameworkElement)win.Content;
                win.Content = null;
                ((System.Windows.Controls.Grid)root).Children.RemoveAt(0);   // la barre de titre de WPF-UI exige une vraie fenêtre
                root.Resources = win.Resources;
                root.DataContext = win.DataContext;
                using var source = new HwndSource(new HwndSourceParameters("StreamDak.Bench") { WindowStyle = 0, Width = 1000, Height = 860 }) { RootVisual = root };
                root.UpdateLayout();
                _host.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
                new RenderTargetBitmap(1000, 860, 96, 96, PixelFormats.Pbgra32).Render(root);
                total = clock.Elapsed.TotalMilliseconds;
            });
            return (build, total - build);
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void FirstAndNextOpenings()
    {
        var dir = Environment.GetEnvironmentVariable("STREAMDAK_BENCH");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        // Le deck est déjà à l'écran quand on ouvre les paramètres : ce qu'ils partagent (styles, touches) est déjà chargé
        var deck = _host.Run(() => new MainWindow(_host.Services));
        _host.Render(deck, "deck", 1600, 900);
        _host.Run(deck.Close);
        var first = Open();
        Open();
        var next = Open();
        File.AppendAllText(Path.Combine(dir, "parametres.csv"),
            FormattableString.Invariant($"{first.Build:0};{first.Render:0};{first.Build + first.Render:0};{next.Build + next.Render:0}{Environment.NewLine}"));
    }
}
