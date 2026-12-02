using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// Retour visuel au doigt (AUDIT-3 1.1) : la touche montre l'état « appuyé » dès la pose du doigt, et le perd quand le doigt glisse, balaie,
/// se relève ou déclenche un appui long. Vraie fenêtre du deck hors écran, gestes rejoués par <see cref="MainWindow.HandleTouch"/>.
/// </summary>
[Collection("ui")]
public class TouchFeedbackTests
{
    readonly WpfHost _host;
    public TouchFeedbackTests(WpfHost host) => _host = host;

    const int Down = 0x0246, Update = 0x0245, Up = 0x0247;

    static DeckButton Btn(string label) => new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };

    static DeckConfig Config() => new()
    {
        Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P", Theme = "dark", Fullscreen = false, LiftDragDisabled = true,
        Profiles = { new DeckProfile { Name = "P", Columns = 3, Rows = 2, Pages =
        {
            new DeckPage { Name = "A", Buttons = { Btn("Un"), Btn("Deux") } },
            new DeckPage { Name = "B", Buttons = { Btn("Trois") } },
        } } },
    };

    MainWindow Show()
    {
        _host.Reset(Config());
        var win = _host.Run(() =>
        {
            var w = new MainWindow(_host.Services) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000, Width = 1100, Height = 650, ShowInTaskbar = false };
            w.PointerInContact = _ => true;
            w.Show();
            return w;
        });
        _host.Settle();
        return win;
    }

    static (ButtonBase Button, Point Center) Key(MainWindow win, string label)
    {
        var button = WpfHost.Descendants<ButtonBase>(win).First(e => e.DataContext is DeckTileViewModel t && t.Label == label && e.ActualWidth > 20);
        return (button, button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2)));
    }

    [Fact]
    public void TheKeyShowsItsPressedStateAsSoonAsTheFingerLandsAndLosesItOnRelease()
    {
        var win = Show();
        try
        {
            _host.Run(() =>
            {
                var (button, c) = Key(win, "Un");
                win.HandleTouch(Down, 3, (int)c.X, (int)c.Y, true, 0);
                Assert.True(Behaviors.TouchPress.GetIsPressed(button));     // avant toute action : la touche réagit à la pose du doigt
                Assert.Same(button, win.PressedButton);
                win.HandleTouch(Up, 3, (int)c.X, (int)c.Y, false, 60);
                Assert.False(Behaviors.TouchPress.GetIsPressed(button));
                Assert.Null(win.PressedButton);
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void AFingerThatSlidesOrSwipesNoLongerShowsThePressedState()
    {
        var win = Show();
        try
        {
            _host.Run(() =>
            {
                var (button, c) = Key(win, "Un");
                double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
                win.HandleTouch(Down, 4, (int)c.X, (int)c.Y, true, 0);
                win.HandleTouch(Update, 4, (int)c.X, (int)(c.Y + 30 * dpi), true, 20);   // glissé vertical : ni appui ni balayage
                Assert.False(Behaviors.TouchPress.GetIsPressed(button));
                win.HandleTouch(Up, 4, (int)c.X, (int)(c.Y + 30 * dpi), false, 40);

                win.HandleTouch(Down, 5, (int)c.X, (int)c.Y, true, 100);
                for (int i = 1; i <= 4; i++) win.HandleTouch(Update, 5, (int)c.X - (int)(i * 40 * dpi), (int)c.Y, true, 100 + i * 15);
                Assert.False(Behaviors.TouchPress.GetIsPressed(button));          // balayage reconnu
                win.HandleTouch(Up, 5, (int)c.X - (int)(160 * dpi), (int)c.Y, false, 180);
                Assert.Null(win.PressedButton);
            });
        }
        finally { _host.Run(win.Close); }
    }

    [Fact]
    public void ResettingTheTouchTrackingClearsThePressedState()
    {
        var win = Show();
        try
        {
            _host.Run(() =>
            {
                var (button, c) = Key(win, "Deux");
                win.HandleTouch(Down, 6, (int)c.X, (int)c.Y, true, 0);
                Assert.True(Behaviors.TouchPress.GetIsPressed(button));
                win.ResetTouchTracking();                                          // passage en édition, toucher annulé par Windows
                Assert.False(Behaviors.TouchPress.GetIsPressed(button));
            });
        }
        finally { _host.Run(win.Close); }
    }
}
