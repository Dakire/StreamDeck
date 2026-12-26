using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

/// <summary>En-tête du menu d'une touche (ADR 0056) : son titre, modifiable sur place, et six couleurs.</summary>
/// <param name="button">Bouton de la case à l'ouverture du menu.</param>
/// <param name="rename">Enregistre le titre.</param>
/// <param name="recolor">Enregistre la couleur, menu laissé ouvert.</param>
/// <param name="close">Ferme le menu (Entrée dans le titre).</param>
public sealed partial class TileMenuTitleViewModel(DeckButton button, Action<string> rename, Action<string> recolor, Action close) : ObservableObject
{
    /// <summary>Nombre de couleurs proposées : une seule rangée ; les autres sont dans l'onglet « Apparence ».</summary>
    public const int ColorCount = 6;

    string _saved = button.Label;
    [ObservableProperty] string _title = button.Label;

    /// <summary>Couleurs proposées ; vide pour un widget, qui n'en a pas.</summary>
    public IReadOnlyList<SwatchViewModel> Swatches { get; } = button.Widget != null ? [] : BuildSwatches(button.Color, recolor);

    static List<SwatchViewModel> BuildSwatches(string current, Action<string> recolor)
    {
        var list = new List<SwatchViewModel>();
        for (int i = 0; i < ColorCount; i++)
            list.Add(new SwatchViewModel(PropertiesViewModel.Palette[i], color =>
            {
                recolor(color);
                foreach (var s in list) s.IsSelected = s.Color == color;
            }, PropertiesViewModel.PaletteNames[i]) { IsSelected = PropertiesViewModel.Palette[i].Equals(current, StringComparison.OrdinalIgnoreCase) });
        return list;
    }

    /// <summary>Enregistre le titre s'il a changé ; appelé à la fermeture du menu, quelle qu'en soit la cause.</summary>
    public void Commit()
    {
        if (Title == _saved) return;
        _saved = Title;
        rename(Title);
    }

    /// <summary>Entrée : enregistre et ferme.</summary>
    [RelayCommand] void Accept() => close();

    /// <summary>Échap dans le champ : reprend le titre enregistré, puis ferme.</summary>
    [RelayCommand] void Cancel() { Title = _saved; close(); }
}

/// <summary>En-tête du menu d'une case vide (ADR 0056) : une recherche et trois actions, les dernières utilisées tant que rien n'est saisi.</summary>
public sealed partial class TileMenuSearchViewModel : ObservableObject
{
    /// <summary>Nombre de lignes proposées.</summary>
    public const int Shown = 3;

    readonly DeckConfig _config;
    readonly Action<CatalogAction> _pick;
    readonly Func<CatalogAction, string?> _status;
    [ObservableProperty] string _search = "";
    [ObservableProperty] string _caption = "";

    /// <summary>Actions proposées, la première répond à Entrée.</summary>
    public ObservableCollection<CatalogItemViewModel> Items { get; } = new();

    /// <summary><paramref name="pick"/> reçoit l'action choisie (le menu est déjà fermé) ; <paramref name="status"/> : état de l'intégration visée, ou null.</summary>
    public TileMenuSearchViewModel(DeckConfig config, Action<CatalogAction> pick, Func<CatalogAction, string?> status)
    {
        (_config, _pick, _status) = (config, pick, status);
        Refresh();
    }

    partial void OnSearchChanged(string value) => Refresh();

    void Refresh()
    {
        bool searching = !string.IsNullOrWhiteSpace(Search);
        var shown = searching ? QuickCreate.Rank(Search, Shown) : QuickCreate.Initial(_config, Shown);
        Items.Clear();
        foreach (var action in shown) Items.Add(new CatalogItemViewModel(action, false, _ => { }, item => _pick(item.Action), _status(action), searching));
        Caption = searching ? shown.Count == 0 ? Loc.T("Aucune action ne correspond.") : Loc.T("Meilleurs résultats")
            : shown.All(a => _config.Recents.Contains(a.Id)) ? Loc.T("Récemment utilisées") : Loc.T("Suggestions");
    }

    /// <summary>Entrée : la première action trouvée ; sans saisie, rien (une touche posée par mégarde).</summary>
    [RelayCommand]
    void Accept()
    {
        if (!string.IsNullOrWhiteSpace(Search) && Items.FirstOrDefault() is { } first) _pick(first.Action);
    }
}

/// <summary>Rangée de gros boutons d'un menu (copier, couper, dupliquer, supprimer).</summary>
public sealed class MenuButtonRowViewModel
{
    /// <summary>Commandes de la rangée, de largeur égale.</summary>
    public List<MenuEntryViewModel> Items { get; } = new();
}

/// <summary>Place du menu d'une case : à côté d'elle, jamais dessus tant que la fenêtre le permet.</summary>
public static class MenuPlacement
{
    /// <summary>
    /// Coin haut gauche du menu : à droite de la case dans la moitié gauche de la fenêtre, à gauche sinon ; de l'autre côté s'il n'y tient pas ; aligné sur le haut de la
    /// case et ramené dans <paramref name="area"/>.
    /// </summary>
    public static Point Near(Rect tile, Size menu, Rect area, double gap)
    {
        double right = tile.Right + gap, left = tile.Left - gap - menu.Width;
        bool fitsRight = right + menu.Width <= area.Right, fitsLeft = left >= area.Left;
        bool preferRight = tile.Left + tile.Width / 2 < area.Left + area.Width / 2;
        double x = (preferRight ? fitsRight || !fitsLeft : !fitsLeft && fitsRight) ? right : left;
        return new Point(Clamp(x, area.Left, area.Right - menu.Width), Clamp(tile.Top, area.Top, area.Bottom - menu.Height));
    }

    static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(value, max));
}
