using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace StreamDak.Controls;

/// <summary>
/// Ligne de réglage (ADR 0046) : icône, titre et explication à gauche, commande à droite. Toucher la ligne n'importe où bascule son
/// interrupteur, et la commande reprend le titre et l'explication pour les lecteurs d'écran si elle n'a pas son propre nom.
/// </summary>
public class SettingRow : ContentControl
{
    /// <summary>Titre du réglage.</summary>
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).NameControl()));
    /// <summary>Explication sous le titre ; vide : masquée.</summary>
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).NameControl()));
    /// <summary>Icône ; <see cref="SymbolRegular.Empty"/> : aucune.</summary>
    public static readonly DependencyProperty SymbolProperty =
        DependencyProperty.Register(nameof(Symbol), typeof(SymbolRegular), typeof(SettingRow), new PropertyMetadata(SymbolRegular.Empty));

    static readonly DependencyPropertyKey IsStackedKey =
        DependencyProperty.RegisterReadOnly(nameof(IsStacked), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));
    /// <summary>true : la commande (une liste, large) passe sous le texte, la ligne étant trop étroite pour les deux.</summary>
    public static readonly DependencyProperty IsStackedProperty = IsStackedKey.DependencyProperty;

    bool _pressed, _named, _helped;

    /// <summary>Ligne sans arrêt de tabulation : le clavier va droit à la commande.</summary>
    public SettingRow() { Focusable = false; IsTabStop = false; }

    /// <inheritdoc cref="TitleProperty"/>
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <inheritdoc cref="DescriptionProperty"/>
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <inheritdoc cref="SymbolProperty"/>
    public SymbolRegular Symbol { get => (SymbolRegular)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }

    /// <inheritdoc cref="IsStackedProperty"/>
    public bool IsStacked => (bool)GetValue(IsStackedProperty);

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo.WidthChanged) SetValue(IsStackedKey, Content is ComboBox && ActualWidth < 620);
    }

    /// <inheritdoc/>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        _named = _helped = false;
        NameControl();
    }

    void NameControl()
    {
        if (Content is not Control control) return;
        if (_named || string.IsNullOrEmpty(AutomationProperties.GetName(control))) { _named = true; AutomationProperties.SetName(control, Title ?? ""); }
        if (_helped || string.IsNullOrEmpty(AutomationProperties.GetHelpText(control))) { _helped = true; AutomationProperties.SetHelpText(control, Description ?? ""); }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = !e.Handled;   // l'interrupteur touché directement traite lui-même l'appui
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pressed = false;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed && !e.Handled) e.Handled = Toggle();
        _pressed = false;
    }

    /// <summary>Bascule l'interrupteur de la ligne ; false si elle n'en a pas ou s'il est grisé.</summary>
    internal bool Toggle()
    {
        if (Content is not ToggleSwitch { IsEnabled: true } toggle) return false;
        toggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, toggle.IsChecked != true);
        return true;
    }

    /// <summary>Toute la surface de la ligne répond, même entre le texte et la commande.</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);
}
