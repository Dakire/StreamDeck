using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace StreamDak;

/// <summary>Ce que l'applicateur doit faire : lancer cet installateur à la place de l'application en cours, puis la relancer.</summary>
/// <param name="Installer">Installateur téléchargé et vérifié.</param>
/// <param name="InstallDir">Dossier d'installation à conserver (passé à l'installateur : <c>/DIR</c>).</param>
/// <param name="Exe">Exécutable à relancer ensuite.</param>
/// <param name="ProcessId">Processus de l'application en cours : l'applicateur attend qu'il se termine.</param>
/// <param name="WorkDir">Dossier du journal, de la sauvegarde et du marqueur d'échec.</param>
/// <param name="ExpectedSha256">Empreinte SHA-256 (hexadécimale) de l'installateur vérifié : le script la recontrôle juste avant de le lancer (null : pas de recontrôle).</param>
/// <param name="Tag">Tag de la version installée : écrit dans le marqueur de premier démarrage, et dans <see cref="UpdateApplier.RejectedMarker"/> si elle ne démarre pas.</param>
/// <param name="StartupTimeoutSeconds">Délai laissé à la nouvelle version pour afficher le deck avant le retour arrière (AUDIT-3 8.2).</param>
public sealed record UpdatePlan(string Installer, string InstallDir, string Exe, int ProcessId, string WorkDir, string? ExpectedSha256 = null, string Tag = "",
    int StartupTimeoutSeconds = UpdateApplier.DefaultStartupTimeoutSeconds);

/// <summary>Lance l'installation d'une mise à jour hors de l'application (qui doit se fermer pour que ses fichiers soient remplacés).</summary>
public interface IUpdateApplier
{
    /// <summary>Démarre l'applicateur, sans l'attendre : l'appelant ferme ensuite l'application.</summary>
    void Launch(UpdatePlan plan);
}

/// <summary>
/// Applique une mise à jour avec un script PowerShell fourni par l'application (jamais téléchargé), exécuté par <c>-File</c> avec ses paramètres passés un à un :
/// attend la fermeture de l'application, <b>sauvegarde</b> le dossier d'installation, lance l'installateur en mode silencieux dans le même dossier (les profils, dans %AppData%,
/// ne sont jamais touchés), puis relance l'application et attend son <b>premier démarrage</b> : la nouvelle version efface <see cref="PendingMarker"/> quand le deck
/// s'affiche (<see cref="ConfirmStarted"/>). Si l'installateur échoue, ou si la nouvelle version s'arrête ou n'a pas affiché le deck dans le délai : <b>restauration</b>
/// de la sauvegarde, relance de l'ancienne version, marqueur d'échec (<c>update.failed</c>) que l'application affiche au démarrage suivant et, pour une version qui
/// n'a pas démarré, <see cref="RejectedMarker"/> (son tag, ignoré ensuite).
/// Contrat entre versions : toute version future doit continuer d'appeler <see cref="ConfirmStarted"/>, sinon le script d'une version précédente la retirerait.
/// </summary>
public sealed class UpdateApplier : IUpdateApplier
{
    /// <summary>Nom du marqueur d'échec, dans le dossier de travail.</summary>
    public const string FailedMarker = "update.failed";
    /// <summary>Nom du journal de l'applicateur.</summary>
    public const string LogName = "update.log";
    /// <summary>Marqueur de premier démarrage : écrit par le script après l'installation, effacé par la nouvelle version quand le deck est affiché.</summary>
    public const string PendingMarker = "update.pending";
    /// <summary>Tag d'une version qui n'a pas démarré : l'application l'ignore ensuite (seule une version suivante est proposée).</summary>
    public const string RejectedMarker = "update.rejected";
    /// <summary>Délai par défaut du premier démarrage.</summary>
    public const int DefaultStartupTimeoutSeconds = 90;
    /// <summary>Appelé par l'application quand le deck est affiché : la mise à jour qui vient d'être installée a démarré, le script ne la retire pas.</summary>
    public static void ConfirmStarted(string workDir)
    {
        try { File.Delete(Path.Combine(workDir, PendingMarker)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Mises à jour : marqueur de démarrage non effacé ({ex.Message})"); }
    }

    /// <summary>Script exécuté (texte fixe, écrit à chaque mise à jour : aucune partie ne vient du réseau ni de l'utilisateur).</summary>
    public const string Script = """
        param(
            [Parameter(Mandatory)][int]$ProcessId,
            [Parameter(Mandatory)][string]$Installer,
            [Parameter(Mandatory)][string]$InstallDir,
            [Parameter(Mandatory)][string]$Exe,
            [Parameter(Mandatory)][string]$WorkDir,
            [string]$ExpectedSha256 = '',
            [string]$Tag = '',
            [int]$StartupTimeout = 90
        )
        $ErrorActionPreference = 'Stop'
        $log = Join-Path $WorkDir 'update.log'
        $backup = Join-Path $WorkDir 'backup'
        $failed = Join-Path $WorkDir 'update.failed'
        $pending = Join-Path $WorkDir 'update.pending'
        $rejected = Join-Path $WorkDir 'update.rejected'
        $touched = $false      # l'installateur a été lancé : le dossier d'installation a pu changer, et la sauvegarde est complète
        $installed = $false
        $started = $null
        # Un journal impossible à écrire (disque plein) ne doit jamais empêcher la restauration ni la relance
        function Log([string]$text) { try { Add-Content -Path $log -Value ('{0:s} {1}' -f (Get-Date), $text) -Encoding UTF8 } catch { } }
        function Copy-Tree([string]$from, [string]$to) {
            & robocopy.exe $from $to /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "robocopy a échoué (code $LASTEXITCODE)" }
        }
        try {
            Remove-Item $failed, $pending, $rejected -Force -ErrorAction SilentlyContinue
            Log "Mise à jour : attente de la fermeture de l'application (processus $ProcessId)"
            $app = if ($ProcessId -gt 0) { Get-Process -Id $ProcessId -ErrorAction SilentlyContinue }
            if ($app -and -not $app.WaitForExit(60000)) { throw "L'application ne s'est pas fermée dans la minute" }
            Log 'Sauvegarde du dossier d''installation'
            Copy-Tree $InstallDir $backup
            # Le fichier a pu être remplacé depuis sa vérification : il doit toujours avoir l'empreinte vérifiée (l'installateur peut s'élever par UAC)
            if ($ExpectedSha256) {
                # .NET plutôt que le cmdlet de hachage de fichier : il n'est plus résolu quand PowerShell 5.1 hérite du PSModulePath de PowerShell 7 (CI, lancement depuis pwsh)
                $stream = [System.IO.File]::OpenRead($Installer)
                try { $actual = [System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($stream)).Replace('-', '') }
                finally { $stream.Dispose() }
                if ($actual -ne $ExpectedSha256) { throw 'L''installateur a changé depuis sa vérification : installation refusée' }
            }
            Log 'Lancement de l''installateur'
            $touched = $true
            # Mise à jour silencieuse : les tâches démarrage avec Windows et raccourci du Bureau ne sont pas rejouées (le réglage de l'utilisateur reste)
            $setup = Start-Process -FilePath $Installer -ArgumentList @('/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', '/MERGETASKS="!autostart,!desktopicon"', ('/DIR="{0}"' -f $InstallDir), ('/LOG="{0}"' -f (Join-Path $WorkDir 'installer.log'))) -Wait -PassThru
            if ($setup.ExitCode -ne 0) { throw "L'installateur a échoué (code $($setup.ExitCode))" }
            Log 'Installation réussie'
            $installed = $true
            # Premier démarrage : la nouvelle version efface le marqueur quand son deck est affiché
            Set-Content -Path $pending -Value $Tag -Encoding UTF8
            $started = Start-Process -FilePath $Exe -PassThru
            $limit = (Get-Date).AddSeconds($StartupTimeout)
            while ((Test-Path $pending) -and -not $started.HasExited -and (Get-Date) -lt $limit) { Start-Sleep -Milliseconds 250 }
            if (Test-Path $pending) {
                Start-Sleep -Milliseconds 500   # le marqueur a pu être effacé juste avant l'arrêt du processus
                if (Test-Path $pending) {
                    if ($started.HasExited) { throw "La nouvelle version s'est arrêtée avant d'afficher le deck (code $($started.ExitCode))" }
                    throw "La nouvelle version n'a pas affiché le deck en $StartupTimeout s"
                }
            }
            Log 'Premier démarrage confirmé'
            Remove-Item $backup -Recurse -Force -ErrorAction SilentlyContinue
        }
        catch {
            $reason = "$_"
            Log "ÉCHEC : $reason"
            try {
                if ($started -and -not $started.HasExited) { Log 'Arrêt de la nouvelle version'; Stop-Process -Id $started.Id -Force -ErrorAction SilentlyContinue; $started.WaitForExit(10000) | Out-Null }
                # Rien n'a été installé : ne surtout pas recopier une sauvegarde incomplète, ou celle d'un échec plus ancien, sur une installation intacte
                if ($touched) { Log 'Restauration de la sauvegarde'; Copy-Tree $backup $InstallDir; Remove-Item $backup -Recurse -Force -ErrorAction SilentlyContinue }
            } catch { Log "Restauration impossible : $_" }
            Remove-Item $pending -Force -ErrorAction SilentlyContinue
            if ($installed -and $Tag) { try { Set-Content -Path $rejected -Value $Tag -Encoding UTF8 } catch { Log "Marqueur non écrit : $_" } }
            try { Set-Content -Path $failed -Value $reason -Encoding UTF8 } catch { Log "Marqueur non écrit : $_" }
            Start-Process -FilePath $Exe -ErrorAction SilentlyContinue
        }
        """;

    /// <inheritdoc/>
    public void Launch(UpdatePlan plan) => Start(plan);

    /// <summary>Écrit le script et démarre PowerShell sur lui ; rend le processus (les tests l'attendent).</summary>
    public static Process Start(UpdatePlan plan)
    {
        Directory.CreateDirectory(plan.WorkDir);
        var script = Path.Combine(plan.WorkDir, "apply-update.ps1");
        File.WriteAllText(script, Script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));   // avec marque d'ordre des octets : PowerShell 5 lit alors les accents
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", script,
            "-ProcessId", plan.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-Installer", plan.Installer, "-InstallDir", plan.InstallDir.TrimEnd('\\'), "-Exe", plan.Exe, "-WorkDir", plan.WorkDir.TrimEnd('\\'),
        }) psi.ArgumentList.Add(argument);
        if (!string.IsNullOrEmpty(plan.ExpectedSha256)) { psi.ArgumentList.Add("-ExpectedSha256"); psi.ArgumentList.Add(plan.ExpectedSha256); }
        if (!string.IsNullOrEmpty(plan.Tag)) { psi.ArgumentList.Add("-Tag"); psi.ArgumentList.Add(plan.Tag); }
        psi.ArgumentList.Add("-StartupTimeout");
        psi.ArgumentList.Add(plan.StartupTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Process.Start(psi) ?? throw new InvalidOperationException("PowerShell n'a pas démarré");
    }
}
