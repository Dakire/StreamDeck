using System;
using System.Threading;
using System.Threading.Tasks;

namespace StreamDak;

/// <summary>
/// Tâche lancée sans être attendue, mais jamais perdue : un échec est journalisé avec le nom de l'opération (AUDIT-3 6.1, 6.2). À la place d'un
/// <c>async void</c> hors gestionnaire d'événement, dont l'exception ferait tomber l'application.
/// </summary>
public static class FireAndForget
{
    /// <summary>Observe <paramref name="task"/> : une exception (hors annulation) est journalisée sous le nom <paramref name="name"/>.</summary>
    public static void Run(Task task, string name)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.IsCompleted) { Observe(task, name); return; }
        task.ContinueWith(t => Observe(t, name), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    static void Observe(Task task, string name)
    {
        if (task.IsFaulted && task.Exception is { } error) Log.Error($"Tâche « {name} » en échec", error.GetBaseException());
    }
}
