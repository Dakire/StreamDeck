using System.Linq;
using StreamDak.Integrations;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Ordre des intégrations choisi dans les paramètres : tri, enregistrement, compatibilité des anciens fichiers.</summary>
public class IntegrationOrderLogicTests
{
    static readonly string[] Items = { "obs", "hue", "sonar", "discord" };

    [Fact]
    public void WithoutASavedOrderTheOriginalOrderIsKept()
    {
        Assert.Equal(Items, IntegrationOrder.Sort(Items, null, i => i));
        Assert.Equal(Items, IntegrationOrder.Sort(Items, System.Array.Empty<string>(), i => i));
    }

    [Fact]
    public void TheSavedOrderWinsNewItemsFollowInTheirOriginalOrderAndUnknownIdsAreIgnored()
    {
        var sorted = IntegrationOrder.Sort(Items, new[] { "discord", "inconnu", "OBS" }, i => i);

        Assert.Equal(new[] { "discord", "obs", "hue", "sonar" }, sorted);   // « OBS » sans distinction de casse ; hue et sonar gardent leur ordre
    }

    [Fact]
    public void AnOldConfigWithoutTheKeyLoadsAndNeverWritesIt()
    {
        var config = ConfigStore.Parse("""{"Version":2,"Profiles":[{"Name":"P","Pages":[{"Name":"A","Buttons":[]}]}]}""", out _);

        Assert.Null(config.IntegrationOrder);
        Assert.DoesNotContain("IntegrationOrder", System.Text.Json.JsonSerializer.Serialize(config));
    }

    [Fact]
    public void TheNormalizerCleansTheSavedOrder()
    {
        var config = ConfigStore.Parse("""{"Version":2,"IntegrationOrder":["hue"," ","hue","OBS",""],"Profiles":[{"Name":"P","Pages":[{"Name":"A","Buttons":[]}]}]}""", out _);
        Assert.Equal(new[] { "hue", "OBS" }, config.IntegrationOrder);

        var empty = ConfigStore.Parse("""{"Version":2,"IntegrationOrder":[" "],"Profiles":[{"Name":"P","Pages":[{"Name":"A","Buttons":[]}]}]}""", out _);
        Assert.Null(empty.IntegrationOrder);
    }
}

/// <summary>Les cartes des paramètres suivent l'ordre enregistré, et le glisser-déposer l'enregistre (hors historique d'annulation).</summary>
[Collection("ui")]
public class SettingsIntegrationOrderTests
{
    readonly WpfHost _host;
    public SettingsIntegrationOrderTests(WpfHost host) { _host = host; }

    [Fact]
    public void MovingACardKeepsTheNewOrderInTheConfigAndTheNextWindowStartsWithIt()
    {
        _host.Reset();
        var window = _host.Run(() => new SettingsWindow(_host.Services));
        var vm = _host.Run(() => (SettingsViewModel)window.DataContext);
        _host.Run(() =>
        {
            var before = vm.Integrations.Select(c => c.Id).ToList();
            Assert.True(before.Count >= 3);

            vm.MoveIntegration(0, 2);
            var after = vm.Integrations.Select(c => c.Id).ToList();
            Assert.Equal(new[] { before[1], before[2], before[0] }, after.Take(3));
            Assert.Equal(after, _host.Document.Config.IntegrationOrder);

            vm.MoveIntegration(1, 1);        // sur lui-même : rien
            vm.MoveIntegration(-1, 2);       // rang invalide : rien
            vm.MoveIntegration(0, 999);
            Assert.Equal(after, vm.Integrations.Select(c => c.Id).ToList());
        });
        _host.Run(window.Close);
        var next = _host.Run(() => new SettingsWindow(_host.Services));
        try { _host.Run(() => Assert.Equal(_host.Document.Config.IntegrationOrder, ((SettingsViewModel)next.DataContext).Integrations.Select(c => c.Id).ToList())); }
        finally { _host.Run(next.Close); }
    }

    [Fact]
    public void EnabledIntegrationsComeFirstWithoutChangingTheChosenOrder()
    {
        _host.Reset();
        var pc = (SimulatedPcInspector)_host.Services.GetService(typeof(IPcInspector))!;
        pc.Installed.Add("obs");
        pc.Installed.Add("discord");
        var window = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = _host.Run(() => (SettingsViewModel)window.DataContext);
            _host.Run(() =>
            {
                window.ShowSection("integrations");
                Assert.All(vm.Integrations, c => Assert.Equal("", c.GroupTitle));                  // un seul groupe : aucun titre
                var chosen = vm.Integrations.Select(c => c.Id).ToList();
                string second = chosen[1], last = chosen[^1];

                vm.Integrations.Single(c => c.Id == last).IsEnabled = true;
                vm.Integrations.Single(c => c.Id == second).IsEnabled = true;
                Assert.Equal(chosen, vm.Integrations.Select(c => c.Id));                            // rien ne bouge sous le doigt
                window.ShowSection("about");
                window.ShowSection("integrations");
                Assert.Equal(new[] { second, last }.Concat(chosen.Where(id => id != second && id != last)), vm.Integrations.Select(c => c.Id));
                Assert.Equal(new[] { (0, Loc.T("Activées")), (2, Loc.T("Autres intégrations")) }, vm.Integrations.Select((c, i) => (i, c.GroupTitle)).Where(x => x.GroupTitle != ""));
                Assert.Null(_host.Document.Config.IntegrationOrder);

                Assert.False(vm.CanMoveIntegration(1, 2));                                          // une carte reste dans son groupe
                vm.MoveIntegration(1, 2);
                Assert.Null(_host.Document.Config.IntegrationOrder);
                vm.MoveIntegration(3, 2);                                                           // chosen[2] passe avant chosen[0] ; les activées gardent leur place dans l'ordre
                var expected = chosen.ToList();
                expected.Remove(chosen[2]);
                expected.Insert(0, chosen[2]);
                Assert.Equal(expected, _host.Document.Config.IntegrationOrder);
                Assert.Equal(Loc.T("Autres intégrations"), vm.Integrations[2].GroupTitle);
                Assert.Equal("", vm.Integrations[3].GroupTitle);

                foreach (var card in vm.Integrations) card.IsEnabled = false;
                window.ShowSection("about");
                window.ShowSection("integrations");
                Assert.Equal(expected, vm.Integrations.Select(c => c.Id));                          // toutes désactivées : l'ordre choisi revient tel quel
                vm.Integrations.Single(c => c.Id == "discord").IsEnabled = true;
                window.ShowSection("about");
                window.ShowSection("integrations");
            });
            Assert.True(System.Threading.SpinWait.SpinUntil(() => { _host.Settle(); return _host.Run(() => vm.Integrations.Any(c => c.IsInstalled)); }, System.TimeSpan.FromSeconds(5)));
            _host.Run(() =>
            {
                Assert.Equal(new[] { "discord", "obs" }, vm.Integrations.Where(c => c.IsInstalled).Select(c => c.Id).Order());
                Assert.Equal(new[] { "obs" }, vm.Integrations.Where(c => c.ShowInstalled).Select(c => c.Id));
            });
            _host.Render(window, "parametres-integrations-groupes", 1000, 1300);
        }
        finally
        {
            pc.Installed.Clear();
            _host.Run(window.Close);
            _host.Reset();
        }
    }
}
