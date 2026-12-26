using System;
using System.Linq;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using StreamDak.Actions;

namespace StreamDak.ViewModels;

/// <summary>Navigation : pages, dossiers, sous-pages, profils, et profil lié à l'application au premier plan.</summary>
public partial class MainViewModel
{
    void INavigator.GoToPage(string name) => NavigateTo(name);
    void INavigator.SwitchProfile(string name) => SwitchProfile(name);

    void NavigateTo(string name)
    {
        var pages = CurrentProfile.Pages;
        int idx = name.Equals(PageTargets.Home, StringComparison.OrdinalIgnoreCase) ? 0
            : name.Equals(PageTargets.Back, StringComparison.OrdinalIgnoreCase) ? Math.Min(_previousPage, pages.Count - 1)
            : pages.FindIndex(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) { SetStatus(Loc.F($"Page introuvable : {name}")); return; }
        GoTo(idx);
    }

    void GoTo(int idx)
    {
        if (idx == _page && _folder.Count == 0) return;
        if (idx != _page) _previousPage = _page;
        _page = idx;
        _sub = 0;
        _folder.Clear();
        Rebuild();
    }

    void SwitchProfile(string name)
    {
        var p = _doc.FindProfile(name);
        if (p == null) { SetStatus(Loc.F($"Profil introuvable : {name}")); return; }
        _autoProfile = null;
        if (!_doc.SetActiveProfile(p.Name)) { ResetNavigation(); Rebuild(); }   // déjà actif : retour à l'accueil du profil
    }

    void EnterFolder(int listIndex)
    {
        FolderNavigated?.Invoke(1);
        _folder.Add(listIndex);
        _sub = 0;
        Rebuild();
    }

    void FolderUp()
    {
        if (_folder.Count == 0) return;
        FolderNavigated?.Invoke(-1);
        _folder.RemoveAt(_folder.Count - 1);
        _sub = 0;
        Rebuild();
    }

    [RelayCommand] void PrevSub() { int subs = SubPages(BuildView().Count); _sub = (_sub - 1 + subs) % subs; Rebuild(); }
    [RelayCommand] void NextSub() { int subs = SubPages(BuildView().Count); _sub = (_sub + 1) % subs; Rebuild(); }

    [RelayCommand]
    void AddPage()
    {
        var r = _doc.AddPage(CurrentProfile.Name);
        if (!r.Ok) { SetStatus(r.Message); return; }
        _previousPage = _page;
        _page = r.Index;
        _sub = 0;
        _folder.Clear();
        Rebuild();
    }

    // ---------- profil lié à l'application au premier plan ----------

    /// <summary>Événement du système : ramené sur le thread d'interface (levé sur le pool, nom déjà résolu hors de ce thread).</summary>
    void OnForegroundChanged(string? name)
    {
        if (!_active) return;   // deck masqué : PollForeground rattrape au retour
        _ui.BeginInvoke(DispatcherPriority.Background, () => LongTask.Run(Loc.T("Profil par application"), PollForeground));
    }

    void PollForeground()
    {
        var profiles = _doc.Config.Profiles;
        if (!profiles.Any(p => p.AppMatch != null))
        {
            if (_autoProfile != null) { _autoProfile = null; ResetNavigation(); Rebuild(); }
            return;
        }
        var fg = _engine.Context.Platform.Windows.ForegroundProcessName();
        if (fg == null || string.Equals(fg, _lastForeground, StringComparison.OrdinalIgnoreCase)) return;
        _lastForeground = fg;

        var match = profiles.FirstOrDefault(p => string.Equals(p.AppMatch, fg, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            if (!match.Name.Equals(CurrentProfile.Name, StringComparison.Ordinal))
            {
                _autoProfile = match.Name;
                ResetNavigation();
                Rebuild();
            }
        }
        else if (_autoProfile != null)
        {
            _autoProfile = null;      // l'application a perdu le premier plan : retour au profil choisi
            ResetNavigation();
            Rebuild();
        }
    }
}
