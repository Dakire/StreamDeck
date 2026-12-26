using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Au démarrage, le deck s'affiche avant que le navigateur des badges ne soit ouvert.</summary>
[Collection("ui")]
public class StartupOrderTests
{
    readonly WpfHost _host;
    public StartupOrderTests(WpfHost host) { _host = host; }

    [Fact]
    public async Task TheNotificationBrowserOpensOnlyOnceTheInterfaceIsIdle()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Pages.Add(new DeckPage { Name = "Web", Kind = PageKinds.Web, Url = "http://localhost:9/" });
        _host.Reset(cfg);
        int opened = 0;
        var watcher = _host.Run(() => new WebNotificationWatcher(_host.Document, new NotificationProviders(new[]
        {
            new NotificationProvider("local", "Site local", "http://localhost:9/", new[] { "localhost" }, @"\((\d+)\)"),
        })) { EnvironmentSource = () => { Interlocked.Increment(ref opened); throw new WebView2RuntimeNotFoundException(); } });
        try
        {
            _host.Run(() =>
            {
                watcher.Start(new HashSet<string>());
                _host.Dispatcher.Invoke(() => { }, DispatcherPriority.Input);   // mise en page, rendu et événements du premier affichage
                Assert.Equal(0, Volatile.Read(ref opened));
            });
            Assert.True(SpinWait.SpinUntil(() => { _host.Settle(); return Volatile.Read(ref opened) == 1; }, 5000));
        }
        finally { await watcher.StopAsync(); }
    }
}
