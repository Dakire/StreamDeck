using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using StreamDak.Controls;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Un deck masqué ou réduit n'a plus aucune minuterie qui tourne ; il se remet à jour à son retour.</summary>
[Collection("ui")]
public class HiddenDeckTimerTests
{
    readonly WpfHost _host;
    public HiddenDeckTimerTests(WpfHost host) { _host = host; }

    [Fact]
    public void TheLiveTimerStopsWhileTheDeckIsHiddenAndResumesWhenItReturns()
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Pages[0].Buttons.Clear();
        cfg.Profiles[0].Pages[0].Buttons.Add(new DeckButton { Label = "Heure", Widget = WidgetTypes.Clock, ColSpan = 2, RowSpan = 1 });
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();

        Assert.True(_host.Run(() => vm.LiveTimerRunning));        // une horloge est affichée
        _host.Run(() => vm.SetActive(false));
        Assert.False(_host.Run(() => vm.LiveTimerRunning));
        Assert.False(_host.Run(() => vm.IsActive));

        _host.Run(() => vm.Resize(1500, 900));                    // la grille peut être reconstruite pendant l'absence
        Assert.False(_host.Run(() => vm.LiveTimerRunning));       // sans relancer la minuterie

        _host.Run(() => vm.SetActive(true));
        Assert.True(_host.Run(() => vm.LiveTimerRunning));
    }

    MainViewModel Deck(params DeckButton[] buttons)
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Pages[0].Buttons.Clear();
        cfg.Profiles[0].Pages[0].Buttons.AddRange(buttons);
        _host.Reset(cfg);
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    [Fact]
    public void ALockedSessionRestsTheDeckUnlessAPhoneWatchesIt()
    {
        var vm = Deck(new DeckButton { Label = "Heure", Widget = WidgetTypes.Clock });
        _host.Run(() => vm.SetSessionLocked(true));
        Assert.False(_host.Run(() => vm.IsActive));
        Assert.False(_host.Run(() => vm.LiveTimerRunning));

        _host.Run(() => vm.SetWatched(true));                     // un téléphone regarde : valeurs fraîches
        Assert.True(_host.Run(() => vm.IsActive && vm.LiveTimerRunning));
        _host.Run(() => vm.SetWatched(false));
        Assert.False(_host.Run(() => vm.IsActive));

        _host.Run(() => vm.SetActive(false));                     // réduit pendant le verrouillage, puis déverrouillé : toujours réduit
        _host.Run(() => vm.SetSessionLocked(false));
        Assert.False(_host.Run(() => vm.IsActive));
        _host.Run(() => vm.SetActive(true));
        Assert.True(_host.Run(() => vm.IsActive && vm.LiveTimerRunning));
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, true)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, true)]
    [InlineData(SessionSwitchReason.RemoteDisconnect, true)]
    [InlineData(SessionSwitchReason.SessionUnlock, false)]
    [InlineData(SessionSwitchReason.ConsoleConnect, false)]
    [InlineData(SessionSwitchReason.RemoteConnect, false)]
    [InlineData(SessionSwitchReason.SessionRemoteControl, null)]
    public void WindowsSessionEventsAreRead(SessionSwitchReason reason, bool? locked) => Assert.Equal(locked, SessionLock.LockedBy(reason));

    /// <summary>Un minuteur lancé par l'utilisateur sonne à l'heure deck masqué (avant, il attendait le retour du deck), et son message est remontré au retour.</summary>
    [Fact]
    public void ACountdownFinishesWhileTheDeckIsHidden()
    {
        var button = new DeckButton { Label = "Thé {timer}" };
        var vm = Deck(button);
        var countdowns = _host.Engine.Context.Countdowns;
        using var finished = new ManualResetEventSlim();
        void OnFinished(DeckButton b) { if (ReferenceEquals(b, button)) finished.Set(); }
        countdowns.Finished += OnFinished;
        try
        {
            _host.Run(() => vm.SetActive(false));
            var shown = _host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().First().Button)!;
            button = shown;
            countdowns.Toggle(shown, TimeSpan.FromMilliseconds(300));
            Assert.True(finished.Wait(TimeSpan.FromSeconds(10)));
            _host.Settle();
            Assert.False(_host.Run(() => vm.LiveTimerRunning));   // plus de minuteur : plus aucun réveil
            _host.Run(() => vm.DismissStatusCommand.Execute(null));
            _host.Run(() => vm.SetActive(true));
            Assert.Contains("Thé", _host.Run(() => vm.Status));
        }
        finally { countdowns.Finished -= OnFinished; countdowns.Stop(button); }
    }

    [Fact]
    public void LabelsCatchUpAsSoonAsTheDeckReturns()
    {
        var vm = Deck(new DeckButton { Label = "{time:HH:mm:ss}" });
        string Shown() => _host.Run(() => vm.Tiles.OfType<DeckTileViewModel>().First().Face.Label);
        _host.Run(() => vm.SetActive(false));
        var before = Shown();
        Thread.Sleep(1200);
        _host.Settle();
        Assert.Equal(before, Shown());                            // au repos : plus rien n'est redessiné
        Assert.NotEqual(before, _host.Run(() => { vm.SetActive(true); return vm.Tiles.OfType<DeckTileViewModel>().First().Face.Label; }));   // à jour dans l'appel même
    }

    /// <summary>
    /// Vraie page WebView2 : une fenêtre réduite reste visible pour WPF, la page y gardait ses animations. Elle est maintenant masquée au repos, téléphone ou non, puis remontrée.
    /// </summary>
    [Fact]
    public void AWebPageIsHiddenWithTheDeckAndShownAgainOnReturn()
    {
        using var server = new FakeHttpServer { Handler = _ => (200, "<html xmlns='http://www.w3.org/1999/xhtml'><body>page</body></html>") };
        var cfg = ConfigStore.DefaultConfig();
        cfg.Fullscreen = false;
        cfg.Profiles[0].Pages.Insert(0, new DeckPage { Name = "Web", Kind = PageKinds.Web, Url = $"http://localhost:{server.Port}/" });
        _host.Reset(cfg);
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 900, Height = 600, ShowInTaskbar = false };
            w.Show();
            return w;
        });
        try
        {
            var view = _host.Run(() => WpfHost.Descendants<WebWidgetView>(win).Single());
            Assert.True(SpinWait.SpinUntil(() => { Thread.Sleep(50); return _host.Run(() => view.Frame?.CoreWebView2) != null; }, TimeSpan.FromSeconds(25)), "WebView2 indisponible sur cette machine");
            string State() => _host.Run(() => view.Frame!.CoreWebView2.ExecuteScriptAsync("document.visibilityState")).GetAwaiter().GetResult();
            bool Becomes(string state) => SpinWait.SpinUntil(() => { Thread.Sleep(50); return State() == $"\"{state}\""; }, TimeSpan.FromSeconds(10));
            Assert.True(Becomes("visible"));
            Assert.True(_host.Run(() => view.IsPolling));

            _host.Run(() => win.WindowState = WindowState.Minimized);
            Assert.True(Becomes("hidden"));
            Assert.False(_host.Run(() => view.IsPolling));
            _host.Run(() => win.Deck.SetWatched(true));           // le téléphone n'affiche pas la page : elle reste masquée
            Assert.True(_host.Run(() => win.Deck.IsActive && !view.IsPolling));
            _host.Run(() => win.Deck.SetWatched(false));

            _host.Run(() => win.WindowState = WindowState.Normal);
            Assert.True(Becomes("visible"));
            Assert.True(_host.Run(() => view.IsPolling));
        }
        finally { _host.Run(win.Close); }
    }
}
