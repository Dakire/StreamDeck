using System.IO;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Audit 3 : une configuration corrompue reprend la dernière sauvegarde valide au lieu d'un deck vide.</summary>
public class StartupRecoveryTests
{
    [Fact]
    public void InvalidConfigRestoresTheLatestValidBackup()
    {
        using var dir = new TempConfigDir();
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Name = "Ancien"; ConfigStore.CreateBackup(cfg);
        cfg.Profiles[0].Name = "Récent"; ConfigStore.CreateBackup(cfg);
        File.WriteAllText(ConfigStore.FilePath, "{ pas du JSON");

        var result = StartupLoader.Load();

        Assert.Equal("Récent", result.Config.Profiles[0].Name);
        Assert.Contains("sauvegarde", result.Message!);
        Assert.Single(Directory.GetFiles(ConfigStore.Dir, "config.invalide-*.json"));   // le fichier abîmé reste lisible
    }

    [Fact]
    public void CorruptNewestBackupFallsBackToTheNextOne()
    {
        using var dir = new TempConfigDir();
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Name = "Bon"; ConfigStore.CreateBackup(cfg);
        cfg.Profiles[0].Name = "Autre"; ConfigStore.CreateBackup(cfg);
        File.WriteAllText(ConfigStore.ListBackups()[0].Path, "{ abîmé");
        File.WriteAllText(ConfigStore.FilePath, "{ pas du JSON");

        Assert.Equal("Bon", StartupLoader.Load().Config.Profiles[0].Name);
    }

    [Fact]
    public async System.Threading.Tasks.Task AConfigHeldForAMomentIsReadInsteadOfAnOlderBackup()
    {
        using var dir = new TempConfigDir();
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Name = "Ancien"; ConfigStore.CreateBackup(cfg);
        cfg.Profiles[0].Name = "Actuel"; ConfigStore.Save(cfg);
        // Antivirus ou synchronisation : le fichier est tenu un instant au démarrage de Windows
        var held = new FileStream(ConfigStore.FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        // Thread dédié : la lecture bloque, et occuper le pool retarderait la libération du fichier sur une machine à deux cœurs
        var load = System.Threading.Tasks.Task.Factory.StartNew(StartupLoader.Load, System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskCreationOptions.LongRunning, System.Threading.Tasks.TaskScheduler.Default);
        await System.Threading.Tasks.Task.Delay(500);
        held.Dispose();

        var result = await load;
        Assert.Equal("Actuel", result.Config.Profiles[0].Name);
        Assert.Null(result.Message);
    }

    [Fact]
    public void AConfigThatStaysLockedIsCopiedBeforeItIsReplaced()
    {
        using var dir = new TempConfigDir();
        var cfg = ConfigStore.DefaultConfig();
        cfg.Profiles[0].Name = "Ancien"; ConfigStore.CreateBackup(cfg);
        cfg.Profiles[0].Name = "Actuel"; ConfigStore.Save(cfg);
        StartupResult result;
        using (new FileStream(ConfigStore.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            result = StartupLoader.Load();
        Assert.Equal("Ancien", result.Config.Profiles[0].Name);
        Assert.DoesNotContain("invalide", result.Message!);                       // le fichier n'a pas pu être lu : rien ne dit qu'il est abîmé

        ConfigStore.Save(result.Config);                                          // première modification faite dans le deck
        var copy = Assert.Single(Directory.GetFiles(ConfigStore.Dir, "config.invalide-*.json"));
        Assert.Equal("Actuel", ConfigStore.Parse(File.ReadAllText(copy)).Profiles[0].Name);
        ConfigStore.Save(ConfigStore.DefaultConfig());                            // une seule copie, pas une par enregistrement
        Assert.Single(Directory.GetFiles(ConfigStore.Dir, "config.invalide-*.json"));
    }

    [Fact]
    public void AnOldFormatThatCannotBeRewrittenIsStillLoaded()
    {
        using var dir = new TempConfigDir();
        File.WriteAllText(ConfigStore.FilePath, "{ \"Pages\": [ { \"Name\": \"Mes boutons\", \"Buttons\": [] } ] }");
        File.SetAttributes(ConfigStore.FilePath, FileAttributes.ReadOnly);
        try
        {
            var result = StartupLoader.Load();
            Assert.Equal("Mes boutons", result.Config.Profiles[0].Pages[0].Name);
            Assert.DoesNotContain("invalide", result.Message ?? "");
        }
        finally { File.SetAttributes(ConfigStore.FilePath, FileAttributes.Normal); }
    }

    [Fact]
    public void WithoutAnyBackupTheDefaultConfigIsUsed()
    {
        using var dir = new TempConfigDir();
        File.WriteAllText(ConfigStore.FilePath, "{ pas du JSON");
        var result = StartupLoader.Load();
        Assert.NotEmpty(result.Config.Profiles);
        Assert.StartsWith("Config invalide", result.Message!);
    }

    [Fact]
    public void RepeatedInvalidStartsDoNotPileUpIdenticalCopies()
    {
        using var dir = new TempConfigDir();
        File.WriteAllText(ConfigStore.FilePath, "{ pas du JSON");
        for (int i = 0; i < 4; i++) StartupLoader.Load();
        Assert.Single(Directory.GetFiles(ConfigStore.Dir, "config.invalide-*.json"));

        for (int i = 0; i < StartupLoader.MaxInvalidCopies + 3; i++)
        {
            File.WriteAllText(ConfigStore.FilePath, "{ cassé " + i);
            StartupLoader.Load();
            var second = System.DateTime.Now.ToString("HHmmss");
            while (System.DateTime.Now.ToString("HHmmss") == second) System.Threading.Thread.Sleep(10);   // le nom de la copie est à la seconde près
        }
        Assert.True(Directory.GetFiles(ConfigStore.Dir, "config.invalide-*.json").Length <= StartupLoader.MaxInvalidCopies);
    }
}
