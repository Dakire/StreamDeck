using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Retours de l'utilisateur sur la 2.0.0 : les pastilles du dock (onglets, réglages) étaient rognées en bas, et la barre du haut se déplaçait depuis le bouton
/// « Réduire » (curseur « déplacer » hérité par les boutons).
/// </summary>
[Collection("ui")]
public class WindowChromeFixTests
{
    readonly WpfHost _host;
    public WindowChromeFixTests(WpfHost host) => _host = host;

    [Theory]
    [InlineData(1600, 900)] [InlineData(1280, 720)] [InlineData(1920, 1080)] [InlineData(2560, 1440)]
    public void TheDockButtonsFitInsideTheDockWithoutBeingClipped(int width, int height)
    {
        _host.Reset();
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            var path = _host.Render(win, $"dock-{width}x{height}", width, height);
            Assert.True(File.Exists(path));
            _host.Run(() =>
            {
                var vm = (MainViewModel)win.DataContext;
                var dock = win.Dock;
                var inner = new Rect(dock.BorderThickness.Left + dock.Padding.Left, dock.BorderThickness.Top + dock.Padding.Top,
                    dock.ActualWidth - dock.BorderThickness.Left - dock.BorderThickness.Right - dock.Padding.Left - dock.Padding.Right,
                    dock.ActualHeight - dock.BorderThickness.Top - dock.BorderThickness.Bottom - dock.Padding.Top - dock.Padding.Bottom);
                Assert.True(win.TabsScroll.ActualHeight >= vm.L.BarH - 0.5, $"bande d'onglets {win.TabsScroll.ActualHeight:0.#} < {vm.L.BarH:0.#}");
                foreach (var b in WpfHost.Descendants<Button>(dock).Where(b => b.Visibility == Visibility.Visible && b.ActualHeight > 0))
                {
                    var r = b.TransformToAncestor(dock).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight));
                    Assert.True(r.Bottom <= inner.Bottom + 0.5, $"{b.GetValue(System.Windows.Automation.AutomationProperties.NameProperty)} : bas {r.Bottom:0.#} > {inner.Bottom:0.#}");
                }
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(1080, 1600)]
    [InlineData(800, 480)]
    [InlineData(480, 800)]
    public void TheGripOfTheTopBarNeverCoversTheProfileOrTheMode(double width, double height)
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Name = width >= 1600 ? "Jeux" : "Montage et diffusion";       // un nom long pousse les pastilles vers le milieu
        _host.Reset(cfg);
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, $"barre-du-haut-{width}", width, height);
            _host.Run(() =>
            {
                Rect Bounds(FrameworkElement e) => e.TransformToAncestor(win.DragBar).TransformBounds(new Rect(e.RenderSize));
                var grip = Bounds(win.BarGrip);
                var minimize = Bounds(WpfHost.Descendants<Button>(win.DragBar).First(b => (string)b.GetValue(System.Windows.Automation.AutomationProperties.NameProperty) == "Réduire"));
                var close = Bounds(WpfHost.Descendants<Button>(win.DragBar).First(b => (string)b.GetValue(System.Windows.Automation.AutomationProperties.NameProperty) == "Fermer StreamDak"));
                Assert.True(close.Right <= width + 0.5, $"Fermer sort de la fenêtre : {close.Right:0}");
                if (width == 1600) Assert.Equal(width / 2, grip.Left + grip.Width / 2, 8.0);           // assez de place : centrée (aux marges de la barre près)
                if (width >= 1080)
                {
                    var last = WpfHost.Descendants<Border>(win.BarStart).Where(b => b.Style == win.FindResource("TopPill") && b.ActualWidth > 0).Select(Bounds).Max(r => r.Right);
                    Assert.True(grip.Width > 0 && last <= grip.Left, $"pastille jusqu'à {last:0}, poignée à {grip.Left:0}");
                }
                if (grip.Width > 0) Assert.True(grip.Right <= minimize.Left, $"poignée jusqu'à {grip.Right:0}, Réduire à {minimize.Left:0}");
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void APressOnATopBarButtonNeverMovesTheWindowAndButtonsShowAHand()
    {
        _host.Reset();
        var win = _host.Run(() => new MainWindow(_host.Services));
        try
        {
            _host.Render(win, "barre-du-haut", 1600, 900);
            _host.Run(() =>
            {
                var buttons = WpfHost.Descendants<Button>(win.DragBar).Where(b => b.Visibility == Visibility.Visible && b.ActualWidth > 0).ToList();
                Assert.NotEmpty(buttons);
                foreach (var b in buttons)
                {
                    var center = b.TransformToAncestor(win.DragBar).Transform(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
                    Assert.False(win.PressStartsDrag(center), "appui sur un bouton");
                }
                var minimize = buttons.First(b => (string)b.GetValue(System.Windows.Automation.AutomationProperties.NameProperty) == "Réduire");
                Assert.Equal(Cursors.Hand, minimize.Cursor);
                minimize.IsEnabled = false;                                                     // désactivé : toujours pas de déplacement
                var c = minimize.TransformToAncestor(win.DragBar).Transform(new Point(minimize.ActualWidth / 2, minimize.ActualHeight / 2));
                Assert.False(win.PressStartsDrag(c));
                var grip = win.BarGrip.TransformToAncestor(win.DragBar).Transform(new Point(win.BarGrip.ActualWidth / 2, win.BarGrip.ActualHeight / 2));
                Assert.True(win.PressStartsDrag(grip));                                        // la poignée déplace toujours
            });
        }
        finally { _host.Run(win.Close); }
    }
}
