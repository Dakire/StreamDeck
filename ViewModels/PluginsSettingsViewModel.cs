using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>Plugin listé dans les paramètres.</summary>
/// <param name="Name">Nom de son dossier : c'est lui qui est autorisé.</param>
/// <param name="Symbol">Icône de l'état.</param>
/// <param name="Detail">État, présentation déclarée et empreinte.</param>
/// <param name="ActionText">« Autoriser… » ou « Retirer l'accord », vide si rien n'est possible.</param>
/// <param name="ActionCommand">Donne ou retire l'accord, après confirmation.</param>
public sealed record PluginItemViewModel(string Name, SymbolRegular Symbol, string Detail, string ActionText, ICommand? ActionCommand)
{
    /// <summary>true si un bouton est affiché.</summary>
    public bool HasAction => ActionCommand != null;
    /// <summary>Nom du bouton pour un lecteur d'écran, avec celui du plugin.</summary>
    public string ActionName => Loc.F($"{ActionText} : {Name}");
}

/// <summary>
/// Paramètres › Plugins (ADR 0051) : plugins trouvés, lus sans exécuter leur code, et accord de l'utilisateur, lié à l'empreinte qu'on lui a montrée.
/// Un changement s'applique au prochain démarrage : un plugin chargé ne se décharge pas.
/// </summary>
public sealed partial class PluginsSettingsViewModel : ObservableObject
{
    readonly ISettingsShell _shell;
    readonly PluginLoadReport _startup;
    readonly string _dir;
    int _reading;

    /// <summary>Plugins du dossier <paramref name="dir"/> ; <paramref name="startup"/> dit lesquels tournent.</summary>
    public PluginsSettingsViewModel(ISettingsShell shell, PluginLoadReport startup, string dir)
    {
        _shell = shell;
        _startup = startup;
        _dir = dir;
    }

    /// <summary>Plugins trouvés.</summary>
    public ObservableCollection<PluginItemViewModel> Items { get; } = new();
    /// <summary>« Aucun plugin… » ou lecture en cours ; vide si la liste est affichée.</summary>
    [ObservableProperty] string _emptyText = Loc.T("Lecture du dossier…");
    /// <summary>Liste d'autorisation illisible, ou dossier inaccessible.</summary>
    [ObservableProperty] string _errorText = "";

    /// <summary>Relit le dossier hors du thread d'interface (les bibliothèques sont lues en entier pour leur empreinte).</summary>
    public async Task RefreshAsync()
    {
        int reading = ++_reading;
        PluginListing listing;
        try { listing = await Task.Run(() => PluginInventory.Read(_dir)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (reading == _reading) (ErrorText, EmptyText) = (Loc.T("Dossier des plugins illisible : ") + ex.Message, "");
            return;
        }
        if (reading != _reading) return;   // une lecture plus récente est en cours
        ErrorText = listing.TrustListIsValid ? ""
            : Loc.F($"La liste des plugins autorisés ({PluginTrust.FileName}) est illisible : aucun plugin n'est chargé. Supprime ce fichier du dossier des plugins, puis autorise-les de nouveau ici.");
        Items.Clear();
        foreach (var plugin in listing.Plugins) Items.Add(Item(plugin, listing.TrustListIsValid));
        EmptyText = Items.Count == 0 ? Loc.T("Aucun plugin dans le dossier.") : "";
    }

    PluginItemViewModel Item(PluginInfo plugin, bool canChange)
    {
        var running = _startup.Loaded.FirstOrDefault(p => string.Equals(p.Name, plugin.Name, StringComparison.OrdinalIgnoreCase));
        var problem = plugin.Problem ?? _startup.ProblemOf(plugin.Name, plugin.Hash);
        var (symbol, state) = plugin.Consent switch
        {
            _ when problem != null => (SymbolRegular.ErrorCircle24, Loc.F($"Refusé : {problem.TrimEnd('.')}.")),
            PluginConsent.Given when running == null => (SymbolRegular.Clock24, Loc.T("Autorisé. Sera chargé au prochain démarrage de StreamDak.")),
            PluginConsent.Given when !string.Equals(running.ContentHash, plugin.Hash, StringComparison.OrdinalIgnoreCase) =>
                (SymbolRegular.Clock24, Loc.T("Autorisé. La nouvelle version sera chargée au prochain démarrage de StreamDak.")),
            PluginConsent.Given => (SymbolRegular.CheckmarkCircle24, Loc.T("Autorisé et chargé.")),
            PluginConsent.Changed => (SymbolRegular.Warning24, Loc.T("Modifié depuis ton accord : il faut l'autoriser de nouveau.")),
            _ => (SymbolRegular.LockClosed24, Loc.T("Non autorisé : son code n'est pas exécuté.")),
        };
        if (running != null && plugin.Consent != PluginConsent.Given) state += " " + Loc.T("La version chargée au démarrage reste active jusqu'à la fermeture de StreamDak.");
        var lines = new List<string> { state };
        if (Declared(plugin.Manifest) is { } declared) lines.Add(Loc.F($"Déclaré par le plugin, non vérifié : {declared}"));
        if (plugin.Hash.Length > 0) lines.Add(Loc.F($"Empreinte SHA-256 : {Grouped(plugin.Hash)}"));

        var (text, command) = !canChange ? ("", (ICommand?)null)
            : plugin.Consent == PluginConsent.Given ? (Loc.T("Retirer l'accord"), new AsyncRelayCommand(() => RevokeAsync(plugin)))
            : plugin.Problem == null ? (Loc.T("Autoriser…"), new AsyncRelayCommand(() => AuthorizeAsync(plugin)))
            : ("", null);
        return new PluginItemViewModel(plugin.Name, symbol, string.Join("\n", lines), text, command);
    }

    static string? Declared(PluginManifest? manifest)
    {
        if (manifest == null) return null;
        var title = string.Join(" ", new[] { manifest.Name is { } name ? Loc.F($"« {name} »") : null, manifest.Version, manifest.Author is { } author ? Loc.F($"par {author}") : null }.OfType<string>());
        return string.Join(". ", new[] { title, manifest.Description }.Where(t => !string.IsNullOrEmpty(t)));
    }

    /// <summary>Empreinte par groupes de huit : elle se compare à l'œil.</summary>
    static string Grouped(string hash) => string.Join(" ", hash.Chunk(8).Select(c => new string(c)));

    async Task AuthorizeAsync(PluginInfo plugin)
    {
        if (!await _shell.ConfirmAsync(Loc.F($"Autoriser « {plugin.Name} » ?"),
                Loc.F($"Ce plugin s'exécutera avec tes droits : il pourra lire et modifier tes fichiers, lancer des programmes et utiliser le réseau. N'accepte que si tu as écrit ou relu son code, ou si tu fais confiance à son auteur.\n\nEmpreinte SHA-256 de son contenu :\n{Grouped(plugin.Hash)}\n\nTon accord ne vaut que pour cette empreinte."),
                Loc.T("Autoriser"), danger: true)) return;
        await ChangeAsync(() =>
        {
            // Le contenu est relu ici et comparé à l'empreinte affichée : un fichier remplacé pendant la confirmation n'est pas autorisé
            if (PluginTrust.Authorize(_dir, plugin.Name, plugin.Hash)) return null;
            Log.Warn($"Plugins : « {plugin.Name} » modifié pendant la confirmation, rien n'est autorisé");
            return Loc.F($"« {plugin.Name} » a changé pendant la confirmation : rien n'a été autorisé. Vérifie sa nouvelle empreinte.");
        }, Loc.F($"« {plugin.Name} » est autorisé : relance StreamDak pour le charger"));
    }

    async Task RevokeAsync(PluginInfo plugin)
    {
        if (!await _shell.ConfirmAsync(Loc.T("Retirer l'accord"), Loc.F($"« {plugin.Name} » ne sera plus chargé au prochain démarrage de StreamDak. Ses fichiers restent dans le dossier."), Loc.T("Retirer l'accord"), danger: true)) return;
        await ChangeAsync(() => { PluginTrust.Revoke(_dir, plugin.Name); return null; }, Loc.F($"L'accord donné à « {plugin.Name} » est retiré"));
    }

    /// <summary>Applique un changement hors du thread d'interface, puis relit la liste. <paramref name="change"/> rend la raison d'un refus, ou null.</summary>
    async Task ChangeAsync(Func<string?> change, string done)
    {
        string? refused;
        try { refused = await Task.Run(change); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { refused = Loc.T("Accord non enregistré : ") + ex.Message; }
        await RefreshAsync();
        if (refused != null) ErrorText = refused; else Notifier.Info(done);
    }

    [RelayCommand]
    void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_dir);
            Process.Start(new ProcessStartInfo(_dir) { UseShellExecute = true });
        }
        catch (Exception ex) { Notifier.Error(Loc.T("Impossible d'ouvrir le dossier : ") + ex.Message); }
    }
}
