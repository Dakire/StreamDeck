using System;
using System.IO;
using System.Threading;
using StreamDak.Platform.Windows;

namespace StreamDak;

/// <summary>Charge la configuration au démarrage sans jamais perdre le fichier de l'utilisateur.</summary>
public static class StartupLoader
{
    /// <summary>
    /// Lit config.json. Un fichier invalide est mis de côté (<c>config.invalide-&lt;date&gt;.json</c>) avant que la sauvegarde
    /// automatique ne le remplace (ou, s'il est verrouillé, juste avant ce remplacement) ; le deck reprend la dernière sauvegarde valide (sinon la configuration par défaut), avec un message.
    /// </summary>
    public static StartupResult Load()
    {
        try
        {
            var result = LoadPatiently();
            string? message = null;
            if (result.Migrated) message = Loc.T("Configuration mise à jour vers les profils. Copie de l'ancien fichier : config.v1.backup.json");
            else if (result.Warnings.Count > 0) message = result.Warnings[0];
            return new StartupResult(result.Config, message, result.Created, Welcome: result.Created && !ConfigStore.WasUsedBefore());
        }
        catch (Exception ex)
        {
            // Le fichier reste lisible par l'utilisateur : on le met de côté avant que la sauvegarde automatique ne le remplace
            // Illisible n'est pas abîmé : le message ne dit « invalide » que si le contenu a été lu
            string problem = ex is IOException or UnauthorizedAccessException ? Loc.T("Config illisible (tenue par un autre programme ou accès refusé)") : Loc.T("Config invalide");
            string note;
            try
            {
                note = Loc.F($" Ton fichier est conservé sous {ConfigStore.KeepUnreadCopy()}.");
            }
            catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Copie du fichier invalide impossible pour l'instant : " + copyEx.Message);
                ConfigStore.CopyBeforeNextWrite();
                note = Loc.T(" Ton fichier n'est pas modifié : il sera copié avant tout enregistrement.");
            }
            Log.Error("Configuration non chargée au démarrage", ex);
            // Mieux qu'un deck vide : la sauvegarde valide la plus récente
            foreach (var backup in ConfigStore.ListBackups())
            {
                try
                {
                    var restored = ConfigStore.LoadBackup(backup.Path);
                    Log.Warn($"Configuration reprise depuis la sauvegarde du {backup.Time:g}");
                    return new StartupResult(restored, Loc.F($"{problem} : reprise depuis la sauvegarde du {backup.Time:d MMM yyyy à HH:mm}.{note}"));
                }
                catch (Exception backupEx) when (backupEx is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    Log.Warn($"Sauvegarde {backup.Name} illisible : {backupEx.Message}");
                }
            }
            return new StartupResult(ConfigStore.DefaultConfig(), Loc.F($"{problem} : {ex.Message}{note}"));
        }
    }

    /// <summary>Plus de copies du fichier invalide conservées (les plus anciennes sont supprimées).</summary>
    public const int MaxInvalidCopies = ConfigStore.MaxInvalidCopies;

    const int LockedAttempts = 8;
    static readonly TimeSpan LockedPause = TimeSpan.FromMilliseconds(100);

    /// <summary>Lit la configuration ; un fichier tenu par un autre programme (antivirus, synchronisation au démarrage de Windows) est attendu deux à trois secondes.</summary>
    static ConfigStore.LoadResult LoadPatiently()
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return ConfigStore.LoadWithInfo(); }
            catch (IOException ex) when (attempt < LockedAttempts && File.Exists(ConfigStore.FilePath))
            {
                if (attempt == 1) Log.Warn("Lecture de config.json retentée : " + ex.Message);
                Thread.Sleep(LockedPause);
            }
        }
    }

    /// <summary>Crée le document : le registre fait foi pour le lancement avec Windows, et une sauvegarde est faite au démarrage.</summary>
    public static DeckDocument CreateDocument(StartupResult startup)
    {
        var cfg = startup.Config;
        cfg.StartWithWindows = AutoStart.IsEnabled();
        var document = new DeckDocument(cfg);
        ConfigStore.CreateBackup(cfg);
        return document;
    }
}
