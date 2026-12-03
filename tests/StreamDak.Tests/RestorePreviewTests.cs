using System;
using System.IO;
using System.Threading.Tasks;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Différences entre la configuration actuelle et une sauvegarde (lot 9), logique pure.</summary>
public class ConfigDiffTests
{
    static DeckButton B(string label) => new() { Label = label, Icon = "Star24", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+c" } } };

    static DeckConfig Cfg(params (string Profile, DeckButton[] Buttons)[] profiles)
    {
        var cfg = new DeckConfig { Version = ConfigNormalizer.CurrentVersion, ActiveProfile = profiles[0].Profile };
        foreach (var (name, buttons) in profiles)
        {
            var p = new DeckProfile { Name = name, Columns = 3, Rows = 2 };
            p.Pages.Add(new DeckPage { Name = "A" });
            p.Pages[0].Buttons.AddRange(buttons);
            cfg.Profiles.Add(p);
        }
        return cfg;
    }

    [Fact]
    public void TheSummarySaysWhatComesBackWhatDisappearsAndWhatChanges()
    {
        var current = Cfg(("Travail", new[] { B("a"), B("b"), B("c") }), ("Jeux", new[] { B("j") }));
        var backup = Cfg(("Travail", new[] { B("a"), B("B modifié") }), ("Stream", new[] { B("s1"), B("s2") }));
        var diff = ConfigDiff.Compare(current, backup);
        Assert.Equal(new[] { "Stream" }, diff.AddedProfiles);
        Assert.Equal(new[] { "Jeux" }, diff.RemovedProfiles);
        Assert.Equal((2, 2, 1), (diff.ButtonsAdded, diff.ButtonsRemoved, diff.ButtonsChanged));
        Assert.Contains("Profils : 2 → 2 (revient : Stream ; disparaît : Jeux)", diff.Text, StringComparison.Ordinal);
        Assert.Contains("Boutons : 2 reviennent, 2 disparaissent, 1 change", diff.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIdenticalBackupSaysSo()
    {
        var cfg = Cfg(("P", new[] { B("a"), DeckDocument.NewFolder("Dossier") }));
        var copy = ConfigStore.Parse(ConfigStore.Serialize(cfg), out _);
        Assert.True(ConfigDiff.Compare(cfg, copy).Same);
        Assert.StartsWith("Mêmes profils", ConfigDiff.Compare(cfg, copy).Text, StringComparison.Ordinal);
    }
}

/// <summary>Aperçu avant restauration dans la fenêtre des paramètres, dans le harnais.</summary>
[Collection("ui")]
public class RestorePreviewUiTests
{
    readonly WpfHost _host;
    public RestorePreviewUiTests(WpfHost host) => _host = host;

    [Fact]
    public async Task TheBackupIsPreviewedBeforeBeingRestored()
    {
        _host.Reset();
        Directory.CreateDirectory(ConfigStore.BackupsDir);
        var backupFile = Path.Combine(ConfigStore.BackupsDir, "sd-backup-" + Guid.NewGuid().ToString("N") + ".json");   // seules les sauvegardes du dossier prévu sont lues
        var old = ConfigStore.DefaultConfig();
        old.Profiles[0].Pages[0].Buttons.Insert(0, new DeckButton { Label = "Ancien", Icon = "History24", Color = "#7C3AED", Actions = { new DeckAction { Type = "hotkey", Value = "ctrl+z" } } });
        File.WriteAllText(backupFile, ConfigStore.Serialize(old));
        var win = _host.Run(() => new SettingsWindow(_host.Services));
        try
        {
            var vm = (SettingsViewModel)_host.Run(() => win.DataContext);
            var preview = _host.Run(() => SettingsViewModel.RestorePreview(_host.Document.Config, backupFile, new DateTime(2026, 12, 1, 9, 30, 0)));
            Assert.NotNull(preview);
            Assert.True(preview!.HasPreview);
            Assert.Contains("Boutons", preview.Message, StringComparison.Ordinal);
            Assert.Equal("Ancien", preview.PreviewTiles![0].Label);

            var answer = _host.Run(() => win.ConfirmWithPreviewAsync(preview));
            _host.Render(win, "lot9-apercu-restauration", 1100, 860);
            System.Threading.Thread.Sleep(300);
            _host.Settle();
            Assert.True(File.Exists(_host.Render(win, "lot9-apercu-restauration", 1100, 860)));
            lock (_host.Bindings.Messages) Assert.True(_host.Bindings.Messages.Count == 0, string.Join(" | ", _host.Bindings.Messages));
            _host.Run(() => vm.Dialog!.CancelCommand.Execute(null));
            Assert.False(await answer);
            Assert.DoesNotContain(_host.Document.Config.Profiles[0].Pages[0].Buttons, b => b.Label == "Ancien");   // annulé : rien n'est remplacé
        }
        finally { _host.Run(win.Close); File.Delete(backupFile); }
    }

    [Fact]
    public void AnUnreadableBackupIsReportedAndNothingIsShown()
    {
        _host.Reset();
        Directory.CreateDirectory(ConfigStore.BackupsDir);
        var bad = Path.Combine(ConfigStore.BackupsDir, "sd-backup-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(bad, "{ pas du json");
        try { Assert.Null(_host.Run(() => SettingsViewModel.RestorePreview(_host.Document.Config, bad, DateTime.Now))); }
        finally { File.Delete(bad); }
    }
}
