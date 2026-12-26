using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

// Profils : création, nom, ordre, association à un programme, import et export.
public sealed partial class EditorViewModel
{
    [RelayCommand]
    async System.Threading.Tasks.Task NewProfile()
    {
        var name = await _shell.PromptAsync(Loc.T("Nouveau profil"), Loc.T("Nom du profil"), Loc.T("Nouveau profil"), Loc.T("Créer"));
        if (name == null) return;
        var cur = Profile;
        var r = _doc.AddProfile(name, cur.Columns, cur.Rows);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Création impossible")); return; }
        SwitchProfile(_doc.Config.Profiles[r.Index].Name);
        Notifier.Success(Loc.T("Profil créé"));
    }

    /// <summary>Crée un profil à partir d'un modèle livré et l'affiche dans l'éditeur ; annulable.</summary>
    public void NewProfileFromTemplate(ProfileTemplate template)
    {
        var r = _doc.AddImportedProfile(template.Build());
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Création impossible")); return; }
        SwitchProfile(_doc.Config.Profiles[r.Index].Name);
        Notifier.Success(Loc.F($"Profil « {template.Name} » créé"), Loc.T("Annuler"), () => _doc.Undo());
    }
    /// <summary>Demande un nouveau nom de profil.</summary>
    public async System.Threading.Tasks.Task RenameProfileAsync(string name)
    {
        var newName = await _shell.PromptAsync(Loc.T("Renommer le profil"), Loc.T("Nouveau nom"), name, Loc.T("Renommer"));
        if (newName == null) return;
        bool wasEdited = name.Equals(_profile, StringComparison.OrdinalIgnoreCase);
        var r = _doc.RenameProfile(name, newName);
        if (!r.Ok) { if (r.Message != Loc.T("Nom inchangé")) Notifier.Error(r.Message ?? Loc.T("Renommage impossible")); return; }
        if (wasEdited) { _profile = newName.Trim(); RefreshAll(); }
    }

    /// <summary>Déplace le profil d'un rang dans la liste (annulable).</summary>
    public void MoveProfile(string name, int delta)
    {
        var r = _doc.MoveProfile(name, delta);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Déplacement impossible")); return; }
        Notifier.Success(Loc.T("Profil déplacé"), Loc.T("Annuler"), () => _doc.Undo());
    }

    /// <summary>Duplique le profil.</summary>
    public void DuplicateProfile(string name)
    {
        var r = _doc.DuplicateProfile(name);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Duplication impossible")); return; }
        SwitchProfile(_doc.Config.Profiles[r.Index].Name);
        Notifier.Success(Loc.T("Profil dupliqué"));
    }

    /// <summary>Supprime le profil sans confirmation ; annulable depuis le bandeau (AUDIT-3 2.2).</summary>
    public System.Threading.Tasks.Task DeleteProfileAsync(string name)
    {
        var p = _doc.FindProfile(name);
        if (p == null) return System.Threading.Tasks.Task.CompletedTask;
        if (_doc.Config.Profiles.Count <= 1) { Notifier.Info(Loc.T("Il faut garder au moins un profil")); return System.Threading.Tasks.Task.CompletedTask; }
        int n = p.Pages.Sum(pg => DeckDocument.AllButtons(pg.Buttons).Count());
        bool wasEdited = p.Name.Equals(_profile, StringComparison.OrdinalIgnoreCase);
        var r = _doc.DeleteProfile(name);
        if (!r.Ok) { Notifier.Error(r.Message ?? Loc.T("Suppression impossible")); return System.Threading.Tasks.Task.CompletedTask; }
        if (wasEdited) SwitchProfile(_doc.ActiveProfile.Name);
        Notifier.Success(DeletedText(Loc.T("Profil"), p.Name, n), Loc.T("Annuler"), () => _doc.Undo());
        return System.Threading.Tasks.Task.CompletedTask;
    }

    /// <summary>Affiche ce profil sur le deck.</summary>
    public void SetActive(string name)
    {
        if (_doc.SetActiveProfile(name)) Notifier.Success(Loc.F($"« {name} » est maintenant le profil affiché sur le deck"));
    }

    /// <summary>Associe le profil à un programme (choisi parmi les fenêtres ouvertes ou saisi).</summary>
    public async System.Threading.Tasks.Task SetAppMatchAsync(string name)
    {
        var p = _doc.FindProfile(name);
        if (p == null) return;
        var running = string.Join(", ", _platform.Windows.OpenProcessNames().Take(8));
        var app = await _shell.PromptAsync(Loc.T("Application associée"),
            Loc.T("Nom du programme (ex. chrome). Le profil s'affiche seul quand il est au premier plan. Laisse vide pour retirer l'association.")
            + (running.Length > 0 ? Loc.F($"\nOuverts en ce moment : {running}") : ""), p.AppMatch ?? "", Loc.T("Enregistrer"));
        if (app == null) return;
        var r = _doc.SetProfileApp(name, app);
        if (!r.Ok) { if (r.Message != Loc.T("Inchangé")) Notifier.Error(r.Message ?? Loc.T("Association impossible")); return; }
        Notifier.Success(string.IsNullOrWhiteSpace(app) ? Loc.T("Association retirée") : Loc.F($"Profil associé à « {app.Trim()} »"));
    }

    /// <summary>Exporte le profil en .streamdak.</summary>
    public void ExportProfile(string name)
    {
        var p = _doc.FindProfile(name);
        if (p == null) return;
        var safe = string.Concat(p.Name.Select(c => Array.IndexOf(System.IO.Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c));
        var path = _shell.PickSaveFile(Loc.T("Exporter le profil"), ProfilePackage.DialogFilter, safe + ProfilePackage.Extension);
        if (path != null) TransferService.ExportProfile(p, path);
    }

    [RelayCommand]
    async System.Threading.Tasks.Task ImportProfile()
    {
        var path = _shell.PickOpenFile(Loc.T("Importer un profil"), ProfilePackage.DialogFilter);
        if (path == null) return;
        var name = await TransferService.ImportProfileAsync(_shell, _doc, path);
        if (name != null) SwitchProfile(name);
    }

    [RelayCommand] void OpenSettings() => _windows.OpenSettings();
    [RelayCommand] void ActivateCurrentProfile() => SetActive(_profile);
    [RelayCommand] async System.Threading.Tasks.Task RenameCurrentProfile() => await RenameProfileAsync(_profile);
    [RelayCommand] void ExportCurrentProfile() => ExportProfile(_profile);
}
