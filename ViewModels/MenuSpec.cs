using System;
using System.Collections.Generic;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>
/// Description d'un menu contextuel, indépendante de WPF : les ViewModels décrivent le menu selon l'état courant,
/// la feuille de menu du deck l'affiche. Un seul composant pour les cases, profils, pages et catalogue.
/// <c>Big</c> : gros bouton, rangé avec ses voisins ; <c>Content</c> : élément affiché tel quel à la place d'une entrée (titre, recherche).
/// </summary>
public sealed record MenuItemSpec(
    string Header,
    Action? Execute = null,
    SymbolRegular? Icon = null,
    string? Gesture = null,
    bool Enabled = true,
    bool Danger = false,
    bool IsSeparator = false,
    IReadOnlyList<MenuItemSpec>? Children = null,
    bool Checked = false,
    bool Big = false,
    object? Content = null)
{
    /// <summary>Séparateur de menu.</summary>
    public static MenuItemSpec Separator { get; } = new("", IsSeparator: true);
}
