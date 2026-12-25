using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace StreamDak;

/// <summary>
/// Ordre des fenêtres quand « Toujours au premier plan » est désactivé. Windows ramène une fenêtre devant quand elle devient active ; le deck ne le
/// devient jamais (WS_EX_NOACTIVATE), il resterait donc derrière toutes les autres. Il se ramène devant lui-même, sans prendre le focus : au toucher ou
/// au clic, depuis la barre des tâches, à la restauration, au démarrage et sur demande (« Afficher le deck »).
/// </summary>
public partial class MainWindow
{
    const int WM_ACTIVATE = 0x0006, WM_PARENTNOTIFY = 0x0210;
    const uint GW_HWNDPREV = 3, GW_OWNER = 4;
    const int WS_EX_TOPMOST = 0x00000008;

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>Une autre fenêtre recouvre-t-elle celle-ci ? Remplaçable par les tests, qui n'affichent aucune fenêtre.</summary>
    internal static Func<IntPtr, bool> IsCovered = CoveredByAnotherWindow;

    /// <summary>
    /// Messages qui ramènent le deck devant : appui ou clic sur le deck, dans une fenêtre qu'il contient (page web), ou activation demandée par Windows
    /// (barre des tâches, Alt+Tab).
    /// </summary>
    static bool RaisesTheDeck(int msg, IntPtr wParam)
    {
        int low = (int)((long)wParam & 0xFFFF);
        return msg switch
        {
            WM_MOUSEACTIVATE or WM_POINTERDOWN => true,
            WM_ACTIVATE => low != 0,
            WM_PARENTNOTIFY => low is 0x0201 or 0x0204 or 0x0207 or WM_POINTERDOWN,   // bouton gauche, droit, du milieu, ou doigt
            _ => false,
        };
    }

    /// <summary>Ramène le deck devant les autres fenêtres sans l'activer. Sans effet s'il est toujours au premier plan, réduit, ou si rien ne le recouvre.</summary>
    internal void BringInFront()
    {
        var hwnd = Hwnd;
        if (_onTop || hwnd == IntPtr.Zero || WindowState == WindowState.Minimized || !IsCovered(hwnd)) return;
        RaiseWithoutActivating(hwnd);
    }

    /// <summary>
    /// Place la fenêtre au-dessus des fenêtres ordinaires. Windows ignore HWND_TOP quand il vient d'un programme en arrière-plan, et HWND_NOTOPMOST sur une
    /// fenêtre déjà ordinaire : seul le passage bref par « toujours devant » la remonte, et SWP_NOACTIVATE laisse le focus à l'application en cours.
    /// </summary>
    internal static void RaiseWithoutActivating(IntPtr hwnd)
    {
        const uint flags = SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, flags);
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
    }

    /// <summary>Vrai si une fenêtre ordinaire et visible, placée au-dessus, empiète sur celle-ci (les fenêtres du deck et celles « toujours devant » ne comptent pas).</summary>
    static bool CoveredByAnotherWindow(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var own)) return false;
        for (var h = GetWindow(hwnd, GW_HWNDPREV); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDPREV))
        {
            if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) == hwnd || (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0) continue;
            if (GetWindowRect(h, out var r) && r.Left < own.Right && r.Right > own.Left && r.Top < own.Bottom && r.Bottom > own.Top) return true;
        }
        return false;
    }
}
