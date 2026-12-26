using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using StreamDak.Remote;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Traductions (ADR 0047) : chaque texte français du code, du XAML et de la page du téléphone existe dans chaque langue, avec les mêmes trous.</summary>
public partial class TranslationTests
{
    [GeneratedRegex(@"\{l:Tr '((?:\\.|[^'\\])*)'\}")]
    private static partial Regex XamlText();

    [GeneratedRegex(@"\{(\d+)")]
    private static partial Regex Hole();

    static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "StreamDak.csproj"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Racine du dépôt introuvable");
    }

    static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Root(), pattern, SearchOption.AllDirectories)
        .Where(f => !Path.GetRelativePath(Root(), f).Split(Path.DirectorySeparatorChar).Any(d => d is "obj" or "bin" or "tests" or "samples" or "artifacts" or ".claude"));

    static string? Constant(ExpressionSyntax e) => e switch
    {
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) => l.Token.ValueText,
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) && Constant(b.Left) is { } left && Constant(b.Right) is { } right => left + right,
        InterpolatedStringExpressionSyntax i => Format(i),
        _ => null,
    };

    /// <summary>Même texte que <c>FormattableString.Format</c>.</summary>
    static string Format(InterpolatedStringExpressionSyntax i)
    {
        int n = 0;
        return string.Concat(i.Contents.Select(c => c is InterpolatedStringTextSyntax t
            ? t.TextToken.ValueText.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal)
            : "{" + n++ + ((InterpolationSyntax)c).AlignmentClause + ((InterpolationSyntax)c).FormatClause + "}"));
    }

    static readonly Lazy<(HashSet<string> Used, HashSet<string> Literals)> Source = new(() =>
    {
        HashSet<string> used = new(StringComparer.Ordinal), literals = new(StringComparer.Ordinal);
        foreach (var file in Files("*.cs"))
            foreach (var node in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes())
            {
                if (node is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression)) literals.Add(l.Token.ValueText);
                if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "Loc" }, Name.Identifier.Text: "T" or "F" } } call
                    && Constant(call.ArgumentList.Arguments[0].Expression) is { } key) used.Add(key);
            }
        foreach (var file in Files("*.xaml"))
            foreach (Match m in XamlText().Matches(File.ReadAllText(file))) used.Add(Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\\(.)", "$1"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "Core", "Remote", "Web")).Where(f => !f.EndsWith(".png", StringComparison.Ordinal)))
            foreach (Match m in RemotePages.Token().Matches(File.ReadAllText(file))) used.Add(m.Groups[1].Value);
        return (used, literals);
    });

    public static TheoryData<string> Codes() => new(Loc.Languages.Select(l => l.Code).Where(c => c != Loc.Source));

    [Theory, MemberData(nameof(Codes))]
    public void EveryTextIsTranslated(string code)
    {
        var texts = Loc.Load(code);
        Assert.True(Source.Value.Used.Count > 2000, $"{Source.Value.Used.Count} textes lus seulement");
        var missing = Source.Value.Used.Where(k => !texts.ContainsKey(k)).Select(k => "non traduit : " + k);
        var useless = texts.Keys.Where(k => !Source.Value.Used.Contains(k) && !Source.Value.Literals.Contains(k)).Select(k => "traduction devenue inutile : " + k);
        var problems = missing.Concat(useless).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));   // la liste entière, pour tout corriger en une fois
    }

    [Theory, MemberData(nameof(Codes))]
    public void TranslationsKeepHolesAndSpaces(string code)
    {
        static IEnumerable<string> Holes(string s) => Hole().Matches(s).Select(m => m.Groups[1].Value).Distinct();
        foreach (var (fr, text) in Loc.Load(code))
        {
            Assert.False(string.IsNullOrWhiteSpace(text), fr);
            Assert.True(!Holes(text).Except(Holes(fr)).Any(), $"« {fr} » : trou inconnu dans « {text} »");
            Assert.True(char.IsWhiteSpace(fr[0]) == char.IsWhiteSpace(text[0]) && char.IsWhiteSpace(fr[^1]) == char.IsWhiteSpace(text[^1]), $"« {fr} » : espaces de bord différents dans « {text} »");
        }
    }

    /// <summary>Fichiers dont les textes restent en français : journal, plantage, mots reconnus dans une saisie ou une réponse.</summary>
    static readonly string[] FrenchFiles = ["Loc.cs", "Log.cs", "LogRedactor.cs", "CrashReport.cs", "IconSearch.cs", "IconNames.cs", "HttpWire.cs", "ExportRedactor.cs", "UpdateApplier.cs"];

    [GeneratedRegex(@"[éèêàùçôîïâûœÉÈÊÀÇ«»]")]
    private static partial Regex Accent();

    [GeneratedRegex(@"^Log\.|_log(ger)?\??\.|\.Log(Information|Warning|Error|Debug)$|^Loc\.")]
    private static partial Regex LogOrLoc();

    [GeneratedRegex(@"(?<![\w:])(?:Text|Content|ToolTip|Title|Description|Header|PlaceholderText|AutomationProperties\.\w+)=""([^""{][^""]*)""")]
    private static partial Regex XamlAttribute();

    [Fact]
    public void NoAccentedTextIsShownWithoutTranslation()
    {
        var english = Loc.Load("en");
        var found = new List<string>();
        foreach (var file in Files("*.cs").Where(f => !FrenchFiles.Contains(Path.GetFileName(f))))
            foreach (var node in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<ExpressionSyntax>())
            {
                if (node is not (LiteralExpressionSyntax or InterpolatedStringExpressionSyntax) || Constant(node) is not { } text || !Accent().IsMatch(text)) continue;
                if (english.ContainsKey(text) || text is "général" or "média") continue;   // surnoms de canaux Sonar acceptés à la saisie ; constante traduite à l'affichage
                if (node.Ancestors().Any(a => a is AttributeSyntax || a is InvocationExpressionSyntax i && LogOrLoc().IsMatch(i.Expression.ToString()))) continue;
                found.Add($"{Path.GetFileName(file)} : {text}");
            }
        foreach (var file in Files("*.xaml"))
            foreach (Match m in XamlAttribute().Matches(File.ReadAllText(file)))
                if (Accent().IsMatch(WebUtility.HtmlDecode(m.Groups[1].Value))) found.Add($"{Path.GetFileName(file)} : {m.Groups[1].Value}");
        Assert.Equal([], found);
    }

    [Theory]
    [InlineData(null, null, "fr-CA", "fr")]
    [InlineData(null, null, "en-US", "en")]
    [InlineData(null, null, "ja-JP", "en")]      // langue non proposée : anglais
    [InlineData(null, "fr", "en-US", "fr")]
    [InlineData(null, "klingon", "fr-FR", "fr")]
    [InlineData("en", "fr", "fr-FR", "en")]
    public void TheLanguageComesFromTheVariableThenTheSettingThenWindows(string? variable, string? configured, string system, string expected) =>
        Assert.Equal(expected, Loc.Choose(variable, configured, CultureInfo.GetCultureInfo(system)));

    [Fact]
    public void TheLanguageKeyIsOptionalAndNormalized()
    {
        Assert.DoesNotContain("\"Language\"", ConfigStore.Serialize(new DeckConfig()), StringComparison.Ordinal);
        var config = new DeckConfig { Language = "EN-us" };
        ConfigNormalizer.Normalize(config);
        Assert.Equal("en", config.Language);
        config.Language = "xx";
        ConfigNormalizer.Normalize(config);
        Assert.Null(config.Language);
    }

    [Fact]
    public void AWordWithTwoMeaningsHasOneTranslationEachAndShowsNoHintInFrench()
    {
        var english = Loc.Load("en");
        Assert.Equal(("Undo", "Cancel"), (english["Annuler"], english["Annuler##fermer"]));
        if (Loc.Current == Loc.Source) Assert.Equal("Annuler", Loc.T("Annuler##fermer"));
        Assert.DoesNotContain(english.Values, v => v.Contains("##", StringComparison.Ordinal));
    }

    /// <summary>Un mot enregistré dans la configuration (« entrée:Focusrite ») se comprend dans toutes les langues : il doit exister aussi hors de <c>Loc.T</c>.</summary>
    [Fact]
    public void AudioDirectionsSavedInFrenchAreReadInEveryLanguage()
    {
        var file = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Root(), "Core", "Actions", "AudioDeviceQuery.cs"))).GetRoot();
        var fixedWords = file.DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Parent?.Parent?.Parent is not InvocationExpressionSyntax).Select(l => l.Token.ValueText).ToList();
        Assert.Contains("entrée", fixedWords);
        Assert.Contains("sortie", fixedWords);
    }

    [Fact]
    public void ThePhonePageHasNoTokenLeft()
    {
        foreach (var path in new[] { "/", "/aide", "/app.js", "/manifest.webmanifest" })
        {
            var text = System.Text.Encoding.UTF8.GetString(RemotePages.Find(path)!.Body);
            Assert.DoesNotContain("[[", text, StringComparison.Ordinal);
            Assert.DoesNotContain("{lang}", text, StringComparison.Ordinal);
        }
    }
}
