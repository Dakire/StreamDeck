using System.Linq;
using System.Windows.Threading;
using StreamDak.Actions;
using StreamDak.Hotkeys;

namespace StreamDak.ViewModels;

// Raccourcis clavier globaux : exécution du bouton pressé. L'enregistrement et les refus sont dans GlobalHotkeyRegistry (Core).
public partial class MainViewModel
{
    readonly GlobalHotkeyRegistry _hotkeys;

    /// <summary>Accorde les raccourcis du système avec la configuration et annonce les refus (la raison est dans l'inspecteur du bouton).</summary>
    void SyncHotkeys()
    {
        if (_hotkeys.Sync(_doc.Config) is > 0 and var refused) Notifier.Warning(Loc.F($"{refused} raccourci(s) global(aux) refusé(s) : voir l'inspecteur du bouton"));
    }

    void OnHotkeyPressed(int id)
    {
        // Levé sur le thread des raccourcis : le bouton s'exécute sur celui de l'interface
        _ui.BeginInvoke(DispatcherPriority.Input, () => RunHotkeyButton(id));
    }

    void RunHotkeyButton(int id)
    {
        if (_hotkeys.ButtonFor(id) is not { } button || IsEdit) return;   // en édition, un raccourci ne déclenche rien
        if (Tiles.OfType<DeckTileViewModel>().FirstOrDefault(t => ReferenceEquals(t.Button, button)) is { } tile)
        {
            _ = RunTileAsync(tile);
            return;
        }
        // Bouton d'une autre page ou d'un autre profil : exécuté sans tuile (pas d'anneau ni de coche, mais l'échec est annoncé)
        _ = RunDetachedAsync(button);
    }

    async System.Threading.Tasks.Task RunDetachedAsync(DeckButton button)
    {
        var result = await _engine.RunAsync(button, this);
        if (!result.Ok && result.Outcome != ActionOutcome.Cancelled)
        {
            Log.Warn($"Raccourci global « {button.GlobalHotkey} » ({button.Label}) : {result.Message}");
            SetStatus(Loc.F($"{button.Label} : {result.Message}"));
        }
    }
}
