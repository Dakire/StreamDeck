using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

/// <summary>Onglets des pages, leurs badges de notifications et le total non lu.</summary>
public partial class MainViewModel
{
    string _tabBadges = "";

    /// <summary>Badges que porteraient les onglets du profil affiché (pages visibles seulement).</summary>
    string TabBadgeSignature() => string.Join('|', CurrentProfile.Pages
        .Where(p => IsEdit || !p.Hidden)
        .Select(p => _badges.For(p) ?? ""));

    string _tabsShape = "";

    /// <summary>Forme de la liste des onglets (profil, mode, pages visibles avec leur nom, badges) : si elle ne change pas, seul l'onglet actif change.</summary>
    string TabsShape() => $"{CurrentProfile.Name}|{IsEdit}|{TabBadgeSignature()}|" + string.Join('|', CurrentProfile.Pages.Select(p => $"{p.Name}{p.Hidden}{p.IsWeb}"));

    /// <summary>Met à jour l'onglet actif sans recréer les onglets.</summary>
    void MarkActiveTab()
    {
        foreach (var tab in Tabs) tab.IsActive = tab.Index == _page;
    }

    void BuildTabs()
    {
        // Navigation sans changement de la liste des pages : seuls les états « actif » changent (AUDIT-3 1.3)
        var shape = TabsShape();
        if (shape == _tabsShape && Tabs.Count > 0) { MarkActiveTab(); return; }
        _tabsShape = shape;
        _tabBadges = TabBadgeSignature();
        Tabs.Clear();
        var pages = CurrentProfile.Pages;
        for (int i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            if (!IsEdit && p.Hidden) continue;
            int target = i;
            Tabs.Add(new TabViewModel
            {
                Text = p.Hidden ? p.Name + Loc.T(" (masquée)") : p.Name, IsActive = i == _page, Badge = _badges.For(p),
                Command = new RelayCommand(() => GoTo(target)),
                Index = i, Edit = IsEdit ? new RelayCommand(() => OpenPageMenuAt(target)) : null,
            });
        }
    }

    /// <summary>Recalcule <see cref="TotalUnread"/>. À appeler depuis le thread d'interface.</summary>
    void UpdateTotalUnread() => TotalUnread = _badges.Total(_doc.Config.Profiles);
}
