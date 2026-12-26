using System;
using System.Windows;
using System.Windows.Controls;
using StreamDak.ViewModels;

namespace StreamDak.Controls;

/// <summary>
/// Place la feuille de menu : à côté de <see cref="Anchor"/> (menu d'une case, ADR 0056), sinon selon son alignement et sa marge, au-dessus du dock. Le menu est toujours
/// mesuré sur toute la hauteur libre : une liste plus longue (catégories) le fait remonter au lieu de le rogner.
/// </summary>
public sealed class MenuHost : Panel
{
    /// <summary>Largeur du menu d'une case.</summary>
    public const double AnchoredWidth = 340;
    /// <summary>Espace entre la case et son menu, et avec les bords de la fenêtre.</summary>
    public const double Gap = 10;

    /// <summary>Case à côté de laquelle poser le menu ; vide : menu au-dessus du dock.</summary>
    public static readonly DependencyProperty AnchorProperty = DependencyProperty.Register(nameof(Anchor), typeof(Rect), typeof(MenuHost),
        new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    /// <summary>Hauteur de la barre du haut : le menu ne la recouvre jamais (les boutons de fenêtre restent atteignables).</summary>
    public static readonly DependencyProperty TopInsetProperty = DependencyProperty.Register(nameof(TopInset), typeof(double), typeof(MenuHost),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    /// <summary>Place prise à droite par le panneau d'édition : le menu du dock se centre dans le reste.</summary>
    public static readonly DependencyProperty RightInsetProperty = DependencyProperty.Register(nameof(RightInset), typeof(double), typeof(MenuHost),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Case à côté de laquelle poser le menu.</summary>
    public Rect Anchor { get => (Rect)GetValue(AnchorProperty); set => SetValue(AnchorProperty, value); }
    /// <summary>Hauteur de la barre du haut.</summary>
    public double TopInset { get => (double)GetValue(TopInsetProperty); set => SetValue(TopInsetProperty, value); }
    /// <summary>Place prise à droite par le panneau d'édition.</summary>
    public double RightInset { get => (double)GetValue(RightInsetProperty); set => SetValue(RightInsetProperty, value); }

    Rect Area(Size size) => new(Gap, TopInset, Math.Max(0, size.Width - Gap * 2), Math.Max(0, size.Height - TopInset - Gap));

    static Size Finite(Size size) => new(double.IsInfinity(size.Width) ? 0 : size.Width, double.IsInfinity(size.Height) ? 0 : size.Height);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Finite(availableSize);
        var room = Anchor.IsEmpty ? new Size(Math.Max(0, size.Width - RightInset), Math.Max(0, size.Height - TopInset)) : Area(size).Size;
        foreach (UIElement child in InternalChildren) child.Measure(room);
        return size;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Arrange(Anchor.IsEmpty
                ? new Rect(0, TopInset, Math.Max(0, finalSize.Width - RightInset), Math.Max(0, finalSize.Height - TopInset))
                : new Rect(MenuPlacement.Near(Anchor, child.DesiredSize, Area(finalSize), Gap), child.DesiredSize));
        return finalSize;
    }
}
