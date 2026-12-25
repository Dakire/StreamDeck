using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using StreamDak.Controls;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Règle « même site » des autorisations d'un cadre web (caméra, micro, notifications).</summary>
public class WebPermissionsTests
{
    [Theory]
    [InlineData("https://chat.google.com/room/x", true)]                         // même hôte que l'adresse saisie
    [InlineData("https://accounts.google.com/ServiceLogin", true)]               // connexion : reste dans le cadre
    [InlineData("https://docs.google.com/spreadsheets/d/abc", false)]            // un document reçu dans Chat : navigateur
    [InlineData("https://www.google.com/url?q=https://example.org", false)]      // redirection de lien de Google : navigateur
    [InlineData("https://example.org/", false)]
    public void ANewTabLinkStaysInTheFrameOnlyForTheSameHostOrASignInPage(string target, bool inFrame) =>
        Assert.Equal(inFrame, WebLinks.OpensInFrame(new Uri(target), new Uri("https://chat.google.com/"), new Uri("https://chat.google.com/room/x")));

    [Fact]
    public void ALinkToTheHostOfTheDisplayedPageStaysInTheFrame() =>
        Assert.True(WebLinks.OpensInFrame(new Uri("https://workspace.google.com/b"), new Uri("https://calendar.google.com/"), new Uri("https://workspace.google.com/a")));

    [Theory]
    [InlineData("calendar.google.com", "calendar.google.com", true)]
    [InlineData("Calendar.Google.COM.", "calendar.google.com", true)]
    [InlineData("a.calendar.google.com", "calendar.google.com", true)]    // sous-domaine de l'hôte saisi
    [InlineData("meet.google.com", "calendar.google.com", false)]         // frère, pas sous-domaine : plus de « même site »
    [InlineData("google.com", "calendar.google.com", false)]              // parent
    [InlineData("evilcalendar.google.com", "calendar.google.com", false)] // simple suffixe de texte
    [InlineData("attacker.github.io", "victim.github.io", false)]         // hôtes distincts d'un domaine d'hébergement partagé
    [InlineData("attacker.co.uk", "bbc.co.uk", false)]
    [InlineData("1.2.3.4", "3.4", false)]
    [InlineData("10.0.0.1", "0.0.1", false)]                              // une adresse IP n'a pas de sous-domaines
    public void OnlyTheTypedHostOrItsSubdomainsMatch(string requester, string configured, bool match) =>
        Assert.Equal(match, WebPermissions.IsHostOrSubdomain(requester, configured));

    [Theory]
    [InlineData("https://calendar.google.com/", "https://calendar.google.com/", true)]
    [InlineData("https://a.calendar.google.com/", "https://calendar.google.com/", true)]
    [InlineData("https://meet.google.com/abc", "https://calendar.google.com/", false)]
    [InlineData("http://localhost:8080/", "http://localhost:8080/", true)]           // la machine locale est un contexte sûr
    [InlineData("http://calendar.google.com/", "https://calendar.google.com/", false)] // http : jamais, hors machine locale
    [InlineData("https://evil.com/", "https://calendar.google.com/", false)]           // une page vers laquelle un lien a mené ailleurs
    [InlineData("https://google.com.evil.com/", "https://calendar.google.com/", false)]
    [InlineData("https://other.co.uk/", "https://bbc.co.uk/", false)]                  // deux hôtes distincts sous un même « co.uk »
    [InlineData("https://attacker.github.io/", "https://victim.github.io/", false)]     // domaine d'hébergement partagé
    [InlineData("http://127.0.0.1:8080/", "http://localhost:8080/", false)]
    public void OnlyASecurePageOfTheConfiguredHostMayUseDevices(string requester, string configured, bool allowed) =>
        Assert.Equal(allowed, WebPermissions.MayUseDevices(new Uri(requester), new Uri(configured)));
}

/// <summary>Un cadre web garde sa page quand sa tuile quitte l'écran, et n'accorde ses autorisations qu'au bon site (vrai WebView2).</summary>
[Collection("ui")]
public class WebFramePoolTests
{
    readonly WpfHost _host;
    public WebFramePoolTests(WpfHost host) => _host = host;

    /// <summary>Petit serveur local (localhost et 127.0.0.1, sur le même port) : renvoie la page demandée par son chemin et compte les requêtes de « / ».</summary>
    sealed class Site : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        public int Port { get; }
        public int RootHits;

        public Site(Func<string, string> page)
        {
            using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            _listener.Prefixes.Add($"http://localhost:{Port}/");
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await _listener.GetContextAsync(); }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                    var path = ctx.Request.Url!.AbsolutePath;
                    if (path == "/") Interlocked.Increment(ref RootHits);
                    var bytes = Encoding.UTF8.GetBytes(page(path));
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    ctx.Response.Close();
                }
            });
        }

        public void Dispose() { _stop.Cancel(); _listener.Close(); }
    }

    static WebWidgetViewModel Tile(int port, string? key) =>
        new() { Button = new DeckButton { Widget = WidgetTypes.Web }, Source = new Uri($"http://localhost:{port}/"), FrameKey = key };

    /// <summary>Le WebView2 d'une vue : le premier du cadre (posé par la vue au chargement).</summary>
    DeckWebView WebOf(WebWidgetView view) { _host.Settle(); return _host.Run(() => WpfHost.Descendants<DeckWebView>(view).Single()); }

    async Task WaitLoaded(DeckWebView web, string startsWith = "http://")
    {
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (_host.Run(() => web.CoreWebView2 == null || !web.CoreWebView2.Source.StartsWith(startsWith, StringComparison.Ordinal)) && DateTime.UtcNow < limit)
            await Task.Delay(100);
        await Task.Delay(700);
    }

    async Task<string> Eval(DeckWebView web, string js) =>
        await await _host.Dispatcher.InvokeAsync(async () => await web.CoreWebView2.ExecuteScriptAsync(js)).Task;

    [Fact]
    public async Task SwitchingAwayAndBackKeepsThePageLoadedWithItsState()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        using var site = new Site(_ => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        try
        {
            _host.Run(window.Show);
            var first = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, "page|P|Agenda") }; window.Content = v; return v; });
            var web = WebOf(first);
            await WaitLoaded(web);
            await Eval(web, "window.marker = 42; document.cookie = 'k=1'");
            Assert.Equal(1, site.RootHits);

            _host.Run(() => window.Content = null); _host.Settle();                                  // l'utilisateur change de page : la tuile quitte l'écran
            Assert.Equal(1, _host.Run(() => WebFramePool.Count));

            var second = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, "page|P|Agenda") }; window.Content = v; return v; });
            var again = WebOf(second);
            Assert.Same(web, again);                                                 // le même cadre, pas un nouveau
            Assert.Equal(0, _host.Run(() => WebFramePool.Count));
            await Task.Delay(500);
            Assert.Equal("42", (await Eval(again, "String(window.marker)")).Trim((char)34));          // l'état de la page est intact…
            Assert.Equal(1, site.RootHits);                                          // …et elle n'a pas été rechargée
        }
        finally { _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); }); }
    }

    /// <summary>Panne passagère de WebView2 : le processus du navigateur se ferme au moment où la page est demandée.</summary>
    static Exception BrowserClosing() => System.Runtime.InteropServices.Marshal.GetExceptionForHR(unchecked((int)0x8007139F))!;

    async Task WithFailingBrowser(Func<Exception?> next, Func<Site, System.Windows.Window, Task> scenario)
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        using var site = new Site(_ => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        var real = WebWidgetView.EnvironmentSource;
        WebWidgetView.EnvironmentSource = () => next() is { } failure ? throw failure : real();
        try
        {
            _host.Run(window.Show);
            await scenario(site, window);
        }
        finally
        {
            WebWidgetView.EnvironmentSource = real;
            _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); });
        }
    }

    async Task WaitUntil(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow.AddSeconds(15);
        while (!_host.Run(condition) && DateTime.UtcNow < limit) await Task.Delay(50);
        Assert.True(_host.Run(condition), what);
    }

    [Fact]
    public async Task APageThatCouldNotOpenIsRetriedByItselfAndThenShown()
    {
        int calls = 0;
        await WithFailingBrowser(() => ++calls <= 2 ? BrowserClosing() : null, async (site, window) =>
        {
            var vm = Tile(site.Port, "A");
            var messages = new ConcurrentQueue<string>();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Status) && vm.HasStatus) messages.Enqueue(vm.Status); };
            _host.Run(() => window.Content = new WebWidgetView { DataContext = vm });
            await WaitUntil(() => site.RootHits == 1 && vm.ShowPage, "la page doit s'ouvrir seule après la panne");
            Assert.Equal(2, messages.Count);
            Assert.All(messages, m => Assert.DoesNotContain("introuvable", m));      // WebView2 est installé : ne pas envoyer l'utilisateur le télécharger
        });
    }

    [Fact]
    public async Task ReloadAndComingBackBothReplaceAFrameThatCouldNotOpen()
    {
        // Composant absent : aucun nouvel essai automatique, c'est l'utilisateur qui relance après l'installation
        bool installed = false;
        await WithFailingBrowser(() => installed ? null : new Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException("absent"), async (site, window) =>
        {
            var vm = Tile(site.Port, "A");
            _host.Run(() => window.Content = new WebWidgetView { DataContext = vm });
            await WaitUntil(() => vm.Status.Contains("introuvable"), "le composant manquant doit être annoncé");
            _host.Run(() => window.Content = null); _host.Settle();
            Assert.Equal(0, _host.Run(() => WebFramePool.Count));                    // un cadre qui ne s'est jamais ouvert n'est pas rangé

            var back = Tile(site.Port, "A");
            _host.Run(() => window.Content = new WebWidgetView { DataContext = back });
            await WaitUntil(() => back.Status.Contains("introuvable"), "le retour sur la page doit réessayer");
            await Task.Delay(1500);
            Assert.Equal(0, site.RootHits);

            installed = true;
            _host.Run(() => back.ReloadCommand.Execute(null));
            await WaitUntil(() => site.RootHits == 1 && back.ShowPage, "« Recharger » doit ouvrir la page");
        });
    }

    [Fact]
    public async Task AnotherKeyOrNoKeyLoadsAFreshFrameAndNoKeyNeverKeepsOne()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        using var site = new Site(_ => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        try
        {
            _host.Run(window.Show);
            var a = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, "A") }; window.Content = v; return v; });
            await WaitLoaded(WebOf(a));
            _host.Run(() => window.Content = null); _host.Settle();
            Assert.Equal(1, _host.Run(() => WebFramePool.Count));

            var b = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, null) }; window.Content = v; return v; });
            await WaitLoaded(WebOf(b));
            Assert.Equal(2, site.RootHits);                                          // une autre clé : nouveau chargement
            _host.Run(() => window.Content = null); _host.Settle();
            Assert.Equal(1, _host.Run(() => WebFramePool.Count));                    // sans clé : libéré, pas rangé
        }
        finally { _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); }); }
    }

    [Fact]
    public async Task TheFrameFollowsTheZoomOfItsTileInBothDirections()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        using var site = new Site(_ => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        try
        {
            _host.Run(window.Show);
            var vm = Tile(site.Port, null);
            vm.ZoomPercent = 150;                                                       // zoom enregistré : la page s'ouvre ainsi
            var saved = new ConcurrentQueue<int>();
            vm.ZoomChanged = saved.Enqueue;
            var view = _host.Run(() => { var v = new WebWidgetView { DataContext = vm }; window.Content = v; return v; });
            var web = WebOf(view);
            await WaitLoaded(web);
            Assert.Equal(1.5, _host.Run(() => web.ZoomFactor), 2);

            _host.Run(() => vm.ZoomOutCommand.Execute(null));                           // bouton −
            await Task.Delay(300);
            Assert.Equal(1.25, _host.Run(() => web.ZoomFactor), 2);

            await Task.Delay(1500);                                                     // le cadre est prêt depuis un moment (le zoom enregistré est appliqué)
            _host.Run(() => web.ZoomFactor = 2.0);                                      // pincement dans la page
            await Task.Delay(1000);
            Assert.Equal(200, _host.Run(() => vm.ZoomPercent));
            Assert.Equal(new[] { 125, 200 }, saved.ToArray());                          // chaque changement a été enregistré, pas le zoom initial
        }
        finally { _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); }); }
    }

    [Fact]
    public void ThePoolNeverKeepsMoreThanItsLimit()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        _host.Run(() =>
        {
            for (int i = 0; i < WebFramePool.MaxParked + 3; i++)
                WebFramePool.Park("k" + i, new WebFrame { Web = new DeckWebView(), Source = new Uri("https://example.org/") });
            Assert.Equal(WebFramePool.MaxParked, WebFramePool.Count);
            Assert.Null(WebFramePool.Take("k0"));                                    // le plus ancien est parti
            Assert.NotNull(WebFramePool.Take("k" + (WebFramePool.MaxParked + 2)));
            WebFramePool.Clear();
            Assert.Equal(0, WebFramePool.Count);
        });
    }

    [Fact]
    public async Task NotificationsAreGrantedToTheConfiguredSiteAndRefusedToAnyOther()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        // « / » : page du site configuré ; « /autre » : le même serveur, mais appelé par une autre adresse (127.0.0.1 : autre site)
        using var site = new Site(path => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        try
        {
            _host.Run(window.Show);
            var view = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, null) }; window.Content = v; return v; });
            var web = WebOf(view);
            await WaitLoaded(web);

            const string ask = "window.answer = 'attente'; Notification.requestPermission().then(r => window.answer = r)";
            await Eval(web, ask);
            Assert.Equal("granted", await Until(web, "String(window.answer)", "attente"));    // même site, contexte sûr : accordé

            _host.Run(() => web.CoreWebView2.Navigate($"http://127.0.0.1:{site.Port}/"));     // une autre adresse, donc un autre site
            await WaitLoaded(web, $"http://127.0.0.1:{site.Port}");
            await Eval(web, ask);
            Assert.Equal("denied", await Until(web, "String(window.answer)", "attente"));
        }
        finally { _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); }); }
    }

    [Fact]
    public async Task AnOldStoredRefusalIsResetSoThePageAsksAgainAndANewRefusalIsNeverStored()
    {
        _host.Settle(); _host.Run(WebFramePool.Clear);   // un cadre du test précédent a pu se ranger entre-temps ; toujours sur le thread d'interface
        using var site = new Site(_ => "<html><body>page</body></html>");
        var window = _host.Run(() => new System.Windows.Window { Content = new System.Windows.Controls.Grid(), Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        string origin = $"http://localhost:{site.Port}";
        try
        {
            _host.Run(window.Show);
            var first = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, null) }; window.Content = v; return v; });
            var web = WebOf(first);
            await WaitLoaded(web);
            // Ce que les versions précédentes ont laissé dans le profil : un refus mémorisé des notifications pour ce site
            await _host.Dispatcher.InvokeAsync(async () => await web.CoreWebView2.Profile.SetPermissionStateAsync(
                Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Notifications, origin, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny)).Task.Unwrap();
            _host.Run(() => window.Content = new System.Windows.Controls.Grid()); _host.Settle();
            _host.Run(WebFramePool.Clear);

            var second = _host.Run(() => { var v = new WebWidgetView { DataContext = Tile(site.Port, null) }; window.Content = v; return v; });
            var fresh = WebOf(second);
            await WaitLoaded(fresh);
            Assert.Equal("default", (await Eval(fresh, "Notification.permission")).Trim((char)34));     // la page n'est plus « bloquée » : elle peut redemander
        }
        finally { _host.Run(() => { window.Content = null; window.Close(); WebFramePool.Clear(); }); }
    }

    async Task<string> Until(DeckWebView web, string js, string whileValue)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        string value = whileValue;
        while (DateTime.UtcNow < end)
        {
            value = (await Eval(web, js)).Trim('"');
            if (value != whileValue) return value;
            await Task.Delay(150);
        }
        return value;
    }
}
