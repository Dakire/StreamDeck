using System.Linq;
using StreamDak.ViewModels;

namespace StreamDak.SettingsSections;

/// <summary>Paramètres › Raccourcis clavier : liste fixe de l'éditeur.</summary>
public partial class ShortcutsSection : SettingsSectionView
{
    /// <summary>Vue remplie par <see cref="SettingsViewModel.Shortcuts"/>.</summary>
    public ShortcutsSection()
    {
        InitializeComponent();
        ShortcutList.ItemsSource = SettingsViewModel.Shortcuts.Select(s => new { s.Keys, s.What }).ToList();
    }
}
