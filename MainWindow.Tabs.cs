using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StreamDak;

/// <summary>
/// Onglets de pages du dock : l'onglet de la page affichée reste visible quand la liste déborde (après un balayage vers une page lointaine), et un fondu
/// au bord indique qu'il y a d'autres pages de ce côté (AUDIT-3 1.5).
/// </summary>
public partial class MainWindow
{
    /// <summary>Largeur (DIP) gardée autour de l'onglet actif quand il est amené dans la zone visible : on voit qu'il y a des voisins.</summary>
    const double TabContext = 32;

    /// <summary>Largeur (DIP) du fondu au bord des onglets qui débordent.</summary>
    const double TabFade = 96;

    /// <summary>Amène l'onglet de la page affichée dans la zone visible des onglets.</summary>
    internal void BringActiveTabIntoView()
    {
        UpdateTabsFade();
        if (_vm.Tabs.FirstOrDefault(t => t.IsActive) is not { } tab) return;
        if (TabsList.ItemContainerGenerator.ContainerFromItem(tab) is not FrameworkElement container || !container.IsLoaded) return;
        container.BringIntoView(new Rect(-TabContext, 0, container.ActualWidth + 2 * TabContext, container.ActualHeight));
    }

    /// <summary>Fondu à gauche et/ou à droite selon qu'il reste des onglets cachés de ce côté.</summary>
    void OnTabsScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateTabsFade();

    /// <summary>Recalcule le fondu des bords d'après le défilement et la largeur des onglets.</summary>
    void UpdateTabsFade()
    {
        var sv = TabsScroll;
        double hidden = sv.ExtentWidth - sv.ViewportWidth;
        if (hidden <= 1 || sv.ActualWidth <= 0) { sv.OpacityMask = null; return; }
        bool left = sv.HorizontalOffset > 1, right = sv.HorizontalOffset < hidden - 1;
        double f = System.Math.Min(0.3, TabFade / sv.ActualWidth);
        // Coordonnées absolues : en relatif, le masque couvrirait tout le contenu défilant (tous les onglets), pas la zone visible
        var mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(sv.ActualWidth, 0) };
        mask.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, f));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
        mask.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        sv.OpacityMask = mask;
    }

    /// <summary>true si les onglets débordent et qu'un fondu signale des pages cachées (tests).</summary>
    internal bool TabsFadeShown => TabsScroll.OpacityMask != null;
}
