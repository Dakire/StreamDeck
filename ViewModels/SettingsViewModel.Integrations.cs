using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace StreamDak.ViewModels;

/// <summary>
/// Liste des intégrations : les activées d'abord, chaque groupe dans l'ordre choisi par l'utilisateur. Cet ordre (<c>IntegrationOrder</c>, suivi aussi par le
/// catalogue) reste entier : activer ou désactiver une intégration ne le change pas.
/// </summary>
public sealed partial class SettingsViewModel
{
    readonly List<string> _integrationOrder = new();

    /// <summary>true si la carte de rang <paramref name="from"/> peut prendre celui de <paramref name="to"/> : les deux dans le même groupe.</summary>
    public bool CanMoveIntegration(int from, int to) =>
        from != to && from >= 0 && to >= 0 && from < Integrations.Count && to < Integrations.Count && Integrations[from].InEnabledGroup == Integrations[to].InEnabledGroup;

    /// <summary>
    /// Glisser-déposer (ou Alt+flèches) d'une carte d'intégration : elle prend le rang de la carte visée, dans son groupe ; l'ordre est enregistré (réglage,
    /// hors historique) et suit au catalogue au prochain démarrage.
    /// </summary>
    public void MoveIntegration(int from, int to)
    {
        if (!CanMoveIntegration(from, to)) return;
        string moved = Integrations[from].Id, target = Integrations[to].Id;
        Integrations.Move(from, to);
        TitleGroups();
        _integrationOrder.Remove(moved);
        _integrationOrder.Insert(_integrationOrder.IndexOf(target) + (from < to ? 1 : 0), moved);
        var order = _integrationOrder.ToList();
        _doc.UpdateSettings(c => c.IntegrationOrder = order, Loc.T("Ordre des intégrations"));
    }

    void GroupIntegrations()
    {
        foreach (var card in Integrations) card.InEnabledGroup = card.IsEnabled;
        var sorted = Integrations.OrderBy(c => !c.InEnabledGroup).ThenBy(c => _integrationOrder.IndexOf(c.Id)).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int at = Integrations.IndexOf(sorted[i]);
            if (at != i) Integrations.Move(at, i);
        }
        TitleGroups();
    }

    void TitleGroups()
    {
        bool both = Integrations.Any(c => c.InEnabledGroup) && Integrations.Any(c => !c.InEnabledGroup);
        for (int i = 0; i < Integrations.Count; i++)
        {
            bool first = i == 0 || Integrations[i - 1].InEnabledGroup != Integrations[i].InEnabledGroup;
            Integrations[i].GroupTitle = !both || !first ? "" : Integrations[i].InEnabledGroup ? Loc.T("Activées") : Loc.T("Autres intégrations");
        }
    }

    /// <summary>Signale les logiciels présents sur le PC (quelques fichiers connus, cherchés hors du thread d'interface).</summary>
    internal async Task DetectSoftwareAsync()
    {
        var found = await Task.Run(_pc.InstalledSoftware);
        foreach (var card in Integrations) card.IsInstalled = found.Contains(card.Id);
    }
}
