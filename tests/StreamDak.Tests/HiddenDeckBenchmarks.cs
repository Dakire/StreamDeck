using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;

namespace StreamDak.Tests;

/// <summary>
/// Consommation du deck visible, puis masqué. Désactivé par défaut : définir <c>STREAMDAK_BENCH</c> (dossier), les résultats sont ajoutés à <c>bench.md</c>.
/// Le nombre de tâches du thread d'interface est stable d'une exécution à l'autre ; le temps processeur dépend de la charge de la machine.
/// </summary>
[Collection("ui")]
public class HiddenDeckBenchmarks
{
    const int Runs = 5, SecondsPerRun = 5;

    readonly WpfHost _host;
    readonly ITestOutputHelper _out;
    public HiddenDeckBenchmarks(WpfHost host, ITestOutputHelper output) { _host = host; _out = output; }

    static string? Folder => Environment.GetEnvironmentVariable("STREAMDAK_BENCH") is { Length: > 0 } dir ? dir : null;

    MainWindow ShowOffScreen() => _host.Run(() =>
    {
        var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 1280, Height = 800, ShowInTaskbar = false };
        w.Show();
        return w;
    });

    static string Spread(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return $"{sorted[sorted.Length / 2]:0.0} ({sorted[0]:0.0} à {sorted[^1]:0.0})";
    }

    void Report(string title, IEnumerable<string> rows)
    {
        var text = string.Join(Environment.NewLine, new[] { $"## {title}, {DateTime.Now:yyyy-MM-dd HH:mm}", "" }.Concat(rows)) + Environment.NewLine + Environment.NewLine;
        Directory.CreateDirectory(Folder!);
        File.AppendAllText(Path.Combine(Folder!, "bench.md"), text);
        _out.WriteLine(text);
    }

    [Fact]
    public void WidgetsAndTimers()
    {
        if (Folder == null) { _out.WriteLine("STREAMDAK_BENCH non défini : mesure ignorée"); return; }
        var cfg = ConfigStore.DefaultConfig();
        cfg.Fullscreen = false;
        cfg.Integrations = new() { ["sys"] = new IntegrationConfig { Enabled = true } };
        var buttons = cfg.Profiles[0].Pages[0].Buttons;
        buttons.Clear();
        buttons.Add(new DeckButton { Label = "Heure", Widget = WidgetTypes.Clock });
        buttons.Add(new DeckButton { Label = "Processeur", Widget = WidgetTypes.Cpu });
        buttons.Add(new DeckButton { Label = "{time:HH:mm:ss}" });
        for (int i = 0; i < 12; i++) buttons.Add(new DeckButton { Label = "CPU {sys.cpu} " + i });
        _host.Reset(cfg);
        var win = ShowOffScreen();
        _host.Settle();
        var process = Process.GetCurrentProcess();
        int operations = 0;
        DispatcherHookEventHandler count = (_, _) => Interlocked.Increment(ref operations);
        _host.Run(() => _host.Dispatcher.Hooks.OperationStarted += count);
        using var watchdog = new UiWatchdog(_host.Dispatcher);
        try
        {
            Thread.Sleep(3000);   // connexion du connecteur système et premières mises en page
            (List<double> Ops, List<double> Cpu) Measure()
            {
                var (ops, cpu) = (new List<double>(), new List<double>());
                for (int i = 0; i < Runs; i++)
                {
                    int before = Volatile.Read(ref operations);
                    process.Refresh();
                    var start = process.TotalProcessorTime;
                    Thread.Sleep(TimeSpan.FromSeconds(SecondsPerRun));
                    process.Refresh();
                    ops.Add((Volatile.Read(ref operations) - before) / (double)SecondsPerRun);
                    cpu.Add((process.TotalProcessorTime - start).TotalMilliseconds / SecondsPerRun);
                }
                return (ops, cpu);
            }
            var shown = Measure();
            _host.Run(() => { win.Hide(); watchdog.SetBackground(true); });
            Thread.Sleep(1500);
            var hidden = Measure();
            Report($"Horloge, processeur et 13 touches vivantes ({Runs} relevés de {SecondsPerRun} s : médiane, minimum à maximum)", new[]
            {
                "| Deck | Tâches de l'interface par seconde | Processeur (ms par seconde) |", "|---|---|---|",
                $"| Visible | {Spread(shown.Ops)} | {Spread(shown.Cpu)} |", $"| Masqué | {Spread(hidden.Ops)} | {Spread(hidden.Cpu)} |",
            });
        }
        finally { _host.Run(() => { _host.Dispatcher.Hooks.OperationStarted -= count; win.Close(); }); }
    }

    /// <summary>Page web animée : temps processeur des processus WebView2, fenêtre affichée, réduite puis masquée.</summary>
    [Fact]
    public void AnimatedWebPage()
    {
        if (Folder == null) { _out.WriteLine("STREAMDAK_BENCH non défini : mesure ignorée"); return; }
        // XHTML : le faux serveur annonce text/xml
        const string page = "<html xmlns='http://www.w3.org/1999/xhtml'><head><title>Animation</title></head><body><canvas id='c' width='1200' height='700'></canvas><script>var n=0,x=document.getElementById('c').getContext('2d');"
            + "function f(){n++;x.fillStyle='hsl('+n%360+',60%,50%)';for(var i=0;200>i;i++)x.fillRect((i*37+n)%1200,(i*53+n)%700,40,40);requestAnimationFrame(f)}f()</script></body></html>";
        using var server = new FakeHttpServer { Handler = _ => (200, page) };
        var cfg = ConfigStore.DefaultConfig();
        cfg.Fullscreen = false;
        cfg.Profiles[0].Pages.Insert(0, new DeckPage { Name = "Web", Kind = PageKinds.Web, Url = $"http://localhost:{server.Port}/" });
        _host.Reset(cfg);
        var win = ShowOffScreen();
        try
        {
            Microsoft.Web.WebView2.Core.CoreWebView2? core = null;
            for (int i = 0; i < 100 && core == null; i++)
            {
                Thread.Sleep(200);
                core = _host.Run(() => WpfHost.Descendants<Controls.WebWidgetView>(win).FirstOrDefault()?.Frame?.CoreWebView2);
            }
            if (core == null) { _out.WriteLine("WebView2 indisponible : mesure ignorée"); return; }
            Thread.Sleep(4000);
            // Hors écran, Chromium peint peu : le nombre d'images que la page calcule et son état de visibilité disent si elle travaille encore
            int Frames() => int.Parse(_host.Run(() => core.ExecuteScriptAsync("n")).GetAwaiter().GetResult(), System.Globalization.CultureInfo.InvariantCulture);
            string Row(string name)
            {
                Thread.Sleep(1500);
                var (cpu, frames) = (new List<double>(), new List<double>());
                double Cpu() => _host.Run(() => core.Environment.GetProcessInfos().Select(p => p.ProcessId).ToList()).Sum(id =>
                {
                    try { using var p = Process.GetProcessById(id); return p.TotalProcessorTime.TotalMilliseconds; }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return 0; }
                });
                for (int i = 0; i < Runs; i++)
                {
                    double before = Cpu();
                    int drawn = Frames();
                    Thread.Sleep(TimeSpan.FromSeconds(SecondsPerRun));
                    frames.Add((Frames() - drawn) / (double)SecondsPerRun);
                    cpu.Add((Cpu() - before) / SecondsPerRun);
                }
                string state = _host.Run(() => core.ExecuteScriptAsync("document.visibilityState")).GetAwaiter().GetResult();
                return $"| {name} | {Spread(frames)} | {Spread(cpu)} | {state} |";
            }
            var rows = new List<string> { "| Deck | Images calculées par seconde | Processeur des processus WebView2 (ms par seconde) | Page |", "|---|---|---|---|", Row("Visible") };
            _host.Run(() => win.WindowState = WindowState.Minimized);
            rows.Add(Row("Réduit"));
            _host.Run(() => { win.WindowState = WindowState.Normal; win.Hide(); });
            rows.Add(Row("Masqué"));
            Report($"Page web animée ({Runs} relevés de {SecondsPerRun} s : médiane, minimum à maximum)", rows);
        }
        finally { _host.Run(win.Close); }
    }

    /// <summary>Démarrage à froid : à lancer seul (<c>--filter</c>), un processus de test par relevé. Services, puis fenêtre jusqu'à son premier affichage, et composants déjà chargés.</summary>
    [Fact]
    public void ColdStart()
    {
        if (Folder == null) { _out.WriteLine("STREAMDAK_BENCH non défini : mesure ignorée"); return; }
        var clock = Stopwatch.StartNew();
        var win = ShowOffScreen();
        _host.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        double window = clock.Elapsed.TotalMilliseconds;
        try
        {
            Log.Flush();
            var services = File.ReadLines(Path.Combine(ConfigStore.Dir, AppHost.LogFileName)).First(l => l.Contains("Services prêts", StringComparison.Ordinal));
            var optional = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name!).Where(n => n.Contains("WebView2", StringComparison.Ordinal) || n.StartsWith("StreamDak.Integrations", StringComparison.Ordinal)
                || n.Contains("Windows.SDK", StringComparison.Ordinal) || n.Contains("WebSockets", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
            Report("Démarrage à froid", new[] { $"Fenêtre : {window:0} ms. {services[(services.IndexOf("INF", StringComparison.Ordinal) + 4)..]}", "Chargés : " + string.Join(", ", optional) });
        }
        finally { _host.Run(win.Close); }
    }
}
