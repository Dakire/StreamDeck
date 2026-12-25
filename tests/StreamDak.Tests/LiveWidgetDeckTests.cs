using System.Collections.Generic;
using System.Linq;
using StreamDak.Audio;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Relevés des widgets d'un deck (données, niveau, mélangeur) : en pause quand il est masqué, arrêtés quand la page change ou que la fenêtre se ferme.</summary>
[Collection("ui")]
public class LiveWidgetDeckTests
{
    readonly WpfHost _host;
    public LiveWidgetDeckTests(WpfHost host) => _host = host;

    static DeckButton Widget(string id, string? option = null, string? value = null) => new()
    {
        Label = id, Widget = id, ColSpan = 1, RowSpan = 1, WidgetOptions = option == null ? null : new Dictionary<string, string> { [option] = value! },
    };

    MainViewModel NewDeck()
    {
        _host.Reset(new DeckConfig
        {
            Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark",
            Profiles =
            {
                new DeckProfile
                {
                    Name = "P", Columns = 4, Rows = 2,
                    Pages =
                    {
                        new DeckPage { Name = "A", Buttons = { Widget("counter"), Widget(WidgetTypes.Level, LevelOptions.Source, "windows:output"), Widget(WidgetTypes.Mixer, LevelOptions.Sources, "windows:output,windows:input") } },
                        new DeckPage { Name = "B", Buttons = { new DeckButton { Label = "Sur B" } } },
                    },
                },
            },
        });
        var vm = _host.Run(() => { var v = _host.Create<MainViewModel>(new FakeDeckShell(), new FakeAppWindows()); v.Resize(1600, 900); return v; });
        _host.Settle();
        return vm;
    }

    /// <summary>Les trois sortes de widgets affichées, lignes du mélangeur comprises.</summary>
    static (DataWidgetViewModel Data, LevelWidgetViewModel[] Levels) Shown(MainViewModel vm)
    {
        var mixer = vm.Tiles.OfType<MixerWidgetViewModel>().Single();
        Assert.NotEmpty(mixer.Channels);
        return (vm.Tiles.OfType<DataWidgetViewModel>().Single(), vm.Tiles.OfType<LevelWidgetViewModel>().Concat(mixer.Channels).ToArray());
    }

    static void AssertPaused(MainViewModel vm, bool paused)
    {
        var (data, levels) = Shown(vm);
        Assert.Equal(paused, data.IsPaused);
        Assert.All(levels, l => Assert.Equal(paused, l.IsPaused));
    }

    [Fact]
    public void EveryKindOfWidgetIsPausedWhileTheDeckIsHiddenEvenWhenCreatedMeanwhile()
    {
        var vm = NewDeck();
        _host.Run(() =>
        {
            AssertPaused(vm, false);
            vm.SetActive(false);
            AssertPaused(vm, true);

            var before = Shown(vm);
            ((StreamDak.Actions.INavigator)vm).GoToPage("B");
            ((StreamDak.Actions.INavigator)vm).GoToPage("A");                       // tuiles recréées pendant l'absence
            Assert.NotSame(before.Data, Shown(vm).Data);
            AssertPaused(vm, true);

            vm.SetActive(true);
            AssertPaused(vm, false);
            vm.StopWidgets();
        });
    }

    [Fact]
    public void EveryKindOfWidgetStopsWhenItsPageIsLeftAndWhenTheWindowCloses()
    {
        var vm = NewDeck();
        _host.Run(() =>
        {
            var left = Shown(vm);
            Assert.False(left.Data.IsStopped);
            Assert.All(left.Levels, l => Assert.False(l.IsStopped));
            ((StreamDak.Actions.INavigator)vm).GoToPage("B");
            Assert.True(left.Data.IsStopped);
            Assert.All(left.Levels, l => Assert.True(l.IsStopped));

            ((StreamDak.Actions.INavigator)vm).GoToPage("A");
            var last = Shown(vm);
            Assert.False(last.Data.IsStopped);
            vm.StopWidgets();
            Assert.True(last.Data.IsStopped);
            Assert.All(last.Levels, l => Assert.True(l.IsStopped));
        });
    }
}
