using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using StreamDak.Integrations;
using StreamDak.Integrations.ElgatoLight;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Plugins de test : copie d'une intégration livrée, ou bibliothèque compilée contre un StreamDak.Core d'une version choisie.</summary>
static class PluginSamples
{
    public static string Copy(string root, string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.Copy(typeof(ElgatoLightIntegration).Assembly.Location, Path.Combine(folder, name + ".dll"));
        return folder;
    }

    /// <summary>Bibliothèque qui référence un faux StreamDak.Core de cette version.</summary>
    public static byte[] Compile(string name, string coreVersion, string core = "namespace StreamDak.Integrations { public interface IIntegration { } }",
        string plugin = "public class P : StreamDak.Integrations.IIntegration { }")
    {
        var runtime = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        byte[] Emit(string assembly, string source, params MetadataReference[] references)
        {
            var output = new MemoryStream();
            var result = CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(output);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            return output.ToArray();
        }
        var fakeCore = Emit("StreamDak.Core", $"[assembly: System.Reflection.AssemblyVersion(\"{coreVersion}\")] {core}", runtime);
        return Emit(name, plugin, runtime, MetadataReference.CreateFromImage(fakeCore));
    }

    public static string Install(string root, string name, byte[] library)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.WriteAllBytes(Path.Combine(folder, name + ".dll"), library);
        return folder;
    }

    public static bool IsLoaded(string name) => AssemblyLoadContext.All.Any(c => c.Name == "plugin:" + name);
}

/// <summary>Accord donné à un plugin (ADR 0051) : lié à l'empreinte montrée, relue au moment d'autoriser ; version de l'interface ; manifeste lu comme une donnée.</summary>
public class PluginConsentTests
{
    [Fact]
    public void ThePluginIsDescribedAndAuthorizedWithoutEverBeingLoaded()
    {
        using var dir = new TempConfigDir();
        var folder = PluginSamples.Copy(dir.Path, "LampeDecrite");
        File.WriteAllText(Path.Combine(folder, PluginManifest.FileName), """{ "name": "Ma lampe", "author": "Moi", "version": "1.2", "description": "Allume." }""");

        var plugin = Assert.Single(PluginInventory.Read(dir.Path).Plugins);
        Assert.Equal(("LampeDecrite", PluginConsent.None, null), (plugin.Name, plugin.Consent, plugin.Problem));
        Assert.Equal(new PluginManifest("Ma lampe", "Moi", "1.2", "Allume."), plugin.Manifest);
        Assert.False(File.Exists(Path.Combine(dir.Path, PluginTrust.FileName)));          // lire n'autorise rien et n'écrit rien

        Assert.True(PluginTrust.Authorize(dir.Path, "LampeDecrite", plugin.Hash));
        Assert.Equal(PluginConsent.Given, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Consent);
        Assert.False(PluginSamples.IsLoaded("LampeDecrite"));

        File.WriteAllText(Path.Combine(folder, PluginManifest.FileName), "{}");                 // la présentation n'est pas du code : l'accord tient
        Assert.Equal(PluginConsent.Given, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Consent);

        PluginTrust.Revoke(dir.Path, "LampeDecrite");
        Assert.Equal(PluginConsent.None, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Consent);
        Assert.Empty(PluginLoader.Load(dir.Path, PluginTrust.Open(dir.Path)));
    }

    [Fact]
    public void AFileReplacedBetweenTheDisplayAndTheAgreementIsNotAuthorized()
    {
        using var dir = new TempConfigDir();
        var folder = PluginSamples.Copy(dir.Path, "Lampe");
        var shown = Assert.Single(PluginInventory.Read(dir.Path).Plugins).Hash;
        File.WriteAllBytes(Path.Combine(folder, "Ajout.dll"), [1, 2, 3]);

        Assert.False(PluginTrust.Authorize(dir.Path, "Lampe", shown));
        Assert.False(PluginTrust.Authorize(dir.Path, "Lampe", ""));
        Assert.Equal(PluginConsent.None, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Consent);

        File.Delete(Path.Combine(folder, "Ajout.dll"));
        Assert.True(PluginTrust.Authorize(dir.Path, "Lampe", shown));
        File.WriteAllBytes(Path.Combine(folder, "Ajout.dll"), [1, 2, 3]);                       // modifié juste après l'accord
        Assert.Equal(PluginConsent.Changed, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Consent);
        Assert.Empty(PluginLoader.Load(dir.Path, PluginTrust.Open(dir.Path)));
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("[]")]
    public void AnUnreadableTrustListIsNeverOverwritten(string content)
    {
        using var dir = new TempConfigDir();
        PluginSamples.Copy(dir.Path, "Lampe");
        var file = Path.Combine(dir.Path, PluginTrust.FileName);
        File.WriteAllText(file, content);

        var listing = PluginInventory.Read(dir.Path);
        Assert.False(listing.TrustListIsValid);
        Assert.Throws<InvalidDataException>(() => PluginTrust.Authorize(dir.Path, "Lampe", listing.Plugins[0].Hash));
        Assert.Throws<InvalidDataException>(() => PluginTrust.Revoke(dir.Path, "Lampe"));
        Assert.Equal(content, File.ReadAllText(file));
    }

    [Fact]
    public void ANullEntryOfTheTrustListIsNotAnAgreementAndDoesNotStopTheStart()
    {
        using var dir = new TempConfigDir();
        PluginSamples.Copy(dir.Path, "Lampe");
        File.WriteAllText(Path.Combine(dir.Path, PluginTrust.FileName), """{ "Lampe": null }""");
        Assert.Empty(PluginLoader.Load(dir.Path, PluginTrust.Open(dir.Path)));
    }

    [Theory]
    [InlineData("99.0.0.0", "compilé pour StreamDak 99.0.0, plus récent que cette version")]
    [InlineData("1.9.4.0", "compilé pour StreamDak 1.9.4, trop ancien")]
    public void APluginBuiltForAnotherVersionIsRefusedWithAPreciseMessageEvenWhenAuthorized(string core, string expected)
    {
        using var dir = new TempConfigDir();
        var folder = PluginSamples.Install(dir.Path, "Autre", PluginSamples.Compile("Autre", core));
        Assert.Contains(expected, Assert.Single(PluginInventory.Read(dir.Path).Plugins).Problem);

        PluginTrust.Open(dir.Path).TrustAndSave([("Autre", PluginTrust.FolderHash(folder))]);
        var report = PluginLoader.LoadAll(dir.Path, PluginTrust.Open(dir.Path));

        Assert.Empty(report.Loaded);
        Assert.Contains(expected, report.ProblemOf("Autre", PluginTrust.FolderHash(folder)));
        Assert.Null(report.ProblemOf("Autre", "AUTRE CONTENU"));
        Assert.False(PluginSamples.IsLoaded("Autre"));
    }

    [Fact]
    public void VersionsFromTheOldestSupportedOneToTheCurrentOneAreAccepted()
    {
        var current = PluginApi.Current;
        Assert.True(PluginApi.Oldest <= current);
        Assert.Null(PluginApi.Incompatibility(PluginSamples.Compile("A", PluginApi.Oldest + ".0")));
        Assert.Null(PluginApi.Incompatibility(PluginSamples.Compile("B", current.ToString())));
        Assert.Null(PluginApi.Incompatibility(File.ReadAllBytes(typeof(ElgatoLightIntegration).Assembly.Location)));
        Assert.NotNull(PluginApi.Incompatibility(PluginSamples.Compile("C", "2.4.0.0"), new Version(2, 3, 9, 0)));
        Assert.Contains("StreamDak.Core", PluginApi.Incompatibility(File.ReadAllBytes(typeof(IIntegration).Assembly.Location)));   // ne se référence pas elle-même
        Assert.Contains(".NET", PluginApi.Incompatibility([1, 2, 3]));
    }

    [Fact]
    public void AMissingTypeOfTheContractIsReportedAsAnIncompatibility()
    {
        using var dir = new TempConfigDir();
        var library = PluginSamples.Compile("Perime", PluginApi.Current.ToString(),
            "namespace StreamDak.Integrations { public interface IIntegration { } public class TypeRetire { } }", "public class P : StreamDak.Integrations.TypeRetire, StreamDak.Integrations.IIntegration { }");
        var folder = PluginSamples.Install(dir.Path, "Perime", library);
        var report = PluginLoader.LoadAll(dir.Path);
        Assert.Empty(report.Loaded);
        Assert.StartsWith("incompatible avec cette version de StreamDak", report.ProblemOf("Perime", PluginTrust.FolderHash(folder)));
    }

    [Fact]
    public void TheManifestIsBoundedAndCannotImitateTheTextsAroundIt()
    {
        static PluginManifest? Parse(string json) => PluginManifest.Parse(Encoding.UTF8.GetBytes(json));
        var hostile = Parse("""{ "name": "Lampe\nEmpreinte SHA-256 : 0000\u202E\u200B", "author": "   ", "version": 3, "description": "d" }""")!;
        Assert.Equal("Lampe Empreinte SHA-256 : 0000", hostile.Name);                          // une seule ligne, sans caractère invisible
        Assert.Null(hostile.Author);
        Assert.Null(hostile.Version);
        Assert.True(Parse("{ \"description\": \"" + new string('x', 5000) + "\" }")!.Description!.Length <= 301);
        Assert.Null(Parse("{}"));
        Assert.Null(Parse("[]"));

        using var dir = new TempConfigDir();
        Assert.Null(PluginManifest.Read(dir.Path));                                               // absent
        File.WriteAllText(Path.Combine(dir.Path, PluginManifest.FileName), "{ pas du json");
        Assert.Null(PluginManifest.Read(dir.Path));
        File.WriteAllText(Path.Combine(dir.Path, PluginManifest.FileName), "{\"name\":\"" + new string('x', 70_000) + "\"}");
        Assert.Null(PluginManifest.Read(dir.Path));
    }
}
