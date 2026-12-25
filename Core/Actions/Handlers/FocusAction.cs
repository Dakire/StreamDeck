using System;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak.Actions;

/// <summary>
/// Met une fenêtre au premier plan. Si elle est absente et qu'un programme est indiqué dans <see cref="DeckAction.Args"/>,
/// le programme est lancé puis la fenêtre est activée : les étapes suivantes (pause, raccourci) lui parviennent.
/// </summary>
public sealed class FocusAction : ActionHandler
{
    // 1,5 s puis un essai toutes les 400 ms : environ 7 s en tout, sous le délai maximal de l'étape
    const int Attempts = 14;
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    /// <summary>Type <see cref="ActionTypes.Focus"/>.</summary>
    public FocusAction() : base(ActionTypes.Focus, ActionTimeouts.Focus) { }

    /// <inheritdoc/>
    public override async Task<string?> ExecuteAsync(DeckAction action, StepContext context, CancellationToken cancellation)
    {
        var windows = context.Services.Platform.Windows;
        if (windows.Activate(action.Value)) return null;
        // Fenêtre absente : on lance le programme indiqué (s'il y en a un) et on attend sa fenêtre
        if (string.IsNullOrWhiteSpace(action.Args)) throw new InvalidOperationException(Loc.F($"Fenêtre « {action.Value} » introuvable"));
        context.Services.Platform.Launcher.Open(action.Args, null);
        await context.Services.Delay(TimeSpan.FromMilliseconds(1500), cancellation);
        for (int attempt = 0; !windows.Activate(action.Value); attempt++)
        {
            // Continuer enverrait les étapes suivantes (texte, raccourci) à la fenêtre restée devant
            if (attempt == Attempts) throw new InvalidOperationException(Loc.F($"Programme lancé, mais la fenêtre « {action.Value} » n'est pas apparue"));
            await context.Services.Delay(Pause, cancellation);
        }
        return null;
    }
}