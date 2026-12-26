using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>
/// Menu décrit en <see cref="MenuItemSpec"/> et affiché dans la feuille du deck : un niveau à la fois, « Retour » remonte d'un niveau.
/// La classe ne connaît que les entrées de la feuille et la façon de la fermer ; l'ouverture reste à <see cref="MainViewModel"/>.
/// </summary>
/// <param name="entries">Entrées affichées par la feuille.</param>
/// <param name="closeSheet">Ferme la feuille ; appelée avant l'action d'une entrée.</param>
public sealed class SheetMenu(IList<object> entries, Action closeSheet)
{
    sealed record Level(string Title, IReadOnlyList<MenuItemSpec> Items);

    /// <summary>Niveaux ouverts, le dernier est affiché.</summary>
    readonly List<Level> _trail = new();

    /// <summary>true tant qu'un menu décrit est ouvert.</summary>
    public bool IsOpen => _trail.Count > 0;

    /// <summary>Affiche ce menu, à son premier niveau, à la place du précédent.</summary>
    public void Open(string title, IReadOnlyList<MenuItemSpec> items)
    {
        _trail.Clear();
        _trail.Add(new Level(title, items));
        Render();
    }

    /// <summary>Oublie le menu ouvert ; les entrées restent en place jusqu'à la prochaine ouverture.</summary>
    public void Close() => _trail.Clear();

    /// <summary>Recrée les entrées du niveau affiché ; sans effet si aucun menu n'est ouvert.</summary>
    public void Render()
    {
        if (!IsOpen) return;
        var level = _trail[^1];
        entries.Clear();
        if (level.Items is not [{ Content: not null }, ..]) entries.Add(new MenuHeaderViewModel { Text = level.Title });   // sinon l'en-tête est déjà le contenu
        if (_trail.Count > 1)
        {
            entries.Add(Entry(SymbolRegular.ArrowLeft24, Loc.T("Retour"), () => { _trail.RemoveAt(_trail.Count - 1); Render(); }));
            entries.Add(new MenuSeparatorViewModel());
        }
        foreach (var spec in level.Items)
        {
            if (spec.IsSeparator)
            {
                if (entries[^1] is not (MenuSeparatorViewModel or MenuHeaderViewModel)) entries.Add(new MenuSeparatorViewModel());
                continue;
            }
            if (spec.Content != null) { entries.Add(spec.Content); continue; }
            var icon = spec.Icon ?? SymbolRegular.Empty;
            if (spec.Children is { Count: > 0 } children)
            {
                var title = spec.Header.TrimEnd('…');
                entries.Add(Entry(icon, spec.Header, () => { _trail.Add(new Level(title, children)); Render(); }, trailing: "›"));
            }
            else
            {
                var run = spec.Execute;
                var entry = Entry(icon, spec.Header, () => { closeSheet(); run?.Invoke(); },
                    enabled: spec.Enabled && run != null, danger: spec.Danger, trailing: spec.Checked ? "✓" : null);
                if (!spec.Big) { entries.Add(entry); continue; }
                if (entries.LastOrDefault() is not MenuButtonRowViewModel row) entries.Add(row = new MenuButtonRowViewModel());
                row.Items.Add(entry);
            }
        }
        // Les dernières entrées dépendent du contexte (« Coller ») : sans elles, pas de séparateur orphelin en bas du menu
        if (entries[^1] is MenuSeparatorViewModel) entries.RemoveAt(entries.Count - 1);
    }

    static MenuEntryViewModel Entry(SymbolRegular symbol, string text, Action run, bool enabled = true, bool danger = false, string? trailing = null) =>
        new() { Symbol = symbol, Text = text, IsDanger = danger, Trailing = trailing, Command = new RelayCommand(run, () => enabled) };
}
