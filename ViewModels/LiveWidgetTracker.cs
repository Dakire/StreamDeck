using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak.ViewModels;

/// <summary>Tuile de widget qui fait ses propres relevés : à démarrer, à suspendre quand le deck est masqué, à libérer quand elle quitte la grille.</summary>
public interface ILiveWidget : IDisposable
{
    /// <summary>Démarre les relevés (sans effet s'ils tournent déjà ou si la tuile est libérée).</summary>
    void Start();
    /// <summary>Suspend (deck masqué) ou reprend les relevés.</summary>
    void SetPaused(bool paused);
}

/// <summary>
/// Widgets du deck dont les relevés tournent (données, niveaux, mélangeurs) : démarrés à la création, suspendus tant que le deck est masqué, arrêtés dès
/// que leur tuile n'est plus dans la grille. À utiliser depuis le thread d'interface.
/// </summary>
public sealed class LiveWidgetTracker
{
    readonly HashSet<ILiveWidget> _widgets = new();
    bool _paused;

    /// <summary>Nombre de widgets suivis.</summary>
    public int Count => _widgets.Count;

    /// <summary>Suit un nouveau widget et démarre ses relevés, en pause si le deck est masqué. Retourne le widget.</summary>
    public T Track<T>(T widget) where T : ILiveWidget
    {
        _widgets.Add(widget);
        widget.SetPaused(_paused);
        widget.Start();
        return widget;
    }

    /// <summary>Suspend ou reprend tous les relevés ; les widgets créés ensuite suivent le même état.</summary>
    public void SetPaused(bool paused)
    {
        _paused = paused;
        foreach (var widget in _widgets) widget.SetPaused(paused);
    }

    /// <summary>Arrête les relevés des widgets absents de <paramref name="tiles"/> (page changée, widget supprimé, thème changé).</summary>
    public void ReleaseMissing(IEnumerable tiles)
    {
        if (_widgets.Count == 0) return;
        var shown = tiles.OfType<ILiveWidget>().ToHashSet();
        foreach (var gone in _widgets.Where(w => !shown.Contains(w)).ToList())
        {
            gone.Dispose();
            _widgets.Remove(gone);
        }
    }

    /// <summary>Arrête tous les relevés (fenêtre fermée).</summary>
    public void Stop()
    {
        foreach (var widget in _widgets) widget.Dispose();
        _widgets.Clear();
    }
}
