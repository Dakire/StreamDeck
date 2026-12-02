using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamDak.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace StreamDak.Tests;

/// <summary>
/// Mesures de performance du deck hors écran (création de la fenêtre, rendu d'une grille de 32 touches, mémoire, CPU au repos).
/// Désactivées par défaut : définir <c>STREAMDAK_BENCH</c> (dossier) pour les lancer ; les résultats y sont ajoutés
/// dans <c>bench.md</c>. Le rendu logiciel (RenderTargetBitmap) amplifie le coût des effets, ce qui suffit à comparer avant / après.
/// </summary>
[Collection("ui")]
public class BenchmarkTests
{
    readonly WpfHost _host;
    readonly ITestOutputHelper _out;
    public BenchmarkTests(WpfHost host, ITestOutputHelper output) { _host = host; _out = output; }

    static DeckConfig Grid32()
    {
        var cfg = ConfigStore.DefaultConfig();
        var profile = cfg.Profiles[0];
        profile.Columns = 8; profile.Rows = 4;
        var page = profile.Pages[0];
        page.Buttons.Clear();
        string[] icons = { "Play24", "Mic24", "Copy24", "Globe24", "Folder24", "Keyboard24", "Timer24", "Star24" };
        for (int i = 0; i < 32; i++)
            page.Buttons.Add(new DeckButton
            {
                Label = "Touche " + (i + 1), Icon = icons[i % icons.Length], Color = i % 2 == 0 ? "#7C3AED" : "#1E7F5F",
                Actions = { new DeckAction { Type = "delay", Value = "1" } },
            });
        return cfg;
    }

    [Fact]
    public void DeckRenderingBenchmark()
    {
        var dir = Environment.GetEnvironmentVariable("STREAMDAK_BENCH");
        if (string.IsNullOrEmpty(dir)) { _out.WriteLine("STREAMDAK_BENCH non défini : mesure ignorée"); return; }
        Directory.CreateDirectory(dir);

        var lines = new System.Collections.Generic.List<string> { $"## Mesure du {DateTime.Now:yyyy-MM-dd HH:mm}", "" };
        // Premier passage de chauffe non compté : JIT et recompilation en arrière-plan fausseraient la première variante
        foreach (var (reduce, warmup) in new[] { (false, true), (false, false), (true, false) })
        {
            var cfg = Grid32();
            cfg.ReduceMotion = reduce;
            _host.Reset(cfg);
            _host.Run(() => _host.Document.UpdateSettings(c => c.ReduceMotion = reduce));
            _host.Settle();

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memBefore = GC.GetTotalMemory(true);
            var sw = Stopwatch.StartNew();
            var win = _host.Run(() => new MainWindow(_host.Services));
            _host.Render(win, "bench-first", 1920, 1080);
            double firstMs = sw.Elapsed.TotalMilliseconds;
            try
            {
                int tiles = _host.Run(() => ((MainViewModel)win.DataContext).Tiles.OfType<DeckTileViewModel>().Count());
                Assert.Equal(32, tiles);

                // Rendu répété : médiane de 15 rendus complets de la fenêtre en 1920×1080
                var times = Enumerable.Range(0, 15).Select(_ => _host.Run(() =>
                {
                    var root = (FrameworkElement)win.Content;
                    var t = Stopwatch.StartNew();
                    var rtb = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(root);
                    return t.Elapsed.TotalMilliseconds;
                })).OrderBy(x => x).ToArray();
                double median = times[times.Length / 2];

                // Reconstruction de la grille (changement de document) : médiane de 15
                var rebuilds = Enumerable.Range(0, 15).Select(i => _host.Run(() =>
                {
                    var t = Stopwatch.StartNew();
                    _host.Document.UpdateSettings(c => c.Spacing = 14 + (i % 2));
                    ((FrameworkElement)win.Content).UpdateLayout();
                    return t.Elapsed.TotalMilliseconds;
                })).OrderBy(x => x).ToArray();

                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long memAfter = GC.GetTotalMemory(true);

                // CPU au repos : 5 s sans interaction, fenêtre ouverte (minuteurs du deck)
                var proc = Process.GetCurrentProcess();
                var cpu0 = proc.TotalProcessorTime;
                Thread.Sleep(5000);
                proc.Refresh();
                double cpuMs = (proc.TotalProcessorTime - cpu0).TotalMilliseconds;

                if (warmup) continue;
                var variant = reduce ? "sans animations (style statique, sans ombre de touche)" : "style animé (par défaut)";
                lines.Add($"### Deck 32 touches, {variant}");
                lines.Add("");
                lines.Add("| Mesure | Valeur |");
                lines.Add("|---|---|");
                lines.Add($"| Création + premier rendu | {firstMs:0} ms |");
                lines.Add($"| Rendu complet 1920×1080 (médiane de 15) | {median:0.0} ms |");
                lines.Add($"| Reconstruction de la grille (médiane de 15) | {rebuilds[rebuilds.Length / 2]:0.0} ms |");
                lines.Add($"| Mémoire managée ajoutée par la fenêtre | {(memAfter - memBefore) / 1024.0 / 1024.0:0.0} Mo |");
                lines.Add($"| CPU du processus de test en 5 s de repos | {cpuMs:0} ms |");
                lines.Add("");
            }
            finally { _host.Run(win.Close); }
        }
        var text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        File.AppendAllText(Path.Combine(dir, "bench.md"), text);
        _out.WriteLine(text);
    }

    /// <summary>
    /// Navigation (AUDIT-3 1.2, 1.3) : changement de page entre deux pages de 32 touches, mise en page comprise, et latence de l'appui au doigt
    /// (traitement du WM_POINTERDOWN puis mise en page), médianes et maximum. Fenêtre hors écran, rendu non compté (le rendu du compositeur ne se mesure pas ici).
    /// </summary>
    [Fact]
    public void DeckNavigationBenchmark()
    {
        var dir = Environment.GetEnvironmentVariable("STREAMDAK_BENCH");
        if (string.IsNullOrEmpty(dir)) { _out.WriteLine("STREAMDAK_BENCH non défini : mesure ignorée"); return; }
        Directory.CreateDirectory(dir);
        var cfg = Grid32();
        var second = new DeckPage { Name = "Deux" };
        foreach (var b in cfg.Profiles[0].Pages[0].Buttons) second.Buttons.Add(new DeckButton { Label = b.Label + "'", Icon = b.Icon, Color = b.Color, Actions = { new DeckAction { Type = "delay", Value = "1" } } });
        cfg.Profiles[0].Pages.Insert(1, second);
        cfg.Fullscreen = false;
        cfg.LiftDragDisabled = true;
        _host.Reset(cfg);
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 1920, Height = 1080, ShowInTaskbar = false };
            w.PointerInContact = _ => true;
            w.Show();
            return w;
        });
        _host.Settle();
        try
        {
            var vm = _host.Run(() => (MainViewModel)win.DataContext);
            double vmMs = 0;
            var vmTimes = new System.Collections.Generic.List<double>();
            double Step(int target) => _host.Run(() =>
            {
                var t = Stopwatch.StartNew();
                vm.Tabs.First(tab => tab.Index == target).Command.Execute(null);
                vmMs = t.Elapsed.TotalMilliseconds;
                ((FrameworkElement)win.Content).UpdateLayout();
                return t.Elapsed.TotalMilliseconds;
            });
            for (int i = 0; i < 20; i++) Step(i % 2);   // chauffe
            var nav = Enumerable.Range(0, 60).Select(i => { double ms = Step((i + 1) % 2); vmTimes.Add(vmMs); return ms; }).OrderBy(x => x).ToArray();
            var vmSorted = vmTimes.OrderBy(x => x).ToArray();

            var press = Enumerable.Range(0, 40).Select(i => _host.Run(() =>
            {
                var key = WpfHost.Descendants<System.Windows.Controls.Primitives.ButtonBase>(win).First(e => e.DataContext is DeckTileViewModel && e.ActualWidth > 20);
                var c = key.PointToScreen(new Point(key.ActualWidth / 2, key.ActualHeight / 2));
                var t = Stopwatch.StartNew();
                win.HandleTouch(0x0246, 40, (int)c.X, (int)c.Y, true, 0);
                ((FrameworkElement)win.Content).UpdateLayout();
                double ms = t.Elapsed.TotalMilliseconds;
                win.ResetTouchTracking();
                return ms;
            })).OrderBy(x => x).ToArray();

            var text = string.Join(Environment.NewLine, new[]
            {
                $"## Navigation du {DateTime.Now:yyyy-MM-dd HH:mm} (deux pages de 32 touches, 1920×1080)", "",
                "| Mesure | Médiane | Maximum |", "|---|---|---|",
                $"| Changement de page, mise en page comprise (60) | {nav[nav.Length / 2]:0.0} ms | {nav[^1]:0.0} ms |",
                $"| dont ViewModel (reconstruction de la grille et des onglets) | {vmSorted[vmSorted.Length / 2]:0.0} ms | {vmSorted[^1]:0.0} ms |",
                $"| Appui au doigt jusqu'à la mise en page (40) | {press[press.Length / 2]:0.00} ms | {press[^1]:0.00} ms |", "",
            }) + Environment.NewLine;
            File.AppendAllText(Path.Combine(dir, "bench.md"), text);
            _out.WriteLine(text);
        }
        finally { _host.Run(win.Close); }
    }
}
