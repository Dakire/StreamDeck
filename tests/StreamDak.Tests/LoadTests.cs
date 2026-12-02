using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Test de charge scripté (audit 2) : 1 000 changements de page, ouvertures et fermetures répétées des paramètres, modifications de la configuration. La mémoire, le nombre de
/// threads et de handles doivent rester stables et aucun changement de page ne doit durer plus de 250 ms (le seuil visé est 100 ms ; la marge absorbe une machine de CI chargée).
/// Les pages web réelles et les services de badges demandent WebView2 et des comptes : leur mesure est décrite dans docs/phase-audit2-report.md.
/// </summary>
[Collection("ui")]
public class LoadTests
{
    readonly WpfHost _host;
    public LoadTests(WpfHost host) { _host = host; }

    static (long Memory, int Threads, int Handles) Snapshot()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        using var p = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), p.Threads.Count, p.HandleCount);
    }

    [Fact]
    public void ThousandPageChangesAndRepeatedSettingsWindowsKeepResourcesStableAndTheInterfaceResponsive()
    {
        var cfg = ConfigStore.DefaultConfig();
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });

        long slowestPage = 0, slowestClose = 0;
        void Timed(Action action, bool window = false)
        {
            long start = Stopwatch.GetTimestamp();
            _host.Run(action);
            long ms = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (window) slowestClose = Math.Max(slowestClose, ms); else slowestPage = Math.Max(slowestPage, ms);
        }

        // Chauffe : caches, JIT, premiers threads du pool
        for (int i = 0; i < 40; i++) Timed(() => { foreach (var tab in vm.Tabs.ToList()) tab.Command.Execute(null); });
        _host.Settle();
        slowestPage = slowestClose = 0;
        var before = Snapshot();

        // Sur un serveur de CI (variable CI), l'échelle est réduite : le test garde son sens (aucune croissance) sans retarder les tests qui suivent
        int pageChanges = Environment.GetEnvironmentVariable("CI") == "true" ? 300 : 1000;
        for (int round = 0; round < pageChanges; round++)
            Timed(() =>
            {
                var tabs = vm.Tabs.ToList();
                if (tabs.Count > 0) tabs[round % tabs.Count].Command.Execute(null);
            });
        for (int i = 0; i < 20; i++)
        {
            var window = _host.Run(() => new SettingsWindow(_host.Services));
            Timed(window.Close, window: true);
            _host.Run(() => _host.Document.UpdateSettings(c => c.Spacing = 14 + (i % 3)));
        }
        for (int i = 0; i < 3; i++) _host.Settle();   // le Dispatcher partagé est vidé avant les tests suivants (opérations d'arrière-plan en attente)
        var after = Snapshot();

        double growthMb = (after.Memory - before.Memory) / 1048576.0;
        Assert.True(growthMb < 30, $"mémoire : +{growthMb:0.0} Mo après la charge");
        Assert.True(after.Threads - before.Threads < 25, $"threads : +{after.Threads - before.Threads}");
        Assert.True(after.Handles - before.Handles < 300, $"handles : +{after.Handles - before.Handles}");
        // Un changement de page reste court ; la fermeture d'une fenêtre (Mica, ramasse-miettes d'une suite chargée) est jugée plus largement
        Assert.True(slowestPage < 250, $"changement de page le plus lent : {slowestPage} ms");
        Assert.True(slowestClose < 1500, $"fermeture de fenêtre la plus lente : {slowestClose} ms");
    }

    /// <summary>
    /// Session longue simulée (AUDIT-3 6.4) : vraie fenêtre du deck hors écran (mise en page comprise), changements de page et éditions par milliers,
    /// rechargements à chaud répétés, deck masqué puis réaffiché (veille et réveil), écrans qui changent. Les ressources doivent rester stables.
    /// </summary>
    [Fact]
    public void ALongSessionWithRenderingReloadsSleepAndScreenChangesKeepsResourcesStable()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Fullscreen = false;
        _host.Reset(cfg);
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 1280, Height = 720, ShowInTaskbar = false };
            w.Show();
            return w;
        });
        _host.Settle();
        try
        {
            var vm = _host.Run(() => (MainViewModel)win.DataContext);
            bool ci = Environment.GetEnvironmentVariable("CI") == "true";
            void Round(int i)
            {
                var tabs = vm.Tabs.ToList();
                tabs[i % tabs.Count].Command.Execute(null);
                if (i % 4 == 0) _host.Document.UpdateButton(new Place("Principal", 0), 0, b => b.Label = "Lecture " + (i % 7), "Titre");
                ((System.Windows.FrameworkElement)win.Content).UpdateLayout();
            }
            for (int i = 0; i < 100; i++) _host.Run(() => Round(i));   // chauffe
            _host.Settle();
            lock (_host.Bindings.Messages) _host.Bindings.Messages.Clear();
            var before = Snapshot();

            int rounds = ci ? 600 : 2000;
            var times = new System.Collections.Generic.List<double>(rounds);
            for (int i = 0; i < rounds; i++)
            {
                long start = Stopwatch.GetTimestamp();
                _host.Run(() => Round(i));
                // Seuls les tours de navigation sont chronométrés : un tour qui modifie le document fait aussi reconstruire les decks laissés par les tests
                // précédents (document partagé du harnais), ce qui ne mesure pas l'application
                if (i % 4 != 0 && i % 50 != 0) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (i % 50 == 0)
                {
                    _host.Run(() =>
                    {
                        _host.Persistence.Flush();
                        _host.Persistence.ReloadFromDisk();                      // rechargement à chaud
                        vm.SetActive(false);                                     // deck masqué (veille)
                        vm.SetActive(true);                                      // réveil
                        _host.Services.GetRequiredService<DisplayService>().RaiseChanged();   // écran branché ou débranché
                    });
                }
            }
            for (int i = 0; i < 3; i++) _host.Settle();
            var after = Snapshot();

            double growthMb = (after.Memory - before.Memory) / 1048576.0;
            Assert.True(growthMb < 40, $"mémoire : +{growthMb:0.0} Mo après la session");
            Assert.True(after.Threads - before.Threads < 25, $"threads : +{after.Threads - before.Threads}");
            Assert.True(after.Handles - before.Handles < 300, $"handles : +{after.Handles - before.Handles}");
            // 99e centile plutôt que maximum : une pause du ramasse-miettes ou une machine chargée ne doit pas faire échouer 2 000 tours
            times.Sort();
            double p99 = times[(int)(times.Count * 0.99)];
            Assert.True(p99 < 250, $"99 % des changements de page (mise en page comprise) sous {p99:0} ms, le plus lent {times[^1]:0} ms");
            // Une touche remplacée par une case vide ne doit jamais relier le gabarit d'une touche à une case vide (erreurs de liaison, travail perdu)
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, $"{_host.Bindings.Messages.Count} erreurs de liaison, dont : {_host.Bindings.Messages.FirstOrDefault()}");
        }
        finally { _host.Run(win.Close); }
    }
}
