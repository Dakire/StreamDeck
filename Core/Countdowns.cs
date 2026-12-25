using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>
/// Comptes à rebours des boutons « minuteur ». État d'exécution uniquement : rien n'est enregistré dans la configuration,
/// et un rechargement de config (nouveaux objets bouton) les abandonne. Utilisable depuis tous les threads (l'API locale lance des minuteurs hors du thread d'interface) ;
/// <see cref="Finished"/> est levé par le thread qui appelle <see cref="Tick"/>.
/// </summary>
public sealed class Countdowns
{
    readonly Func<DateTime> _now;
    readonly object _gate = new();
    readonly Dictionary<DeckButton, (DateTime End, TimeSpan Duration)> _ends = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<DeckButton, DateTime> _stopwatches = new(ReferenceEqualityComparer.Instance);   // chronomètres : heure de départ

    /// <summary>Un compte à rebours vient d'arriver à zéro (signalé par <see cref="Tick"/>).</summary>
    public event Action<DeckButton>? Finished;

    /// <summary>
    /// Un minuteur ou un chronomètre vient de démarrer ou d'être arrêté, sur le thread de l'appelant : le deck démarre alors son horloge.
    /// Sans ce signal, un minuteur lancé par l'API locale ne sonnait jamais si rien d'autre ne faisait tourner l'horloge.
    /// </summary>
    public event Action<DeckButton>? Changed;

    /// <summary>Aucun minuteur en cours.</summary>
    /// <param name="now">Horloge (UTC) ; remplaçable dans les tests.</param>
    public Countdowns(Func<DateTime>? now = null) { _now = now ?? (() => DateTime.UtcNow); }

    /// <summary>true si au moins un minuteur tourne (le deck rafraîchit alors l'affichage chaque seconde).</summary>
    public bool Any { get { lock (_gate) return _ends.Count > 0 || _stopwatches.Count > 0; } }

    /// <summary>Démarre le compte à rebours de ce bouton, ou l'arrête s'il tourne. Retourne true s'il vient de démarrer.</summary>
    public bool Toggle(DeckButton button, TimeSpan duration)
    {
        bool started;
        lock (_gate)
        {
            started = !_ends.Remove(button);
            if (started) _ends[button] = (_now() + duration, duration);
        }
        Changed?.Invoke(button);   // hors du verrou, comme Finished
        return started;
    }

    /// <summary>
    /// Démarre le chronomètre du bouton (temps écoulé affiché sur la touche), ou l'arrête s'il tourne. Retourne true s'il vient de démarrer ;
    /// <paramref name="elapsed"/> : temps mesuré à l'arrêt.
    /// </summary>
    public bool ToggleStopwatch(DeckButton button, out TimeSpan elapsed)
    {
        elapsed = TimeSpan.Zero;
        bool started;
        lock (_gate)
        {
            started = !_stopwatches.Remove(button, out var start);
            if (started) _stopwatches[button] = _now(); else elapsed = _now() - start;
        }
        Changed?.Invoke(button);
        return started;
    }

    /// <summary>Arrête le minuteur ou le chronomètre du bouton, s'il tourne.</summary>
    public void Stop(DeckButton button)
    {
        lock (_gate)
        {
            _ends.Remove(button);
            _stopwatches.Remove(button);
        }
    }

    /// <summary>
    /// Temps restant d'un minuteur (arrondi à la seconde supérieure), temps écoulé d'un chronomètre (à la seconde inférieure), ou null si le bouton n'a
    /// rien en cours.
    /// </summary>
    public TimeSpan? Remaining(DeckButton button)
    {
        (DateTime End, TimeSpan Duration) t;
        lock (_gate)
        {
            if (_stopwatches.TryGetValue(button, out var start))
            {
                var up = _now() - start;
                return TimeSpan.FromSeconds(Math.Floor(Math.Max(0, up.TotalSeconds)));
            }
            if (!_ends.TryGetValue(button, out t)) return null;
        }
        var left = t.End - _now();
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds));
    }

    /// <summary>Part écoulée (0 à 1) du minuteur de ce bouton, ou null s'il n'en a pas.</summary>
    public double? Progress(DeckButton button)
    {
        (DateTime End, TimeSpan Duration) t;
        lock (_gate) if (!_ends.TryGetValue(button, out t) || t.Duration <= TimeSpan.Zero) return null;
        var left = (t.End - _now()).TotalSeconds;
        return Math.Clamp(1 - left / t.Duration.TotalSeconds, 0, 1);
    }

    /// <summary>Signale et retire les comptes à rebours arrivés à zéro.</summary>
    public void Tick()
    {
        var now = _now();
        List<DeckButton> over;
        lock (_gate)
        {
            over = _ends.Where(kv => kv.Value.End <= now).Select(kv => kv.Key).ToList();
            foreach (var b in over) _ends.Remove(b);
        }
        foreach (var b in over) Finished?.Invoke(b);   // hors du verrou : un abonné peut relancer un minuteur
    }

    /// <summary>« 4:05 », « 1:02:03 ».</summary>
    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
