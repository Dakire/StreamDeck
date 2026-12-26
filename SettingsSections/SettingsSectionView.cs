using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace StreamDak.SettingsSections;

/// <summary>
/// Vue d'une section des paramètres : construite à son premier affichage seulement (<see cref="SettingsWindow"/>). Les styles communs
/// (<c>Themes/SettingsShared.xaml</c>) sont lus ici plutôt que dans App.xaml : ils ne coûtent rien au démarrage et ne changent pas le reste de l'application.
/// </summary>
public class SettingsSectionView : UserControl
{
    /// <summary>
    /// Styles communs, à ajouter aux ressources avant <c>InitializeComponent</c>. Un exemplaire par fenêtre et par vue (environ 2 ms) : un dictionnaire
    /// partagé et statique garderait en mémoire chaque fenêtre fermée.
    /// </summary>
    internal static ResourceDictionary CommonStyles() =>
        new() { Source = new Uri("pack://application:,,,/StreamDak;component/Themes/SettingsShared.xaml") };

    /// <summary>Section vide : ses styles sont en place avant la lecture de son XAML.</summary>
    protected SettingsSectionView()
    {
        Focusable = false;
        Resources.MergedDictionaries.Add(CommonStyles());
    }

    /// <summary>Vues par identifiant de section (<c>SettingsViewModel.Sections</c>).</summary>
    static readonly Dictionary<string, Func<SettingsSectionView>> Views = new()
    {
        ["appearance"] = () => new AppearanceSection(),
        ["deck"] = () => new DeckSection(),
        ["touch"] = () => new TouchSection(),
        ["phone"] = () => new PhoneSection(),
        ["integrations"] = () => new IntegrationsSection(),
        ["plugins"] = () => new PluginsSection(),
        ["startup"] = () => new StartupSection(),
        ["backups"] = () => new BackupsSection(),
        ["updates"] = () => new UpdatesSection(),
        ["shortcuts"] = () => new ShortcutsSection(),
        ["diagnostic"] = () => new DiagnosticSection(),
        ["about"] = () => new AboutSection(),
    };

    /// <summary>Construit la vue d'une section.</summary>
    public static SettingsSectionView Create(string id) => Views[id]();
}
