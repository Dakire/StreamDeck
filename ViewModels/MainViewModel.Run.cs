using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using StreamDak.Actions;

namespace StreamDak.ViewModels;

/// <summary>Exécution d'une touche et retour visuel, aspect des touches, valeurs vivantes (intégrations, horloges, minuteurs).</summary>
public partial class MainViewModel
{
    /// <summary>Délai avant d'afficher l'indicateur « en cours » : une action instantanée ne clignote pas.</summary>
    public static readonly TimeSpan RunningDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>Second appui ignoré sur la même touche pendant ce délai (rebond du doigt, double clic involontaire sur une bascule).</summary>
    public const int RepeatGuardMs = 150;

    /// <summary>
    /// Une macro en cours ne s'arrête par un nouvel appui qu'après ce délai sans appui sur sa touche. Bien plus long qu'un double appui (500 ms sous Windows) :
    /// deux ou trois appuis rapprochés ne l'arrêtent jamais.
    /// </summary>
    public const int StopGuardMs = 1000;

    /// <summary>Macro en cours, lancée par sa touche, le téléphone ou son raccourci global.</summary>
    sealed class MacroRun
    {
        public CancellationTokenSource Stop { get; } = new();
        /// <summary>Dernier appui sur la touche (ms), ignorés compris.</summary>
        public long LastPress { get; set; } = Environment.TickCount64;
        /// <summary>true dès que l'exécution dure assez pour montrer l'anneau.</summary>
        public bool IsShown { get; set; }
        /// <summary>true quand le signe d'arrêt est affiché : le prochain appui arrête la macro.</summary>
        public bool CanStop { get; set; }
    }

    /// <summary>
    /// Macros en cours, par bouton et non par tuile : une macro qui change de page reste arrêtable quand on revient à sa touche. Lu et écrit sur le thread d'interface.
    /// </summary>
    readonly Dictionary<DeckButton, MacroRun> _macros = new(ReferenceEqualityComparer.Instance);

    /// <summary>Appui sur la touche d'une macro en cours : l'arrête si le signe d'arrêt est affiché, sinon ignoré (double appui).</summary>
    static void PressRunningMacro(DeckButton def, MacroRun run)
    {
        run.LastPress = Environment.TickCount64;
        Log.Info($"Bouton « {def.Label} » : {(run.CanStop ? "macro arrêtée par un second appui" : "appui ignoré (macro en cours)")}");
        if (run.CanStop) run.Stop.Cancel();
    }

    /// <summary>Exécute une macro arrêtable. <paramref name="steps"/> : les étapes à exécuter (celles de l'état affiché d'une bascule).</summary>
    async Task<(ActionResult Result, bool Stopped)> RunMacroAsync(DeckButton def, DeckButton steps)
    {
        var macro = _macros[def] = new MacroRun();
        try
        {
            var run = _engine.RunAsync(steps, this, macro.Stop.Token);
            _ = ShowMacroAsync(def, macro, run);
            var result = await run;
            // Un échec survenu pendant l'arrêt demandé (requête coupée) n'est pas à signaler
            return (result, macro.Stop.IsCancellationRequested && !result.Ok);
        }
        finally
        {
            _macros.Remove(def);
            macro.Stop.Dispose();
            foreach (var t in TilesOf(def)) { t.CanStop = false; if (t.IsRunning) t.RunState = TileRunState.Idle; UpdateFace(t); }
        }
    }

    /// <summary>Anneau après <see cref="RunningDelay"/>, puis signe d'arrêt après <see cref="StopGuardMs"/> sans appui.</summary>
    async Task ShowMacroAsync(DeckButton def, MacroRun macro, Task run)
    {
        if (await Task.WhenAny(run, Task.Delay(RunningDelay)) == run) return;
        macro.IsShown = true;
        foreach (var t in TilesOf(def)) UpdateFace(t);
        while (macro.LastPress + StopGuardMs - Environment.TickCount64 is > 0 and var left)
            if (await Task.WhenAny(run, Task.Delay((int)left)) == run) return;
        if (run.IsCompleted) return;
        macro.CanStop = true;
        foreach (var t in TilesOf(def)) UpdateFace(t);
    }

    /// <summary>Touches affichées de ce bouton.</summary>
    List<DeckTileViewModel> TilesOf(DeckButton def) => Tiles.OfType<DeckTileViewModel>().Where(t => ReferenceEquals(t.Button, def)).ToList();

    /// <summary>
    /// Exécute le bouton et affiche son état sur la tuile : en cours (si l'action dure), réussi ou en erreur. Un second appui pendant l'exécution, ou moins
    /// de <see cref="RepeatGuardMs"/> ms après le premier, est ignoré : une bascule (micro Discord, coupure Sonar) ne s'inverse jamais deux fois par accident.
    /// Seule exception : une macro (<see cref="StepRepeat.IsMacro"/>) qui dure s'arrête par un nouvel appui, une fois le signe d'arrêt affiché.
    /// <paramref name="finished"/> : appelé dès que les actions sont finies, avant le retour visuel.
    /// </summary>
    public async Task RunTileAsync(DeckTileViewModel tile, Action? finished = null)
    {
        var def = tile.Button!;
        long now = Environment.TickCount64;
        if (_macros.TryGetValue(def, out var running)) { PressRunningMacro(def, running); return; }
        if (tile.InFlight || now - tile.LastRunTick < RepeatGuardMs)
        {
            Log.Info($"Bouton « {def.Label} » : appui ignoré ({(tile.InFlight ? "exécution en cours" : "rebond")})");
            return;
        }
        tile.InFlight = true;
        tile.LastRunTick = now;
        ActionResult result;
        bool stopped = false;
        try
        {
            // Bascule : les actions de l'état affiché ; sans source suivie, un appui réussi passe à l'autre état (mémorisé hors de config.json)
            bool alternate = def.States != null && IsAlternate(def);
            var effective = ToggleStates.Effective(def, alternate);
            if (StepRepeat.IsMacro(effective)) (result, stopped) = await RunMacroAsync(def, effective);
            else
            {
                var run = _engine.RunAsync(effective, this);
                if (await Task.WhenAny(run, Task.Delay(RunningDelay)) != run) tile.RunState = TileRunState.Running;
                result = await run;
            }
        }
        finally { tile.InFlight = false; tile.CanStop = false; finished?.Invoke(); }
        if (result is { Ok: true, NothingRan: false } && def.States is { Source: null } toggle) _toggles.Set(toggle.Id, !_toggles.Get(toggle.Id));
        UpdateFace(tile);          // un minuteur vient peut-être de démarrer ou de s'arrêter
        UpdateLiveTimer();
        if (!stopped && result.Outcome == ActionOutcome.Cancelled) { tile.RunState = TileRunState.Idle; return; }
        // Aucune condition remplie : ni coche ni « action réussie », rien n'a été fait
        if (result.NothingRan) { tile.RunState = TileRunState.Idle; SetStatus(result.Message, error: false); return; }

        var state = stopped ? TileRunState.Stopped : result.Ok ? TileRunState.Success : TileRunState.Error;
        tile.RunState = state;
        if (stopped) SetStatus(StoppedText(def), error: false);
        else if (!result.Ok)
        {
            var step = def.Actions.Count > 1 ? Loc.F($" (étape {result.Step + 1})") : "";
            // Récupérable : « Modifier » ouvre le bouton pour corriger ses réglages (programme, adresse, raccourci…)
            Action? fix = TryGetSlot(tile, out var place, out var index) ? () => StartEditing(place, index) : null;
            SetStatus(Loc.F($"{def.Label + step} : {result.Message}"), actionText: fix == null ? null : Loc.T("Modifier"), action: fix);
            Log.Warn($"Bouton « {def.Label} »{step} : {result.Outcome} — {result.Message}");
        }
        else if (result.Message != null) SetStatus(result.Message, error: false);
        else Announce(Loc.F($"{def.Label} : action réussie"));

        await Task.Delay(result.Ok ? 600 : stopped ? 1000 : 1800);
        if (tile.RunState == state) tile.RunState = TileRunState.Idle;
    }

    static string StoppedText(DeckButton def) => Loc.F($"{def.Label} : macro arrêtée");

    /// <summary>true si cette bascule est dans son état B (source suivie, ou état mémorisé).</summary>
    bool IsAlternate(DeckButton def) => ToggleStates.IsAlternate(def, _integrations.GetValue, _toggles);

    void UpdateFace(DeckTileViewModel tile)
    {
        var shownDef = tile.Button;
        if (shownDef == null) return;
        bool? toggle = shownDef.States != null ? IsAlternate(shownDef) : null;
        var def = toggle == true ? ToggleStates.Effective(shownDef, true) : shownDef;   // bascule : l'aspect de l'état B
        var countdowns = _engine.Context.Countdowns;
        var left = countdowns.Remaining(def);
        var state = toggle ?? (def.IsFolder ? null : def.Actions.Select(_integrations.StateOf).FirstOrDefault(s => s != null));
        var badge = _badges.For(def);
        if (_macros.TryGetValue(shownDef, out var macro) && macro.IsShown) { tile.RunState = TileRunState.Running; tile.CanStop = macro.CanStop; }   // y compris une touche recréée au retour sur sa page
        bool unavailable = !def.IsFolder && def.Actions.Any(_integrations.IsUnavailable);
        tile.Face = TileFaceData.From(def, left is { } t ? Countdowns.Format(t) : null, countdowns.Progress(def), _integrations.GetValue, state, badge, unavailable);
        tile.AccessibleName = def.IsFolder ? Loc.F($"Dossier {tile.Face.Label}")
            : unavailable ? Loc.F($"{tile.Face.Label}, indisponible")
            : state is { } on ? $"{tile.Face.Label}, {(on ? Loc.T("actif") : Loc.T("inactif"))}" : tile.Face.Label;
        if (tile.CanStop) tile.AccessibleName += Loc.T(", en cours : un appui l'arrête");
        if (badge != null) tile.AccessibleName += $", {NotificationBadge.Describe(badge)}";
    }

    /// <summary>Les intégrations notifient depuis leurs threads : on regroupe les changements et on redessine sur le thread d'interface.</summary>
    void QueueIntegrationRefresh()
    {
        lock (_refreshGate)
        {
            if (_integrationRefreshPending) return;
            _integrationRefreshPending = true;
        }
        _ui.BeginInvoke(DispatcherPriority.Background, () =>
        {
            lock (_refreshGate) _integrationRefreshPending = false;
            if (_active) RefreshIntegrationTiles();   // deck masqué : les touches sont relues d'un coup au retour
            UpdateTotalUnread();                      // pastille de la barre des tâches : visible même deck réduit
        });
    }

    /// <summary>Relit les touches, widgets et onglets qui montrent une valeur d'intégration.</summary>
    void RefreshIntegrationTiles()
    {
        foreach (var t in Tiles.OfType<DeckTileViewModel>())
            if (t.Button is { IsFolder: false } b && (LabelTemplate.ValueKeys(b.Label).Count > 0 || b.Actions.Any(a => _integrations.Find(a.Type) != null) || _badges.SourceOf(b) != null
                || b.States?.Source != null))
                UpdateFace(t);
        foreach (var agenda in Tiles.OfType<AgendaWidgetViewModel>()) RefreshAgenda(agenda);
        foreach (var meter in Tiles.OfType<SystemMeterWidgetViewModel>()) RefreshSystem(meter);
        // Badges des pages web : les onglets ne sont recréés que si un badge a réellement changé
        if (CurrentProfile.Pages.Any(p => p.IsWeb) && TabBadgeSignature() != _tabBadges) BuildTabs();
    }

    bool IsLive(DeckTileViewModel t) =>
        t.Button is { } b && (LabelTemplate.HasClockTokens(b.Label) || _engine.Context.Countdowns.Remaining(b) != null);

    /// <summary>L'horloge ne tourne que si une tuile visible l'utilise, ou qu'un minuteur est en cours : lancé par l'utilisateur, il sonne à l'heure même deck masqué.</summary>
    void UpdateLiveTimer()
    {
        bool needed = _engine.Context.Countdowns.Any || _active && (Tiles.OfType<DeckTileViewModel>().Any(IsLive) || Tiles.OfType<ClockWidgetViewModel>().Any() || Tiles.OfType<AgendaWidgetViewModel>().Any());
        if (needed && !_liveTimer.IsEnabled) _liveTimer.Start();
        else if (!needed) _liveTimer.Stop();
    }

    /// <summary>Met à jour uniquement les tuiles dynamiques ; une horloge sans secondes n'est redessinée qu'au changement de minute.</summary>
    void RefreshLive()
    {
        _engine.Context.Countdowns.Tick();
        if (!_active) { UpdateLiveTimer(); return; }   // deck masqué : le minuteur sonne, rien n'est redessiné
        var now = DateTime.Now;
        foreach (var clock in Tiles.OfType<ClockWidgetViewModel>()) clock.Update(now);
        var minute = DateTime.Now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        bool newMinute = minute != _lastMinute;
        _lastMinute = minute;
        if (newMinute) foreach (var agenda in Tiles.OfType<AgendaWidgetViewModel>()) RefreshAgenda(agenda);   // un événement commence ou se termine
        foreach (var t in Tiles.OfType<DeckTileViewModel>())
        {
            if (t.Button is not { } b) continue;
            if (_engine.Context.Countdowns.Remaining(b) != null || LabelTemplate.NeedsSeconds(b.Label)
                || (newMinute && LabelTemplate.HasClockTokens(b.Label)))
                UpdateFace(t);
        }
        UpdateLiveTimer();
    }

    /// <summary>Minuteur lancé ou arrêté, peut-être par l'API locale (autre thread) : la touche et l'horloge du deck suivent.</summary>
    void OnCountdownChanged(DeckButton button) => _ui.BeginInvoke(DispatcherPriority.Background, () =>
    {
        foreach (var t in Tiles.OfType<DeckTileViewModel>().Where(t => ReferenceEquals(t.Button, button))) UpdateFace(t);
        UpdateLiveTimer();
    });

    void OnCountdownFinished(DeckButton button)
    {
        var message = Loc.F($"Minuteur terminé : {button.Label.Replace("{timer}", "").Trim()}");
        SetStatus(message, error: false);
        if (!OnScreen) _missedMessage = message;   // le bandeau s'efface seul : il est remontré au retour
        System.Media.SystemSounds.Asterisk.Play();
        foreach (var t in Tiles.OfType<DeckTileViewModel>().Where(t => ReferenceEquals(t.Button, button)))
        {
            UpdateFace(t);
            _ = FlashAsync(t);
        }
    }

    static async Task FlashAsync(DeckTileViewModel tile)
    {
        tile.RunState = TileRunState.Success;
        await Task.Delay(1500);
        if (tile.RunState == TileRunState.Success) tile.RunState = TileRunState.Idle;
    }
}
