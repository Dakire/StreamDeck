using System;
using System.Windows;
using System.Windows.Controls;

namespace StreamDak.Controls;

/// <summary>
/// Barre du haut du deck, trois enfants dans cet ordre : début (marque, profil, mode), poignée, commandes de fenêtre. La poignée est centrée dans la barre ;
/// si le début est long (écran en portrait, nom de profil long), elle se décale pour ne rien couvrir, puis s'efface quand la place manque : toute la barre se glisse.
/// </summary>
public sealed class TopBarPanel : Panel
{
    const double Gap = 8;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var (start, grip, end) = (InternalChildren[0], InternalChildren[1], InternalChildren[2]);
        end.Measure(availableSize);
        grip.Measure(availableSize);
        start.Measure(new Size(Math.Max(0, availableSize.Width - end.DesiredSize.Width), availableSize.Height));
        double width = start.DesiredSize.Width + grip.DesiredSize.Width + end.DesiredSize.Width;
        return new Size(Math.Min(width, availableSize.Width), Math.Max(start.DesiredSize.Height, Math.Max(grip.DesiredSize.Height, end.DesiredSize.Height)));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (start, grip, end) = (InternalChildren[0], InternalChildren[1], InternalChildren[2]);
        double endLeft = Math.Max(0, finalSize.Width - end.DesiredSize.Width);
        double startWidth = Math.Min(start.DesiredSize.Width, endLeft);
        start.Arrange(new Rect(0, 0, startWidth, finalSize.Height));
        end.Arrange(new Rect(endLeft, 0, end.DesiredSize.Width, finalSize.Height));

        double width = grip.DesiredSize.Width, min = startWidth + Gap, max = endLeft - Gap - width;
        grip.Arrange(max < min ? new Rect(0, 0, 0, 0) : new Rect(Math.Clamp((finalSize.Width - width) / 2, min, max), 0, width, finalSize.Height));
        return finalSize;
    }
}
