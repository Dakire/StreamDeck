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

/// <summary>Règles des pages web du deck (AUDIT-3 7.1 à 7.3, Q2, Q3), logique pure.</summary>
public class WebPagePolicyTests
{
    static readonly Uri Entered = new("https://calendar.google.com/calendar/r");

    [Theory]
    [InlineData("msteams:/l/meetup-join/abc", "https://calendar.google.com", true)]
    [InlineData("zoommtg://zoom.us/join?confno=1", "https://www.google.com", false)]      // autre site que celui saisi
    [InlineData("msteams:/l/meetup-join/abc", "http://calendar.google.com", false)]       // pas en https
    [InlineData("ms-settings:privacy", "https://calendar.google.com", false)]             // hors liste
    [InlineData("ms-msdt:/id", "https://calendar.google.com", false)]
    [InlineData("search-ms:query=x", "https://calendar.google.com", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", "https://calendar.google.com", false)]
    [InlineData("spotify:track:1", "https://apps.calendar.google.com", true)]              // sous-domaine du site saisi
    [InlineData("msteams:/l/x", null, false)]
    public void OnlyTheClosedListOfAppsFromTheEnteredHttpsSiteMayBeOpened(string target, string? origin, bool allowed)
    {
        Assert.Equal(allowed, WebPagePolicy.MayLaunch(new Uri(target), origin, Entered, out var app));
        if (allowed) Assert.False(string.IsNullOrEmpty(app));
    }

    [Theory]
    [InlineData("https://www.youtube.com/embed/x", true)] [InlineData("http://localhost:8080/", true)]
    [InlineData("about:blank", true)] [InlineData("about:srcdoc", true)]
    [InlineData("file:///C:/secret.txt", false)] [InlineData("javascript:alert(1)", false)] [InlineData("msteams:/l/x", false)] [InlineData(null, false)]
    public void InnerFramesFollowTheSameFilterAsThePage(string? uri, bool allowed) => Assert.Equal(allowed, WebPagePolicy.IsFrameAddressAllowed(uri));

    [Fact]
    public void APageCannotOpenMoreThanThreeDialogsAMinute()
    {
        var limiter = new DialogRateLimiter();
        var t0 = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(limiter.TryTake(t0));
        Assert.True(limiter.TryTake(t0.AddSeconds(1)));
        Assert.True(limiter.TryTake(t0.AddSeconds(2)));
        Assert.False(limiter.TryTake(t0.AddSeconds(3)));
        Assert.True(limiter.TryTake(t0.AddSeconds(61)));                            // la minute a glissé
    }

    [Fact]
    public async Task TheCredentialsDialogReturnsTheUserNameAndKeepsThePasswordApart()
    {
        var box = DeckDialogViewModel.Credentials("Connexion à nas.local", "Ce site demande un identifiant.");
        Assert.True(box.ShowInput && box.ShowPassword);
        box.Text = "admin";
        box.Password = "s3cret";
        box.ConfirmCommand.Execute(null);
        Assert.Equal("admin", await box.Result);
        Assert.Equal("s3cret", box.Password);
    }
}

/// <summary>Boîtes JavaScript d'une vraie page dans WebView2, hors écran : dans le dialogue du deck (simulé), jamais une fenêtre.</summary>
[Collection("ui")]
public class WebPageDialogTests
{
    readonly WpfHost _host;
    public WebPageDialogTests(WpfHost host) => _host = host;

    [Fact]
    public async Task AlertConfirmAndPromptGoThroughTheDeckDialogAndTheLimitStopsALoop()
    {
        using var listener = new HttpListener();
        int port;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                var bytes = Encoding.UTF8.GetBytes("<html><body>boîtes</body></html>");
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });

        WidgetTypes.IsWebAddress($"http://localhost:{port}/", out var uri);
        var vm = new WebWidgetViewModel { Button = new DeckButton { Widget = WidgetTypes.Web }, Source = uri, InputMode = WebInputModes.Interactive };
        var shown = new ConcurrentQueue<DeckDialogViewModel>();
        vm.DialogRequested = box =>
        {
            shown.Enqueue(box);
            if (box.ShowInput) box.Text = "réponse";
            return Task.FromResult<string?>(box.ShowInput ? box.Text : "");             // le deck, simulé : l'utilisateur valide
        };
        var window = _host.Run(() => new System.Windows.Window { Left = -30000, Top = -30000, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false });
        try
        {
            var view = _host.Run(() => { var v = new WebWidgetView { DataContext = vm }; window.Content = v; window.Show(); return v; });
            DeckWebView web = _host.Run(() => WpfHost.Descendants<DeckWebView>(view).Single());
            var end = DateTime.UtcNow.AddSeconds(20);
            while (!_host.Run(() => (web.CoreWebView2?.Source ?? "").StartsWith("http://localhost", StringComparison.Ordinal)) && DateTime.UtcNow < end) await Task.Delay(100);
            await Task.Delay(500);
            async Task<string> Run(string script) => await _host.Dispatcher.InvokeAsync(async () => await web.CoreWebView2.ExecuteScriptAsync(script)).Task.Unwrap();
            var before = _host.Run(() => System.Windows.Application.Current.Windows.Count);

            Assert.Equal("null", await Run("alert('Bonjour')"));
            Assert.Equal("true", await Run("confirm('Continuer ?')"));
            Assert.Equal("\"réponse\"", await Run("prompt('Nom ?', 'x')"));
            Assert.Equal(3, shown.Count);
            Assert.Equal(new[] { "Bonjour", "Continuer ?", "Nom ?" }, shown.Select(b => b.Message));
            Assert.Equal("false", await Run("confirm('Encore ?')"));                         // quatrième en une minute : refusée sans rien afficher
            Assert.Equal(3, shown.Count);
            Assert.Equal(before, _host.Run(() => System.Windows.Application.Current.Windows.Count));   // aucune fenêtre ouverte
        }
        finally
        {
            await stop.CancelAsync();
            _host.Run(window.Close);
        }
    }
}
