using System;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>Menu du deck : entrées, liste des profils, cycle du thème.</summary>
public partial class MainViewModel
{
    [RelayCommand] void OpenMenu() { _sheetMenu.Close(); _profileMenu = false; IsMenuAnchored = false; BuildMenu(); MenuOpen = true; }
    /// <summary>Pastille du profil : ouvre directement la liste des profils.</summary>
    [RelayCommand] void OpenProfiles() { if (IsEdit) { OpenProfileEditMenu(); return; } if (!HasProfiles) { OpenMenu(); return; } _sheetMenu.Close(); _profileMenu = true; IsMenuAnchored = false; BuildMenu(); MenuOpen = true; }
    [RelayCommand] void CloseMenu() => MenuOpen = false;

    void BuildMenu()
    {
        if (_sheetMenu.IsOpen) { _sheetMenu.Render(); return; }
        MenuEntries.Clear();
        // Les entrées qui changent la vue la reconstruisent elles-mêmes (document modifié, fenêtre redimensionnée) : pas de reconstruction systématique (AUDIT-3 1.4)
        void Add(SymbolRegular symbol, string text, Action act, bool danger = false, string? trailing = null, bool keepOpen = false, bool rebuild = false) =>
            MenuEntries.Add(new MenuEntryViewModel
            {
                Symbol = symbol, Text = text, IsDanger = danger, Trailing = trailing,
                Command = new RelayCommand(() => { if (!keepOpen) MenuOpen = false; act(); if (rebuild) Rebuild(); }),
            });

        if (_profileMenu)
        {
            Add(SymbolRegular.ArrowLeft24, Loc.T("Retour"), () => { _profileMenu = false; BuildMenu(); }, keepOpen: true);
            MenuEntries.Add(new MenuSeparatorViewModel());
            foreach (var p in _doc.Config.Profiles)
            {
                var name = p.Name;
                Add(SymbolRegular.Person24, name, () => SwitchProfile(name), trailing: name.Equals(CurrentProfile.Name, StringComparison.Ordinal) ? "✓" : null);
            }
            return;
        }

        Add(SymbolRegular.Edit24, IsEdit ? Loc.T("Terminer la modification") : Loc.T("Modifier le deck"), () => IsEdit = !IsEdit, rebuild: true);
        if (IsEdit) Add(SymbolRegular.DocumentOnePage24, Loc.F($"Page « {CurrentPage.Name} »"), OpenPageMenu, trailing: "›");
        if (IsEdit) Add(SymbolRegular.ArrowReset24, Loc.T("Tout annuler et quitter le mode édition"), () => QuitEditCommand.Execute(null));
        if (ProfileCount > 1)
            Add(SymbolRegular.PersonSwap24, Loc.T("Changer de profil"), () => { _profileMenu = true; BuildMenu(); }, trailing: CurrentProfile.Name, keepOpen: true);
        if (_updates.HasUpdate) Add(SymbolRegular.ArrowDownload24, Loc.F($"Version {_updates.NewVersionText} disponible"), () => _windows.OpenSettings("updates"));
        Add(SymbolRegular.Phone24, Loc.T("Piloter depuis un téléphone"), () => _windows.OpenSettings("phone"));
        Add(SymbolRegular.Settings24, Loc.T("Paramètres"), () => _windows.OpenSettings());
        Add(SymbolRegular.DarkTheme24, Loc.T("Thème"), CycleTheme, trailing: ThemeLabel(_doc.Config.Theme));
        Add(SymbolRegular.Desktop24, Loc.T("Changer d'écran"), _shell.NextScreen);
        Add(_shell.IsFullscreen ? SymbolRegular.FullScreenMinimize24 : SymbolRegular.FullScreenMaximize24, _shell.IsFullscreen ? Loc.T("Passer en fenêtre") : Loc.T("Passer en plein écran"), _shell.ToggleFullscreen);
        Add(SymbolRegular.Pin24, Loc.T("Toujours au premier plan"), () => _doc.UpdateSettings(c => c.AlwaysOnTop = !c.AlwaysOnTop, Loc.T("Premier plan")), trailing: _shell.IsOnTop ? "✓" : null);
        Add(SymbolRegular.ArrowSync24, Loc.T("Recharger la configuration"), _persistence.ReloadFromDisk);
        MenuEntries.Add(new MenuSeparatorViewModel());
        Add(SymbolRegular.Power24, Loc.T("Quitter StreamDak"), () => Application.Current.Shutdown(), danger: true);
    }

    /// <summary>Ordre du menu « Thème » : le même que la liste des paramètres (TIXIA compris).</summary>
    internal static readonly string[] ThemeCycle = { "system", "dark", "amoled", "light", "tixia" };

    /// <summary>Nom court du thème affiché à droite de l'entrée « Thème ».</summary>
    internal static string ThemeLabel(string theme) => theme.ToLowerInvariant() switch
    {
        "dark" => Loc.T("Sombre"), "amoled" => "AMOLED", "light" => Loc.T("Clair"), "tixia" => "TIXIA", _ => Loc.T("Auto"),
    };

    /// <summary>Thème suivant du cycle ; un thème inconnu repart de « Suivre Windows ».</summary>
    internal static string NextTheme(string theme)
    {
        int at = Array.IndexOf(ThemeCycle, theme.ToLowerInvariant());
        return ThemeCycle[(at + 1) % ThemeCycle.Length];
    }

    void CycleTheme()
    {
        var next = NextTheme(_doc.Config.Theme);
        _doc.UpdateSettings(c => c.Theme = next, Loc.T("Thème"));
    }
}
