using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using StreamDak.Remote;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Page du téléphone (<c>app.js</c>) dans un vrai navigateur (WebView2 hors écran), servie par le vrai serveur de la télécommande sur l'adresse de bouclage, deck factice :
/// association, appuis, vue en direct, coupure, reconnexion, coupure muette, téléphone révoqué. Aucun réseau externe.
/// </summary>
[Collection("ui")]
public sealed class WebRemotePageTests : IAsyncLifetime
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    readonly WpfHost _host;
    readonly MemorySecrets _store = new();
    readonly FakeRemoteDeck _deck = new() { View = View("Micro") };
    readonly string _profile = Path.Combine(Path.GetTempPath(), "streamdak-telephone-" + Guid.NewGuid().ToString("N"));
    readonly RemoteAccess _access;
    readonly RemoteIdentity _identity;
    RemoteServer _server;
    Window _window = null!;
    WebView2 _web = null!;

    public WebRemotePageTests(WpfHost host)
    {
        _host = host;
        _access = new RemoteAccess(_store);
        _identity = RemoteIdentity.LoadOrCreate(_store, Array.Empty<IPAddress>(), DateTimeOffset.UtcNow);
        _server = NewServer(0);
    }

    RemoteServer NewServer(int port)
    {
        var server = new RemoteServer(_access, _deck, () => _identity, port, IPAddress.Loopback);
        server.Start();
        return server;
    }

    static string View(string label) => JsonSerializer.Serialize(new
    {
        profile = "Bureau", columns = 2, rows = 1,
        tiles = new object[] { new { id = 7, name = label, label, fill = "#204080", cell = 0 }, new { id = 8, name = "Autre", label = "Autre", fill = "#204080", cell = 1 } },
    });

    public async Task InitializeAsync()
    {
        await OnUi(async () =>
        {
            _web = new WebView2();
            _window = new Window { Left = -30000, Top = -30000, Width = 420, Height = 800, ShowInTaskbar = false, ShowActivated = false, Content = _web };
            _window.Show();
            // Fenêtre hors écran : sans ce réglage, Chromium peut la juger recouverte et déclarer la page masquée.
            var options = new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion");
            await _web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, _profile, options));
            // L'autorité de StreamDak n'est pas installée dans ce navigateur : accepté pour l'adresse de bouclage du test, comme l'utilisateur sur son téléphone
            _web.CoreWebView2.ServerCertificateErrorDetected += (_, e) =>
                e.Action = new Uri(e.RequestUri).IsLoopback ? CoreWebView2ServerCertificateErrorAction.AlwaysAllow : CoreWebView2ServerCertificateErrorAction.Cancel;
            _web.CoreWebView2.NavigationCompleted += (_, e) => _navigation = $"{e.IsSuccess}, {e.WebErrorStatus}, HTTP {e.HttpStatusCode}";
            return true;
        });
    }

    public async Task DisposeAsync()
    {
        uint browser = _host.Run(() => _web.CoreWebView2?.BrowserProcessId ?? 0);
        _host.Run(() => { _web.Dispose(); _window.Close(); });
        _server.Dispose();
        _identity.Dispose();
        // Le profil n'est effaçable qu'une fois ce navigateur terminé
        await Eventually(() => Task.FromResult(browser == 0 || !System.Diagnostics.Process.GetProcesses().Any(p => p.Id == browser)), "navigateur encore ouvert");
        try { Directory.Delete(_profile, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* effacé avec les fichiers temporaires */ }
    }

    async Task<T> OnUi<T>(Func<Task<T>> action) => await _host.Dispatcher.InvokeAsync(action).Task.Unwrap();

    async Task<string> Eval(string script) => JsonSerializer.Deserialize<JsonElement>(await OnUi(() => _web.CoreWebView2.ExecuteScriptAsync(script))).ToString();

    static async Task Eventually(Func<Task<bool>> condition, string otherwise)
    {
        var end = DateTime.UtcNow + Limit;
        while (!await condition())
        {
            if (DateTime.UtcNow > end) Assert.Fail(otherwise);
            await Task.Delay(30);
        }
    }

    async Task Shows(string script, string expected)
    {
        var end = DateTime.UtcNow + Limit;
        while (await Eval(script) != expected)
        {
            if (DateTime.UtcNow > end)
                Assert.Fail($"« {expected} » attendu pour {script} ; page : " + await Eval(PageState) + $" ; navigation : {_navigation}");
            await Task.Delay(30);
        }
    }

    /// <summary>Ce que montre la page, pour comprendre un échec vu seulement en CI.</summary>
    const string PageState = "location.href.split('#')[0] + ' | ' + document.readyState + ' | ' + document.visibilityState + ' | ' + (document.getElementById('message')?.textContent ?? 'sans message') + ' | ' + document.body.innerText.slice(0, 200)";
    string _navigation = "aucune";

    const string Label = "document.querySelector('#grille .titre')?.textContent ?? ''";
    const string Message = "document.getElementById('message').textContent";
    const string Lost = "Connexion au PC perdue, nouvel essai…";
    Task<string> Press() => Eval("document.querySelector('#grille button').click()");
    int Presses() { lock (_deck.Commands) return _deck.Commands.Count; }
    Task Received(int count) => Eventually(() => Task.FromResult(Presses() >= count), $"{Presses()} demande(s) reçue(s), {count} attendue(s)");

    /// <summary>Ouvre la page avec le code du QR, comme le téléphone, et attend la vue en direct.</summary>
    async Task OpenPairedAsync()
    {
        var address = $"https://127.0.0.1:{_server.Port}/#{_access.StartPairing()}";
        // Chromium abandonne parfois la première négociation TLS (ERR_SSL_PROTOCOL_ERROR, environ une fois sur 75, avec un certificat accepté à l'essai suivant) :
        // la page n'a alors jamais été chargée, on la rouvre comme l'utilisateur. Une page chargée mais fautive n'est pas rechargée.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            _navigation = "";
            _host.Run(() => _web.CoreWebView2.Navigate(address));
            await Eventually(() => Task.FromResult(_navigation.Length > 0), "la navigation n'a pas fini");
            if (_navigation.StartsWith("True", StringComparison.Ordinal)) break;
        }
        await Shows(Label, "Micro");
        await Eventually(() => Task.FromResult(_deck.Watched), "la page n'a pas ouvert le flux");
    }

    [Fact]
    public async Task ThePagePairsWithTheCodeOfTheAddressAndSendsEachPressOnce()
    {
        await OpenPairedAsync();
        Assert.Equal("", await Eval("location.hash"));                       // le code ne reste pas dans l'adresse
        Assert.Equal("false|true", await Eval("document.getElementById('deck').hidden + '|' + document.getElementById('appairage').hidden"));

        await Eval("{ const b = document.querySelector('#grille button'); b.click(); b.click(); }");   // rebond du doigt
        await Received(1);
        await Eventually(async () => await Eval("document.querySelectorAll('.envoi').length") == "0", "la touche reste « envoyée »");
        await Task.Delay(200);                                              // au-delà des 150 ms du rebond : un vrai second appui
        await Press();
        await Received(2);
        Assert.Equal(2, Presses());
        Assert.All(_deck.Commands, c => Assert.Equal((RemoteCommandKind.Press, 7), (c.Kind, c.Number)));

        _deck.Accept = false;                                               // bouton qui n'est plus affiché
        await Task.Delay(200);
        await Press();
        await Shows(Message, "Le deck vient de changer : réessaie.");
    }

    [Fact]
    public async Task ChangesOfTheDeckAreShownLiveAndNeverAsHtml()
    {
        await OpenPairedAsync();
        await Eval("document.querySelectorAll('#grille button')[1].dataset.garde = 'oui'");
        _deck.Publish(View("<b>Gras</b>"));
        await Shows(Label, "<b>Gras</b>");
        Assert.Equal("0", await Eval("document.querySelectorAll('#grille b').length"));
        Assert.Equal("oui", await Eval("document.querySelectorAll('#grille button')[1].dataset.garde"));   // une touche inchangée n'est pas redessinée
    }

    [Fact]
    public async Task ACutIsAnnouncedAndThePageComesBackByItselfWithTheCurrentView()
    {
        await OpenPairedAsync();
        int port = _server.Port;
        _server.Dispose();
        await Shows(Message, Lost);
        // Le message de l'appui peut être remplacé aussitôt par celui de l'essai suivant : la page note tous ceux qu'elle affiche
        await Eval("window.vus = []; new MutationObserver(() => window.vus.push(document.getElementById('message').textContent)).observe(document.getElementById('message'), { childList: true, characterData: true, subtree: true })");
        await Press();
        await Shows("window.vus.includes('Le PC ne répond pas.')", "True");
        await Shows(Message, Lost);                                         // le message de la coupure revient avec l'essai suivant
        Assert.Equal(0, Presses());

        _deck.View = View("Caméra");
        _server = NewServer(port);
        await Shows(Label, "Caméra");
        await Shows(Message, "");
        await Press();
        await Received(1);
        Assert.Equal(1, Presses());                                         // l'appui fait pendant la coupure n'est pas rejoué
    }

    [Fact]
    public async Task ASilentCutIsNoticedWithoutAnyErrorFromTheNetwork()
    {
        // La veille dure 35 s : ses minuteries sont raccourcies vingt fois, plus vite que le signe de vie du PC (15 s) ; le flux, lui, reste ouvert et muet
        await OnUi(() => _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            "{ const real = window.setTimeout.bind(window); window.setTimeout = (f, ms, ...a) => real(f, ms >= 30000 ? ms / 20 : ms, ...a); }"));
        await OpenPairedAsync();
        int read = _deck.Snapshots;
        _deck.View = View("Relu");                                          // changé sans être publié : seule une relecture le montre
        await Shows(Label, "Relu");
        Assert.True(_deck.Snapshots > read);
    }

    [Fact]
    public async Task ARevokedPhoneGoesBackToThePairingScreen()
    {
        await OpenPairedAsync();
        _access.Revoke(_access.Phones[0].Id);
        await Shows("document.getElementById('appairage').hidden + '|' + document.getElementById('deck').hidden", "false|true");

        await Eval("document.getElementById('code').value = 'AAAA-2222'; document.getElementById('formulaire').requestSubmit()");
        await Shows("document.getElementById('erreur').textContent", "Code refusé ou expiré. Affiche un nouveau code sur le PC.");
    }
}
