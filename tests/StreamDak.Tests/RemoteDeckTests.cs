using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.Remote;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Le téléphone voit la page du deck et n'agit que sur ce qui est affiché.</summary>
[Collection("ui")]
public class RemoteDeckTests
{
    readonly WpfHost _host;
    public RemoteDeckTests(WpfHost host) { _host = host; }

    static DeckConfig Config()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles.Clear();
        cfg.Profiles.Add(new DeckProfile
        {
            Name = "Bureau", Columns = 4, Rows = 2,
            Pages =
            {
                new DeckPage
                {
                    Name = "Accueil",
                    Buttons =
                    {
                        new DeckButton { Label = "Copier", Icon = "Copy24", Color = "#1D4ED8", Actions = { new DeckAction { Type = ActionTypes.Hotkey, Value = "ctrl+c" } } },
                        new DeckButton { Blank = true },
                        new DeckButton { Label = "Outils", Icon = "Folder24", IsFolder = true, Children = new() { new DeckButton { Label = "Coller", Actions = { new DeckAction { Type = ActionTypes.Hotkey, Value = "ctrl+v" } } } } },
                        new DeckButton { Label = "Secret", Actions = { new DeckAction { Type = ActionTypes.Http, Value = "https://exemple.org/jeton-prive", Headers = "Authorization: Bearer abc" } } },
                        new DeckButton { Label = "Heure", Widget = WidgetTypes.Clock, ColSpan = 2 },
                    },
                },
                new DeckPage { Name = "Suite" },
                new DeckPage { Name = "Cachée", Hidden = true },
            },
        });
        cfg.Profiles.Add(new DeckProfile { Name = "Jeux", Pages = { new DeckPage { Name = "Lancer" } } });
        cfg.ActiveProfile = "Bureau";
        return cfg;
    }

    MainViewModel Deck()
    {
        _host.Reset(Config());
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    RemoteView View(MainViewModel vm) => _host.Run(vm.RemoteSnapshot);
    bool Do(MainViewModel vm, RemoteCommandKind kind, int number = 0, string? name = null) => _host.Run(() => vm.RemoteExecute(new RemoteCommand(kind, number, name)));

    [Fact]
    public void TheViewShowsThePageButNeverWhatTheButtonsDo()
    {
        var vm = Deck();
        var view = View(vm);
        Assert.Equal(new[] { "Accueil", "Suite" }, view.Tabs.Select(t => t.Text));   // la page masquée n'est pas annoncée
        Assert.Equal(new[] { "Bureau", "Jeux" }, view.Profiles);
        Assert.Equal((4, 2), (view.Columns, view.Rows));
        Assert.Equal(new[] { 0, 2, 3, 4 }, view.Tiles.Select(t => t.Cell));
        var copy = view.Tiles[0];
        Assert.Equal("Copier", copy.Label);
        Assert.Equal("#1d4ed8", copy.Plate);
        Assert.False(string.IsNullOrEmpty(copy.Glyph));
        var clock = view.Tiles[3];
        Assert.Equal((0, 2), (clock.Id, clock.Width));                               // widget : rien à appuyer
        Assert.False(string.IsNullOrEmpty(clock.Value));

        var json = view.ToJson();
        foreach (var hidden in new[] { "jeton-prive", "Bearer", "ctrl+c", "exemple.org", "Cachée" }) Assert.DoesNotContain(hidden, json);
        Assert.DoesNotContain('\n', json);                                            // une seule ligne, exigé par le flux d'événements
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(4, parsed.RootElement.GetProperty("tiles").GetArrayLength());
    }

    [Fact]
    public void PressingRunsTheShownButtonAndOnlyWhileItIsShown()
    {
        var vm = Deck();
        int copy = View(vm).Tiles[0].Id;
        Assert.True(Do(vm, RemoteCommandKind.Press, copy));
        Assert.True(_host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().First().LastRunTick > 0));   // même chemin qu'un doigt sur le deck

        Assert.True(Do(vm, RemoteCommandKind.Page, 1));
        Assert.Equal("Suite", View(vm).Tabs.Single(t => t.Active).Text);
        Assert.False(Do(vm, RemoteCommandKind.Press, copy));                          // appui en retard, la page a changé : aucun autre bouton n'est pressé
        Assert.False(Do(vm, RemoteCommandKind.Page, 2));                              // page masquée
        Assert.False(Do(vm, RemoteCommandKind.Press, 999_999));
    }

    [Fact]
    public async Task TapsDeliveredTogetherByTheNetworkAllCount()
    {
        var vm = Deck();
        int copy = View(vm).Tiles[0].Id;
        var sim = (StreamDak.Actions.SimulatedPlatform)_host.Run(() => _host.Engine.Context.Platform.Keyboard);
        int Sent() => _host.Run(() => sim.Log.Count(l => l.Contains("ctrl+c", StringComparison.OrdinalIgnoreCase)));
        int before = Sent();
        _host.Run(() => { for (int i = 0; i < 3; i++) Assert.True(vm.RemoteExecute(new RemoteCommand(RemoteCommandKind.Press, copy, null))); });
        for (int i = 0; i < 200 && Sent() < before + 3; i++) await Task.Delay(20);
        Assert.Equal(before + 3, Sent());
    }

    [Fact]
    public void FoldersAndProfilesFollowTheDeck()
    {
        var vm = Deck();
        Assert.False(Do(vm, RemoteCommandKind.Back));
        Assert.True(Do(vm, RemoteCommandKind.Press, View(vm).Tiles[1].Id));
        var inside = View(vm);
        Assert.True(inside.InFolder);
        Assert.Contains("Outils", inside.Path);
        Assert.Equal("Coller", Assert.Single(inside.Tiles).Label);
        Assert.True(Do(vm, RemoteCommandKind.Back));
        Assert.False(View(vm).InFolder);

        Assert.False(Do(vm, RemoteCommandKind.Profile, name: "Inconnu"));
        Assert.True(Do(vm, RemoteCommandKind.Profile, name: "Jeux"));
        Assert.Equal("Jeux", View(vm).Profile);
    }

    [Fact]
    public void ThePhoneIsPausedWhileTheDeckIsEditedOrAsksAQuestion()
    {
        var vm = Deck();
        int copy = View(vm).Tiles[0].Id;
        _host.Run(() => vm.IsEdit = true);
        _host.Settle();
        Assert.NotNull(View(vm).Blocked);
        Assert.Empty(View(vm).Tiles);
        Assert.False(Do(vm, RemoteCommandKind.Press, copy));
        Assert.False(Do(vm, RemoteCommandKind.Page, 1));
        _host.Run(() => { vm.IsEdit = false; _ = vm.InfoAsync("Titre", "Texte"); });
        _host.Settle();
        Assert.NotNull(View(vm).Blocked);
        Assert.False(Do(vm, RemoteCommandKind.Press, copy));
        _host.Run(() => vm.Dialog!.Abandon());
    }

    [Fact]
    public void AHiddenDeckStaysLiveWhileAPhoneWatches()
    {
        var vm = Deck();
        _host.Run(() => vm.SetActive(false));
        Assert.False(_host.Run(() => vm.IsActive));
        _host.Run(() => vm.SetWatched(true));
        Assert.True(_host.Run(() => vm.LiveTimerRunning));   // l'horloge du téléphone avance
        _host.Run(() => vm.SetWatched(false));
        Assert.False(_host.Run(() => vm.LiveTimerRunning));  // plus personne ne regarde : plus aucune minuterie
        _host.Run(() => vm.SetActive(true));
    }

    static int FreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    static bool Listens(int port)
    {
        using var client = new System.Net.Sockets.TcpClient();
        try { client.Connect(IPAddress.Loopback, port); return true; } catch (System.Net.Sockets.SocketException) { return false; }
    }

    RemoteService Service(MemorySecrets secrets) => new(_host.Document, secrets, new RemoteDeck(() => null), new RemoteAccess(secrets), () => new[] { IPAddress.Parse("192.168.1.20") });

    [Fact]
    public void NothingListensUntilTheSettingIsOnAndItStopsWithIt()
    {
        _host.Reset();
        Assert.False(_host.Document.Config.RemoteEnabled);
        int port = FreePort();
        var service = _host.Run(() => { var s = Service(new MemorySecrets()); _host.Document.UpdateSettings(c => c.RemotePort = port); s.Start(); return s; });
        try
        {
            Assert.False(Listens(port));
            _host.Run(() => _host.Document.UpdateSettings(c => c.RemoteEnabled = true));
            Assert.True(Listens(port));
            Assert.Equal(new[] { $"https://192.168.1.20:{port}/" }, _host.Run(() => service.Urls));

            // Port déjà pris : message clair, aucun plantage
            var second = _host.Run(() => { var s = Service(new MemorySecrets()); s.Start(); return s; });
            Assert.Contains("déjà pris", second.Error);
            _host.Run(second.Dispose);

            _host.Run(() => _host.Document.UpdateSettings(c => c.RemoteEnabled = false));
            Assert.False(Listens(port));
        }
        finally { _host.Run(service.Dispose); _host.Reset(); }
    }

    [Fact]
    public async Task AnImportedFileNeverOpensTheRemote()
    {
        _host.Reset();
        var path = System.IO.Path.Combine(_host.ShotDir, "import-telecommande.streamdak");
        var cfg = Config();
        (cfg.RemoteEnabled, cfg.RemotePort) = (true, 5000);
        _host.Run(() => TransferService.ExportConfig(cfg, path));
        try
        {
            Assert.True(await _host.Run(() => TransferService.ImportConfigAsync(new Yes(), _host.Document, path)));
            Assert.Equal("Bureau", _host.Document.Config.ActiveProfile);
            Assert.False(_host.Document.Config.RemoteEnabled);
            Assert.Equal(0, _host.Document.Config.RemotePort);
        }
        finally { System.IO.File.Delete(path); _host.Reset(); }
    }

    sealed class Yes : IConfirm
    {
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false) => Task.FromResult(true);
    }

    [Fact]
    public void TheSettingsAreAbsentFromTheFileByDefaultAndABadPortIsRepaired()
    {
        var json = JsonSerializer.Serialize(ConfigStore.DefaultConfig(), ConfigStore.Options);
        Assert.DoesNotContain("Remote", json);
        Assert.Equal(0, ConfigStore.Parse("""{ "Version": 2, "RemotePort": 80, "Profiles": [] }""").RemotePort);
        Assert.Equal(5000, ConfigStore.Parse("""{ "Version": 2, "RemotePort": 5000, "Profiles": [] }""").RemotePort);
    }

    [Theory]
    [InlineData("dark")] [InlineData("light")]
    public void TheSettingsShowTheQrCodeAndHideItOnceUsed(string theme)
    {
        _host.Reset();
        _host.SetTheme(theme);
        int port = FreePort();
        var remote = _host.Run(() => _host.Services.GetRequiredService<RemoteService>());   // créé sur le thread d'interface, comme au démarrage
        var win = _host.Run(() =>
        {
            _host.Document.UpdateSettings(c => (c.RemoteEnabled, c.RemotePort) = (true, port));
            remote.Start();
            var w = new SettingsWindow(_host.Services);
            w.ShowSection("phone");
            return w;
        });
        try
        {
            var vm = _host.Run(() => ((SettingsViewModel)win.DataContext).Remote);
            Assert.True(_host.Run(() => vm.IsRunning));
            if (_host.Run(() => vm.Urls.Count) == 0) return;   // machine sans réseau local : rien à scanner
            _host.Run(() => vm.PairCommand.Execute(null));
            Assert.True(_host.Run(() => vm.IsPairing));
            _host.Render(win, "parametres-telephone-" + theme, 1000, 860);
            var code = _host.Run(() => vm.CodeText);
            Assert.NotNull(remote.Access.Pair(code, "iPhone"));
            _host.Settle();
            Assert.False(_host.Run(() => vm.IsPairing));
            Assert.Equal("iPhone", Assert.Single(_host.Run(() => vm.Phones.ToList())).Name);
            _host.Render(win, "parametres-telephone-associe-" + theme, 1000, 860);
            Assert.Empty(_host.Bindings.Messages);
        }
        finally
        {
            _host.Run(() => { foreach (var p in remote.Access.Phones) remote.Access.Revoke(p.Id); win.Close(); _host.Document.UpdateSettings(c => (c.RemoteEnabled, c.RemotePort) = (false, 0)); });
            _host.Reset();
        }
    }

    /// <summary>TODO 3.8 : quand Windows bloque le port, la section le dit et ouvre l'aide ; rien n'est lu tant que la section n'est pas affichée.</summary>
    [Theory]
    [InlineData(FirewallVerdict.Blocked, false, "bloque StreamDak", true)]
    [InlineData(FirewallVerdict.NotAllowed, true, "comme public", true)]
    [InlineData(FirewallVerdict.NotAllowed, false, "n'autorise pas encore", true)]
    [InlineData(FirewallVerdict.Open, false, "laisse passer", false)]
    [InlineData(FirewallVerdict.Unknown, false, "", false)]
    public void TheSettingsExplainWhatToDoWhenTheFirewallBlocksThePhone(FirewallVerdict verdict, bool isPublic, string expected, bool opened)
    {
        _host.Reset();
        int port = FreePort();
        var pc = (SimulatedPcInspector)_host.Services.GetRequiredService<IPcInspector>();
        pc.Report = new FirewallReport(verdict, isPublic);
        var remote = _host.Run(() => _host.Services.GetRequiredService<RemoteService>());
        var win = _host.Run(() =>
        {
            _host.Document.UpdateSettings(c => (c.RemoteEnabled, c.RemotePort) = (true, port));
            remote.Start();
            return new SettingsWindow(_host.Services);
        });
        try
        {
            var vm = _host.Run(() => ((SettingsViewModel)win.DataContext).Remote);
            Assert.Equal("", _host.Run(() => vm.FirewallText));
            _host.Run(() => win.ShowSection("phone"));
            if (expected.Length > 0) Assert.True(System.Threading.SpinWait.SpinUntil(() => { _host.Settle(); return _host.Run(() => vm.FirewallText.Length > 0); }, TimeSpan.FromSeconds(5)));
            if (opened) System.Threading.SpinWait.SpinUntil(() => { _host.Render(win, "parametres-telephone-aide", 1000, 1000); return false; }, TimeSpan.FromMilliseconds(900));   // fin de l'ouverture animée, pour la capture
            _host.Render(win, $"parametres-telephone-pare-feu-{verdict}-{isPublic}", 1000, 1000);
            if (Loc.Current == Loc.Source) Assert.Contains(expected, _host.Run(() => vm.FirewallText));
            Assert.Equal((opened, opened), _host.Run(() => (vm.FirewallBlocks, vm.HelpIsOpen)));
            Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), _host.Run(() => vm.OtherFirewallText));
            Assert.Empty(_host.Bindings.Messages);

            _host.Run(() => vm.IsEnabled = false);
            Assert.True(System.Threading.SpinWait.SpinUntil(() => { _host.Settle(); return _host.Run(() => vm.FirewallText.Length == 0 && !vm.FirewallBlocks); }, TimeSpan.FromSeconds(5)));   // éteinte : plus rien à dire
        }
        finally
        {
            pc.Report = FirewallReport.Unknown;
            _host.Run(() => { win.Close(); _host.Document.UpdateSettings(c => (c.RemoteEnabled, c.RemotePort) = (false, 0)); });
            _host.Reset();
        }
    }
}
