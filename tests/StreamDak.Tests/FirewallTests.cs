using System;
using StreamDak.Remote;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Lecture des règles du pare-feu de Windows (TODO 3.8) : règles d'exemple, jamais celles de la machine.</summary>
public class FirewallTests
{
    const string Exe = @"C:\Program Files\StreamDak\StreamDak.exe";
    const FirewallProfiles All = FirewallProfiles.Domain | FirewallProfiles.Private | FirewallProfiles.Public;

    static string Rule(string action = "Allow", string more = "", string app = Exe, string active = "TRUE", string dir = "In", string protocol = "6") =>
        $"v2.33|Action={action}|Active={active}|Dir={dir}|Protocol={protocol}|{more}App={app}|Name=StreamDak|";

    static FirewallVerdict Judge(FirewallProfiles current, params string[] rules) => FirewallRules.Judge(rules, Exe, 47800, current, All).Verdict;

    [Fact]
    public void TheAnswersGivenToTheWindowsPromptAreRecognized()
    {
        Assert.Equal(FirewallVerdict.NotAllowed, Judge(FirewallProfiles.Private));                                          // rien : Windows refuse
        Assert.Equal(FirewallVerdict.Open, Judge(FirewallProfiles.Private, Rule(more: "Profile=Private|")));               // « Autoriser »
        Assert.Equal(FirewallVerdict.Blocked, Judge(FirewallProfiles.Private, Rule("Block", "Profile=Private|")));         // « Annuler »
        Assert.Equal(FirewallVerdict.NotAllowed, Judge(FirewallProfiles.Public, Rule(more: "Profile=Private|")));          // autorisé chez soi seulement
        Assert.Equal(FirewallVerdict.Blocked, Judge(FirewallProfiles.Private, Rule(), Rule("Block")));                     // un blocage l'emporte
    }

    [Theory]
    [InlineData("App=")] [InlineData("LPort=")] [InlineData("LPort2_10=")] [InlineData("RA4=")]
    public void ARuleThatCoversTheProgramAndThePortOpensIt(string field)
    {
        var rule = field switch
        {
            "App=" => Rule(app: Exe.ToUpperInvariant()),
            "LPort=" => "v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=47800|Name=Port|",
            "LPort2_10=" => Rule(more: "LPort2_10=47000-48000|"),
            _ => Rule(more: "RA4=LocalSubnet|"),
        };
        Assert.Equal(FirewallVerdict.Open, Judge(FirewallProfiles.Private, rule));
    }

    [Fact]
    public void ARuleForSomethingElseCountsForNothing()
    {
        foreach (var rule in new[]
        {
            Rule(app: @"C:\autre.exe"), Rule(active: "FALSE"), Rule(dir: "Out"), Rule(protocol: "17"), Rule(more: "LPort=80|"), Rule(more: "Svc=autre|"), Rule(more: "RA4=203.0.113.7|"), "", "n'importe quoi", "|||=|",
        }) Assert.Equal(FirewallVerdict.NotAllowed, Judge(FirewallProfiles.Private, rule));
    }

    [Fact]
    public void TheNetworksAndTheMasterSwitchesAreTakenIntoAccount()
    {
        var allowed = new[] { Rule(more: "Profile=Private|") };
        Assert.Equal(FirewallReport.Unknown, FirewallRules.Judge(allowed, Exe, 47800, FirewallProfiles.None, All));
        Assert.Equal(FirewallVerdict.Open, FirewallRules.Judge([], Exe, 47800, FirewallProfiles.Public, FirewallProfiles.Private).Verdict);       // pare-feu éteint pour ce réseau
        Assert.Equal(FirewallVerdict.Blocked, FirewallRules.Judge(allowed, Exe, 47800, FirewallProfiles.Private, All, FirewallProfiles.Private).Verdict);   // « bloquer toutes les connexions entrantes »
        Assert.True(FirewallRules.Judge(allowed, Exe, 47800, FirewallProfiles.Public, All).IsPublic);
        Assert.Equal(new FirewallReport(FirewallVerdict.Open, false), FirewallRules.Judge(allowed, Exe, 47800, FirewallProfiles.Public | FirewallProfiles.Private, All));   // VPN : le plus favorable
    }

    /// <summary>La lecture réelle ne lève rien et n'écrit rien ; son résultat dépend de la machine.</summary>
    [Fact]
    public void ReadingTheRealStateNeverThrows()
    {
        var pc = Platform.Windows.WindowsPlatform.CreatePcInspector();
        Assert.True(Enum.IsDefined(pc.Firewall(Exe, 47800).Verdict));
        Assert.NotNull(pc.InstalledSoftware());
    }
}
