using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StreamDak.ViewModels;

namespace StreamDak.Controls;

/// <summary>
/// Panneau de propriétés d'un bouton du mode édition : aperçu et titre, onglets Action, Apparence, Options, commandes en bas (ADR 0056).
/// Son DataContext est l'<see cref="EditorViewModel"/> ; la saisie est un brouillon validé quand le focus quitte un champ ou sur Entrée.
/// </summary>
public partial class PropertiesPanel : UserControl
{
    /// <summary>Panneau de propriétés.</summary>
    public PropertiesPanel()
    {
        InitializeComponent();
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnStepLineClick));
    }

    /// <summary>Réglages d'une étape ouverts : la carte est amenée à l'écran (la précédente s'est refermée au-dessus).</summary>
    void OnStepLineClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { DataContext: ActionStepViewModel step } line || !ReferenceEquals(line.Command, step.ToggleSettingsCommand)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (step.IsSettingsOpen && VisualTreeHelper.GetParent(line) is FrameworkElement card) card.BringIntoView();
        });
    }

    EditorViewModel? Editor => DataContext as EditorViewModel;

    /// <summary>
    /// Onglet « Action » : amène le clavier sur la première étape à compléter (raccourci, chemin, adresse), sinon sur le premier bouton. Pas sur le titre : le clavier
    /// tactile s'ouvrirait sans qu'on ait à écrire.
    /// </summary>
    public void FocusFirstField()
    {
        if (Editor is not { } editor) return;
        editor.Properties.Tab = PropertiesTab.Action;
        editor.Properties.ExpandFirstInvalidStep();
        PropertiesScroll.UpdateLayout();
        Control? target = Descendants<TextBox>(PropertiesScroll).FirstOrDefault(t => t.DataContext is ActionStepViewModel { HasErrors: true } && t.IsVisible && t.IsEnabled);
        (target ?? Descendants<Button>(PropertiesScroll).FirstOrDefault(b => b.IsVisible && b.IsEnabled && b.Focusable))?.Focus();
    }

    /// <summary>Onglet « Apparence » affiché : amène le clavier sur la première icône.</summary>
    public void FocusIcons()
    {
        PropertiesScroll.UpdateLayout();
        if (Descendants<Button>(IconList).FirstOrDefault() is not { } first) return;
        first.Focus();
        IconList.BringIntoView();
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    /// <summary>Le focus quitte un champ : la saisie est validée (une seule écriture dans le document).</summary>
    void OnPropertiesLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Editor?.Properties.Flush();

    /// <summary>Entrée valide la saisie ; Échap abandonne celle en cours.</summary>
    void OnPropertiesKeyDown(object sender, KeyEventArgs e)
    {
        if (Editor is not { } vm || e.OriginalSource is not TextBox box) return;
        if (e.Key == Key.Enter && !box.AcceptsReturn) { vm.Properties.Flush(); e.Handled = true; }
        else if (e.Key == Key.Escape) { vm.Properties.RevertDraft(); e.Handled = true; }
    }
}
