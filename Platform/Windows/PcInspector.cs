using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using StreamDak.Remote;

namespace StreamDak.Platform.Windows;

/// <summary>Logiciels présents et état du pare-feu, lus dans des fichiers connus, le registre et l'objet COM du pare-feu. Aucune écriture.</summary>
sealed class PcInspector : IPcInspector
{
    /// <summary>Un fichier présent suffit : bien plus léger que la liste des programmes installés, et sans lancer quoi que ce soit.</summary>
    static readonly (string Integration, string[] Files)[] Software =
    [
        ("obs", [@"%ProgramFiles%\obs-studio\bin\64bit\obs64.exe", @"%ProgramFiles(x86)%\Steam\steamapps\common\OBS Studio\bin\64bit\obs64.exe"]),
        ("discord", [@"%LOCALAPPDATA%\Discord\Update.exe", @"%LOCALAPPDATA%\DiscordPTB\Update.exe", @"%LOCALAPPDATA%\DiscordCanary\Update.exe"]),
        ("teams", [@"%LOCALAPPDATA%\Microsoft\WindowsApps\ms-teams.exe"]),
        ("sonar", [@"%ProgramFiles%\SteelSeries\GG\SteelSeriesGG.exe"]),
        ("elgato", [@"%ProgramFiles%\Elgato\ControlCenter\ControlCenter.exe"]),
        ("notion", [@"%LOCALAPPDATA%\Programs\Notion\Notion.exe"]),
    ];

    public IReadOnlySet<string> InstalledSoftware()
    {
        var found = Software.Where(s => s.Files.Any(f => File.Exists(Environment.ExpandEnvironmentVariables(f)))).Select(s => s.Integration).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!found.Contains("obs") && ObsFolder() is { } folder && File.Exists(Path.Combine(folder, "bin", "64bit", "obs64.exe"))) found.Add("obs");   // installé dans un autre dossier
        return found;
    }

    static string? ObsFolder()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\OBS Studio");
            return key?.GetValue(null) as string;
        }
        catch (Exception ex) when (Unreadable(ex)) { return null; }
    }

    static readonly string[] RuleKeys =
    [
        @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules",
        @"SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules",   // règles d'entreprise
    ];

    public FirewallReport Firewall(string program, int port)
    {
        object? policy = null;
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type) return FirewallReport.Unknown;
            policy = Activator.CreateInstance(type)!;
            object? Get(string property, params object[] args) => type.InvokeMember(property, BindingFlags.GetProperty, null, policy, args, System.Globalization.CultureInfo.InvariantCulture);
            var current = (FirewallProfiles)(int)Get("CurrentProfileTypes")!;
            FirewallProfiles filtered = FirewallProfiles.None, closed = FirewallProfiles.None;
            foreach (var profile in new[] { FirewallProfiles.Domain, FirewallProfiles.Private, FirewallProfiles.Public })
            {
                if (Get("FirewallEnabled", (int)profile) is true) filtered |= profile;
                if (Get("BlockAllInboundTraffic", (int)profile) is true) closed |= profile;
            }
            return FirewallRules.Judge(Rules(), program, port, current, filtered, closed);
        }
        catch (Exception ex) when (Unreadable(ex) || ex is COMException or TargetInvocationException or InvalidCastException or MissingMemberException)
        {
            Log.Warn("État du pare-feu illisible : " + ex.Message);
            return FirewallReport.Unknown;
        }
        finally { if (policy != null) Marshal.FinalReleaseComObject(policy); }
    }

    static List<string> Rules()
    {
        var rules = new List<string>();
        foreach (var path in RuleKeys)
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            if (key != null) rules.AddRange(key.GetValueNames().Select(n => key.GetValue(n) as string).OfType<string>());
        }
        return rules;
    }

    static bool Unreadable(Exception ex) => ex is System.Security.SecurityException or UnauthorizedAccessException or IOException;
}
