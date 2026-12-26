using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak.Hotkeys;

/// <summary>
/// Raccourcis globaux en service : met les enregistrements du système en accord avec la configuration, retrouve le bouton d'un raccourci pressé et garde
/// la raison de chaque refus. N'exécute rien : le deck décide quoi faire d'une pression. À utiliser depuis un seul thread, sauf <see cref="Pressed"/>.
/// </summary>
public sealed class GlobalHotkeyRegistry
{
    readonly IHotkeyService _service;
    readonly Dictionary<int, DeckButton> _buttons = new();
    string _signature = "";

    /// <summary>Raccourcis enregistrés auprès de ce service.</summary>
    public GlobalHotkeyRegistry(IHotkeyService service) => _service = service;

    /// <summary>Un raccourci a été pressé (identifiant, à passer à <see cref="ButtonFor"/>) ; levé sur un thread quelconque.</summary>
    public event Action<int>? Pressed
    {
        add => _service.Pressed += value;
        remove => _service.Pressed -= value;
    }

    /// <summary>Raccourcis refusés (syntaxe, doublon, déjà pris par une autre application) avec la raison.</summary>
    public IReadOnlyList<RejectedHotkey> Rejected { get; private set; } = Array.Empty<RejectedHotkey>();

    /// <summary>Raison du refus du raccourci de ce bouton, ou null s'il est actif (ou absent).</summary>
    public string? ProblemOf(DeckButton button) => Rejected.FirstOrDefault(r => ReferenceEquals(r.Button, button))?.Reason;

    /// <summary>Bouton déclenché par ce raccourci, ou null s'il n'est plus enregistré.</summary>
    public DeckButton? ButtonFor(int id) => _buttons.GetValueOrDefault(id);

    /// <summary>
    /// Met les enregistrements du système en accord avec la configuration, seulement si les raccourcis ont changé.
    /// Retourne le nombre de refus à annoncer (0 si rien n'a changé).
    /// </summary>
    public int Sync(DeckConfig config)
    {
        var (planned, rejected) = GlobalHotkeyPlan.Build(config);
        var signature = string.Join("|", planned.Select(p => p.Id + "=" + p.Combo + "@" + p.Button.GetHashCode())
            .Concat(rejected.Select(r => "!" + r.Combo + "@" + r.Button.GetHashCode() + ":" + r.Reason)));
        if (signature == _signature) return 0;
        _signature = signature;

        foreach (var id in _buttons.Keys.ToList()) _service.Unregister(id);
        _buttons.Clear();
        var refused = new List<RejectedHotkey>(rejected);
        foreach (var p in planned)
        {
            var result = _service.Register(p.Id, p.Combo);
            if (result.Ok) _buttons[p.Id] = p.Button;
            else refused.Add(new RejectedHotkey(p.Button.GlobalHotkey!, string.IsNullOrWhiteSpace(p.Button.Label) ? Loc.T("(sans titre)") : p.Button.Label, result.Error ?? Loc.T("Refusé par Windows"), p.Button));
        }
        Rejected = refused;
        foreach (var r in refused) Log.Warn($"Raccourci global « {r.Combo} » ({r.Label}) refusé : {r.Reason}");
        if (_buttons.Count > 0) Log.Info($"Raccourcis globaux : {_buttons.Count} enregistré(s)");
        return refused.Count;
    }
}
