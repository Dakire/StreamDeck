using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StreamDak;

/// <summary>Différences entre deux configurations, pour l'aperçu avant restauration d'une sauvegarde (AUDIT-3 lot 9).</summary>
/// <param name="ProfilesBefore">Profils de la configuration actuelle.</param>
/// <param name="ProfilesAfter">Profils de la sauvegarde.</param>
/// <param name="AddedProfiles">Profils que la restauration ajoute.</param>
/// <param name="RemovedProfiles">Profils que la restauration retire.</param>
/// <param name="PagesBefore">Pages actuelles (tous profils).</param>
/// <param name="PagesAfter">Pages de la sauvegarde.</param>
/// <param name="ButtonsAdded">Boutons présents seulement dans la sauvegarde.</param>
/// <param name="ButtonsRemoved">Boutons qui disparaîtraient.</param>
/// <param name="ButtonsChanged">Boutons à la même place mais différents.</param>
public sealed record ConfigDiffSummary(int ProfilesBefore, int ProfilesAfter, IReadOnlyList<string> AddedProfiles, IReadOnlyList<string> RemovedProfiles,
    int PagesBefore, int PagesAfter, int ButtonsAdded, int ButtonsRemoved, int ButtonsChanged)
{
    /// <summary>true si les deux configurations ont le même contenu (profils, pages, boutons).</summary>
    public bool Same => AddedProfiles.Count == 0 && RemovedProfiles.Count == 0 && PagesBefore == PagesAfter && ButtonsAdded == 0 && ButtonsRemoved == 0 && ButtonsChanged == 0;

    /// <summary>Résumé lisible, une ligne par sujet.</summary>
    public string Text
    {
        get
        {
            if (Same) return Loc.T("Mêmes profils, pages et boutons que la configuration actuelle.");
            var lines = new List<string>();
            if (ProfilesBefore != ProfilesAfter || AddedProfiles.Count + RemovedProfiles.Count > 0)
            {
                var detail = new List<string>();
                if (AddedProfiles.Count > 0) detail.Add(Loc.T("revient : ") + string.Join(", ", AddedProfiles.Take(5)));
                if (RemovedProfiles.Count > 0) detail.Add(Loc.T("disparaît : ") + string.Join(", ", RemovedProfiles.Take(5)));
                lines.Add(Loc.F($"Profils : {ProfilesBefore} → {ProfilesAfter}") + (detail.Count > 0 ? " (" + string.Join(" · ", detail) + ")" : ""));
            }
            if (PagesBefore != PagesAfter) lines.Add(Loc.F($"Pages : {PagesBefore} → {PagesAfter}"));
            var buttons = new List<string>();
            if (ButtonsAdded > 0) buttons.Add(ButtonsAdded == 1 ? Loc.T("1 revient") : Loc.F($"{ButtonsAdded} reviennent"));
            if (ButtonsRemoved > 0) buttons.Add(ButtonsRemoved == 1 ? Loc.T("1 disparaît") : Loc.F($"{ButtonsRemoved} disparaissent"));
            if (ButtonsChanged > 0) buttons.Add(ButtonsChanged == 1 ? Loc.T("1 change") : Loc.F($"{ButtonsChanged} changent"));
            if (buttons.Count > 0) lines.Add(Loc.T("Boutons : ") + string.Join(", ", buttons));
            return string.Join("\n", lines);
        }
    }
}

/// <summary>Comparaison de deux configurations par place (profil, page, dossier, case). Logique pure.</summary>
public static class ConfigDiff
{
    /// <summary>Ce que la restauration de <paramref name="backup"/> changerait par rapport à <paramref name="current"/>.</summary>
    public static ConfigDiffSummary Compare(DeckConfig current, DeckConfig backup)
    {
        var before = Index(current);
        var after = Index(backup);
        int added = after.Keys.Count(k => !before.ContainsKey(k));
        int removed = before.Keys.Count(k => !after.ContainsKey(k));
        int changed = after.Count(kv => before.TryGetValue(kv.Key, out var old) && old != kv.Value);
        var namesBefore = current.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var namesAfter = backup.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ConfigDiffSummary(current.Profiles.Count, backup.Profiles.Count,
            backup.Profiles.Select(p => p.Name).Where(n => !namesBefore.Contains(n)).ToList(),
            current.Profiles.Select(p => p.Name).Where(n => !namesAfter.Contains(n)).ToList(),
            current.Profiles.Sum(p => p.Pages.Count), backup.Profiles.Sum(p => p.Pages.Count), added, removed, changed);
    }

    /// <summary>Chaque bouton par sa place (« profil/page/dossier…/case »), avec son contenu sérialisé (sans les enfants d'un dossier, comparés à leur place).</summary>
    static Dictionary<string, string> Index(DeckConfig cfg)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var profile in cfg.Profiles)
            for (int p = 0; p < profile.Pages.Count; p++)
                Walk(profile.Pages[p].Buttons, $"{profile.Name.ToLowerInvariant()}/{p}", map);
        return map;
    }

    static void Walk(List<DeckButton>? buttons, string prefix, Dictionary<string, string> map)
    {
        if (buttons == null) return;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (b == null || b.Blank) continue;
            var key = $"{prefix}/{i}";
            var children = b.Children;
            b.Children = null;
            try { map[key] = JsonSerializer.Serialize(b, ConfigStore.Options); }
            finally { b.Children = children; }
            if (b.IsFolder) Walk(children, key, map);
        }
    }
}
