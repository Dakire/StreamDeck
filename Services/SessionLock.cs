using System;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StreamDak;

/// <summary>
/// Session Windows verrouillée ou déconnectée (Win + L, changement d'utilisateur, bureau à distance) : personne ne voit le deck. Le dernier événement l'emporte :
/// un retour, quel qu'il soit, rend toujours le deck actif, pour qu'un événement manquant ne le laisse jamais endormi sous les yeux de l'utilisateur.
/// </summary>
public sealed class SessionLock : IDisposable
{
    readonly Dispatcher? _dispatcher = Application.Current?.Dispatcher;

    /// <summary>S'abonne aux événements de session de Windows.</summary>
    public SessionLock() => SystemEvents.SessionSwitch += OnSessionSwitch;

    /// <summary>true tant que la session est verrouillée ou déconnectée.</summary>
    public bool IsLocked { get; private set; }

    /// <summary><see cref="IsLocked"/> a changé (sur le thread d'interface).</summary>
    public event Action? Changed;

    /// <summary>Ce que l'événement dit de la session : partie, revenue, ou rien (null).</summary>
    internal static bool? LockedBy(SessionSwitchReason reason) => reason switch
    {
        SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff => true,
        SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon => false,
        _ => null,
    };

    // Windows lève l'événement hors du thread d'interface
    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (LockedBy(e.Reason) is not { } locked) return;
        if (_dispatcher != null) _dispatcher.BeginInvoke(() => Set(locked));
        else Set(locked);
    }

    /// <summary>Pose l'état (sur le thread d'interface).</summary>
    internal void Set(bool locked)
    {
        if (IsLocked == locked) return;
        IsLocked = locked;
        Changed?.Invoke();
    }

    /// <summary>Se désabonne de Windows.</summary>
    public void Dispose() => SystemEvents.SessionSwitch -= OnSessionSwitch;
}
