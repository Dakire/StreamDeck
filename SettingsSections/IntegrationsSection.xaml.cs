using System;
using System.Windows;
using StreamDak.ViewModels;

namespace StreamDak.SettingsSections;

/// <summary>Paramètres › Intégrations : une carte par connecteur, réordonnable.</summary>
public partial class IntegrationsSection : SettingsSectionView
{
    /// <summary>Vue liée au <see cref="SettingsViewModel"/> de la fenêtre.</summary>
    public IntegrationsSection() => InitializeComponent();

    // ---------- ordre des intégrations : glisser la poignée d'une carte sur une autre (ou Alt + flèches) ----------

    const string IntegrationFormat = "StreamDak.Integration";
    SettingsViewModel Vm => (SettingsViewModel)DataContext;
    IntegrationCardViewModel? _gripSource;
    Point _gripStart;

    static IntegrationCardViewModel? CardOf(object sender) => (sender as FrameworkElement)?.DataContext as IntegrationCardViewModel;

    void OnIntegrationGripDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _gripSource = CardOf(sender);
        _gripStart = e.GetPosition(null);
    }

    void OnIntegrationGripMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_gripSource == null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var now = e.GetPosition(null);
        if (Math.Abs(now.X - _gripStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - _gripStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var source = _gripSource;
        _gripSource = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(IntegrationFormat, source), DragDropEffects.Move);
    }

    void OnIntegrationGripKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) == 0 || CardOf(sender) is not { } card) return;
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        int delta = key == System.Windows.Input.Key.Up ? -1 : key == System.Windows.Input.Key.Down ? 1 : 0;
        if (delta == 0) return;
        e.Handled = true;
        int at = Vm.Integrations.IndexOf(card);
        Vm.MoveIntegration(at, at + delta);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => ((UIElement)sender).Focus());
    }

    void OnIntegrationDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(IntegrationFormat)) Behaviors.DropState.SetIsOver((DependencyObject)sender, true);
    }

    void OnIntegrationDragLeave(object sender, DragEventArgs e) => Behaviors.DropState.SetIsOver((DependencyObject)sender, false);

    void OnIntegrationDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(IntegrationFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void OnIntegrationDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Behaviors.DropState.SetIsOver((DependencyObject)sender, false);
        if (e.Data.GetData(IntegrationFormat) is IntegrationCardViewModel moved && CardOf(sender) is { } target)
            Vm.MoveIntegration(Vm.Integrations.IndexOf(moved), Vm.Integrations.IndexOf(target));
    }
}
