using System;
using System.IO;
using System.Threading.Tasks;
using StreamDak.Controls;
using Xunit;

// ConfigStore.Dir est global au processus : une collection qui en change (TempConfigDir) ne doit jamais tourner pendant que
// l'hôte WPF sauvegarde (sinon des sauvegardes de l'interface atterrissent dans le dossier d'un autre test).
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StreamDak.Tests;

/// <summary>Les tests qui touchent au dossier de configuration partagent un répertoire temporaire et ne tournent pas en parallèle.</summary>
[CollectionDefinition("config", DisableParallelization = true)]
public class ConfigCollection { }

public sealed class TempConfigDir : IDisposable
{
    public string Path { get; }
    readonly string _previous;

    public TempConfigDir()
    {
        _previous = ConfigStore.Dir;
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "streamdak-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
        ConfigStore.UseDirectory(Path);
        IconStore.ClearCache();
    }

    public void Dispose()
    {
        ConfigStore.UseDirectory(_previous);
        IconStore.ClearCache();
        try { Directory.Delete(Path, true); } catch { }
    }
}

/// <summary>Journal en mémoire : remplace la destination du journal le temps d'un test, puis la rétablit.</summary>
sealed class MemoryLogSink : ILogSink, IDisposable
{
    readonly ILogSink _previous = Log.Sink;
    public System.Collections.Generic.List<string> Messages { get; } = new();

    public MemoryLogSink() { Log.Sink = this; }

    public void Write(LogSeverity severity, string message, Exception? exception)
    {
        lock (Messages) Messages.Add($"{severity}: {message}{(exception == null ? "" : " | " + exception.GetType().Name)}");
    }

    public bool Contains(string text) { lock (Messages) return Messages.Exists(m => m.Contains(text)); }

    public void Dispose() => Log.Sink = _previous;
}

/// <summary>
/// Attente d'une condition, au lieu d'une durée fixe : le test repart dès qu'elle est vraie et supporte une machine lente.
/// Une durée fixe ne reste justifiée que pour vérifier que rien ne se passe, ou quand la durée est elle-même ce qui est testé.
/// </summary>
static class Eventually
{
    public static async Task<bool> True(Func<bool> condition, double seconds = 15)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) { if (DateTime.UtcNow > limit) return condition(); await Task.Delay(20); }
        return true;
    }

    /// <summary>La même chose pour une valeur lue dans une page : rend la dernière valeur lue, à vérifier par l'appelant.</summary>
    public static async Task<string> Value(Func<Task<string>> read, Func<string, bool> accepted, double seconds = 10)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var value = await read();
            if (accepted(value) || DateTime.UtcNow > limit) return value;
            await Task.Delay(30);
        }
    }

    /// <summary>La page du test est affichée et son document complet (scripts exécutés).</summary>
    public static async Task PageReady(WpfHost host, DeckWebView web, string startsWith = "http://")
    {
        Assert.True(await True(() => host.Run(() => web.CoreWebView2?.Source.StartsWith(startsWith, StringComparison.Ordinal) == true), 25), "la page n'a pas été ouverte");
        var state = await Value(() => host.Dispatcher.InvokeAsync(() => web.CoreWebView2.ExecuteScriptAsync("location.href + '|' + document.readyState")).Task.Unwrap(),
            s => s.StartsWith("\"" + startsWith, StringComparison.Ordinal) && s.EndsWith("|complete\"", StringComparison.Ordinal), 25);
        Assert.EndsWith("|complete\"", state, StringComparison.Ordinal);
    }
}

static class Samples
{
    /// <summary>Ancien format (version 1) tel qu'écrit par les versions précédentes.</summary>
    public const string LegacyJson = """
    {
      "Monitor": -1, "Fullscreen": true, "AlwaysOnTop": false, "Columns": 0, "Rows": 0, "Spacing": 14,
      "Background": "#0E1015", "Theme": "light", "IconStyle": "fluent",
      "Pages": [
        { "Name": "Média", "Hidden": false, "Buttons": [
            { "Label": "Lecture", "Icon": "Play24", "Color": "#1E7F5F", "Actions": [ { "Type": "media", "Value": "playpause", "Args": null } ] },
            { "Label": "Outils", "Icon": "Wrench24", "Color": "#6C3FD1", "Actions": [ { "Type": "page", "Value": "Outils" } ] } ] },
        { "Name": "Outils", "Hidden": true, "Buttons": [
            { "Label": "Bloc-notes", "Icon": "Notepad24", "Color": "#272B38", "Actions": [ { "Type": "launch", "Value": "notepad.exe" } ] } ] }
      ]
    }
    """;

    public static DeckButton Btn(string label, string type = "hotkey", string value = "ctrl+c") => new()
    {
        Label = label, Icon = "Star24", Actions = { new DeckAction { Type = type, Value = value } },
    };

    public static DeckDocument Doc(params string[] labels)
    {
        var cfg = new DeckConfig
        {
            Version = ConfigNormalizer.CurrentVersion, ActiveProfile = "P",
            Profiles = { new DeckProfile { Name = "P", Pages = { new DeckPage { Name = "A" }, new DeckPage { Name = "B" } } } },
        };
        foreach (var l in labels) cfg.Profiles[0].Pages[0].Buttons.Add(Btn(l));
        return new DeckDocument(cfg);
    }

    public static Place Root(int page = 0) => new("P", page);
}
