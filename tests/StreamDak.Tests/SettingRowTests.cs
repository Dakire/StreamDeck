using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StreamDak.Controls;
using Wpf.Ui.Controls;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Lignes de réglage des paramètres (ADR 0046) et icônes que la bibliothèque sait dessiner.</summary>
[Collection("ui")]
public class SettingRowTests
{
    readonly WpfHost _host;
    public SettingRowTests(WpfHost host) => _host = host;

    [Fact]
    public void TouchingTheRowTogglesItsSwitchUnlessItIsDisabled() => _host.Run(() =>
    {
        var toggle = new ToggleSwitch();
        var row = new SettingRow { Title = "Plein écran", Description = "Tout l'écran.", Content = toggle };
        Assert.True(row.Toggle());
        Assert.True(toggle.IsChecked);
        Assert.True(row.Toggle());
        Assert.False(toggle.IsChecked);
        toggle.IsEnabled = false;
        Assert.False(row.Toggle());
        Assert.False(toggle.IsChecked);
        Assert.False(new SettingRow { Content = new ComboBox() }.Toggle());
    });

    [Fact]
    public void TheControlTakesTheNameAndHelpOfTheRowButKeepsItsOwn() => _host.Run(() =>
    {
        var toggle = new ToggleSwitch();
        var row = new SettingRow { Content = toggle, Title = "Plein écran", Description = "Avant" };
        row.Description = "Après";
        Assert.Equal("Plein écran", AutomationProperties.GetName(toggle));
        Assert.Equal("Après", AutomationProperties.GetHelpText(toggle));

        var named = new ToggleSwitch();
        AutomationProperties.SetName(named, "Nom choisi");
        _ = new SettingRow { Title = "Autre", Content = named };
        Assert.Equal("Nom choisi", AutomationProperties.GetName(named));
    });

    [Theory]
    [InlineData(1000, false)]
    [InlineData(720, true)]
    public void ANarrowWindowPutsTheListUnderTheText(int width, bool stacked)
    {
        _host.Reset();
        var win = _host.Run(() => { var w = new SettingsWindow(_host.Services); w.ShowSection("deck"); return w; });
        try
        {
            _host.Render(win, $"parametres-ecran-{width}", width, 860);
            _host.Settle();
            _host.Render(win, $"parametres-ecran-{width}", width, 860);
            _host.Run(() =>
            {
                var row = WpfHost.Descendants<SettingRow>((FrameworkElement)win.Content).First(r => r.Title == "Écran du deck");
                Assert.Equal(stacked, row.IsStacked);
                foreach (var r in WpfHost.Descendants<SettingRow>((FrameworkElement)win.Content).Where(r => r.IsVisible || r.ActualHeight > 0))
                {
                    var control = (FrameworkElement)r.Content;
                    var right = control.TransformToAncestor(r).Transform(new Point(control.ActualWidth, 0)).X;
                    Assert.True(right <= r.ActualWidth, $"{r.Title} déborde");
                }
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void EveryIconOfTheSettingsCanBeDrawn()
    {
        _host.Reset();
        var win = _host.Run(() => SettingsNavigationTests.WithEverySection(new SettingsWindow(_host.Services)));
        try
        {
            _host.Render(win, "parametres-tout", 1000, 860);
            _host.Run(() => Assert.All(WpfHost.Descendants<SymbolIcon>((FrameworkElement)win.Content).Where(i => i.Symbol != SymbolRegular.Empty), i => Assert.True(IconCatalog.CanDraw(i.Symbol), i.Symbol.ToString())));
        }
        finally { _host.Run(win.Close); }
    }
}

/// <summary>Icônes au-delà de U+FFFF : WPF-UI affiche une lettre au hasard à leur place.</summary>
public class DrawableIconTests
{
    [Theory]
    [InlineData("Calendar24", SymbolRegular.CalendarLtr24)]        // enregistrée dans des configurations existantes par le catalogue
    [InlineData("NextFrame24", SymbolRegular.Next24)]
    [InlineData("TableSearch24", SymbolRegular.Apps24)]
    [InlineData("Play24", SymbolRegular.Play24)]
    public void AnIconTheLibraryCannotDrawIsReplaced(string name, SymbolRegular shown)
    {
        Assert.True(IconCatalog.TryResolve(name, out var symbol));
        Assert.Equal(shown, symbol);
        Assert.True(IconCatalog.CanDraw(symbol));
    }

    [Fact]
    public void TheCatalogAndThePickerOnlyOfferIconsThatCanBeDrawn()
    {
        Assert.All(IconCatalog.Picker, s => Assert.True(IconCatalog.CanDraw(s), s.ToString()));
        foreach (var action in ActionCatalog.All)
            if (Enum.TryParse<SymbolRegular>(action.Icon, out var s)) Assert.True(IconCatalog.CanDraw(s), $"{action.Name} : {action.Icon}");
    }
}
