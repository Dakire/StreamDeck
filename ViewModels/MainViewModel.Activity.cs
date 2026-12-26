namespace StreamDak.ViewModels;

/// <summary>Repos du deck : ce qui s'arrête quand personne ne le regarde (fenêtre réduite ou masquée, session verrouillée) et reprend à son retour (ADR 0052).</summary>
public partial class MainViewModel
{
    bool _active = true;
    bool _visible = true, _locked, _watched;
    string? _missedMessage;   // minuteur terminé pendant l'absence

    /// <summary>true si le deck est à jour en permanence (visible sur le PC, ou regardé par un téléphone) ; faux : au repos. Notifié à chaque changement.</summary>
    internal bool IsActive => _active;

    /// <summary>true si quelqu'un peut voir la fenêtre sur le PC.</summary>
    bool OnScreen => _visible && !_locked;

    /// <summary>true tant que la minuterie des horloges et minuteurs est en marche (tests).</summary>
    internal bool LiveTimerRunning => _liveTimer.IsEnabled;

    /// <summary>
    /// Fenêtre réduite ou masquée : plus aucune minuterie ne tourne (horloges, relevés, suivi de l'application au premier plan), sauf un minuteur lancé par
    /// l'utilisateur ; les pages web affichées sont masquées. Au retour, tout est remis à jour d'un coup.
    /// </summary>
    public void SetActive(bool active)
    {
        _visible = active;
        ApplyActivity();
    }

    /// <summary>Session Windows verrouillée : même repos qu'une fenêtre masquée.</summary>
    internal void SetSessionLocked(bool locked)
    {
        _locked = locked;
        ApplyActivity();
    }

    /// <summary>Un téléphone regarde le deck (télécommande) : il reste à jour même réduit ou masqué sur le PC.</summary>
    internal void SetWatched(bool watched)
    {
        _watched = watched;
        ApplyActivity();
    }

    void ApplyActivity()
    {
        UpdateWebSuspension();   // le téléphone ne montre pas les pages web : elles ne suivent que l'écran du PC
        if (OnScreen && _missedMessage is { } missed) { _missedMessage = null; SetStatus(missed, error: false); }
        bool active = OnScreen || _watched;
        if (_active == active) return;
        _active = active;
        _integrations.SetBackground(!active || _doc.Config.EconomyMode);
        _live.SetPaused(!active);
        if (active)
        {
            _appTimer.Start();
            RefreshLive();               // l'heure, les minuteurs et l'agenda ont avancé pendant l'absence
            RefreshIntegrationTiles();
            PollForeground();
        }
        else
        {
            _appTimer.Stop();
            UpdateLiveTimer();
        }
        OnPropertyChanged(nameof(IsActive));
    }
}
