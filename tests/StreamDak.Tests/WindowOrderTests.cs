using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Xunit;

namespace StreamDak.Tests;

/// <summary>
/// « Toujours au premier plan » désactivé : le deck, qui ne devient jamais actif, restait derrière toutes les autres fenêtres. Il se ramène devant lui-même.
/// Les fenêtres de ces tests existent pour Windows (elles ont un rang) mais ne sont jamais affichées.
/// </summary>
[Collection("ui")]
public class WindowOrderTests
{
    const int WM_ACTIVATE = 0x0006, WM_MOUSEACTIVATE = 0x0021, WM_POINTERDOWN = 0x0246, WM_MOUSEMOVE = 0x0200, WM_PARENTNOTIFY = 0x0210;

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);

    readonly WpfHost _host;
    public WindowOrderTests(WpfHost host) => _host = host;

    static bool IsAbove(IntPtr window, IntPtr other)
    {
        for (var h = GetWindow(other, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == window) return true;
        return false;
    }

    /// <summary>Deck jamais affiché, avec une autre fenêtre créée après lui, donc placée devant ; <paramref name="covered"/> : le deck se croit recouvert.</summary>
    void WithCoveredDeck(bool onTop, bool covered, Action<MainWindow, IntPtr, IntPtr> check)
    {
        var cfg = ConfigStore.DefaultConfig();
        cfg.AlwaysOnTop = onTop;
        cfg.Fullscreen = false;
        _host.Reset(cfg);
        _host.Run(() =>
        {
            var before = MainWindow.IsCovered;
            var win = new MainWindow(_host.Services);
            HwndSource? other = null;
            try
            {
                MainWindow.IsCovered = _ => covered;
                var deck = new WindowInteropHelper(win).EnsureHandle();
                other = new HwndSource(new HwndSourceParameters("autre", 10, 10) { WindowStyle = unchecked((int)0x80000000) });
                MainWindow.RaiseWithoutActivating(other.Handle);
                check(win, deck, other.Handle);
            }
            finally
            {
                MainWindow.IsCovered = before;
                other?.Dispose();
                win.Close();
            }
        });
    }

    static void Send(IntPtr deck, int msg, int wParam = 0)
    {
        bool handled = false;
        MainWindow.WndProc(deck, msg, new IntPtr(wParam), IntPtr.Zero, ref handled);
    }

    public static IEnumerable<object[]> Gestures() => [[WM_MOUSEACTIVATE, 0], [WM_POINTERDOWN, 7], [WM_ACTIVATE, 1], [WM_ACTIVATE, 2], [WM_PARENTNOTIFY, 0x0201], [WM_PARENTNOTIFY, 0x0246]];

    [Theory]
    [MemberData(nameof(Gestures))]
    public void TouchingOrChoosingTheDeckBringsItInFrontWithoutTheFocus(int msg, int wParam) => WithCoveredDeck(onTop: false, covered: true, (win, deck, other) =>
    {
        Assert.True(IsAbove(other, deck));
        Send(deck, msg, wParam);
        Assert.True(IsAbove(deck, other));
        Assert.NotEqual(deck, GetForegroundWindow());
        Assert.False(win.Topmost);
        Assert.Equal(0, GetWindowLong(deck, -20) & 0x00000008);        // redevenue une fenêtre ordinaire : les autres peuvent la recouvrir
        Assert.NotEqual(0, GetWindowLong(deck, -20) & 0x08000000);     // WS_EX_NOACTIVATE intact
    });

    [Theory]
    [InlineData(WM_ACTIVATE)]      // wParam 0 : le deck perd l'activation
    [InlineData(WM_MOUSEMOVE)]     // un simple survol
    [InlineData(WM_PARENTNOTIFY)]  // création ou destruction d'une fenêtre contenue
    public void OtherMessagesLeaveTheOrderAlone(int msg) => WithCoveredDeck(onTop: false, covered: true, (_, deck, other) =>
    {
        Send(deck, msg);
        Assert.True(IsAbove(other, deck));
    });

    [Fact]
    public void AnUncoveredDeckIsNotMoved() => WithCoveredDeck(onTop: false, covered: false, (_, deck, other) =>
    {
        Send(deck, WM_MOUSEACTIVATE);
        Assert.True(IsAbove(other, deck));
    });

    [Fact]
    public void ADeckAlwaysOnTopStaysOnTop() => WithCoveredDeck(onTop: true, covered: true, (win, deck, other) =>
    {
        Send(deck, WM_MOUSEACTIVATE);
        Assert.True(win.Topmost);
        Assert.NotEqual(0, GetWindowLong(deck, -20) & 0x00000008);
        Assert.True(IsAbove(deck, other));
    });

    [Fact]
    public void AMinimizedDeckStaysMinimized() => WithCoveredDeck(onTop: false, covered: true, (win, deck, other) =>
    {
        win.WindowState = WindowState.Minimized;
        win.BringInFront();
        Assert.Equal(WindowState.Minimized, win.WindowState);
        Assert.True(IsAbove(other, deck));
    });
}
