using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StreamDak;

/// <summary>Bascules à deux états (<see cref="DeckButtonStates"/>) : état affiché, bouton effectif, nouvel identifiant. Logique pure.</summary>
public static class ToggleStates
{
    /// <summary>Nouvel identifiant de bascule (12 caractères hexadécimaux).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>true si une valeur d'intégration donne l'état B : égale à <paramref name="onValue"/> (sans casse), ou « true », « 1 », « on » à défaut.</summary>
    public static bool IsOn(string? value, string? onValue)
    {
        if (value == null) return false;
        var v = value.Trim();
        return string.IsNullOrWhiteSpace(onValue)
            ? v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" || v.Equals("on", StringComparison.OrdinalIgnoreCase)
            : v.Equals(onValue.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// true si le bouton est dans l'état B : selon la source suivie si elle existe (valeur absente = état A), sinon selon l'état mémorisé.
    /// Un bouton sans bascule est toujours dans l'état A.
    /// </summary>
    public static bool IsAlternate(DeckButton b, Func<string, string?>? values, ToggleStateStore? store)
    {
        if (b.States is not { } s) return false;
        if (!string.IsNullOrWhiteSpace(s.Source)) return values != null && IsOn(values(s.Source.Trim()), s.OnValue);
        return store?.Get(s.Id) ?? false;
    }

    /// <summary>Le bouton tel qu'il s'affiche et s'exécute dans cet état : l'original pour l'état A, une copie avec les champs de l'état B sinon.</summary>
    public static DeckButton Effective(DeckButton b, bool alternate)
    {
        if (!alternate || b.States?.Alternate is not { } alt) return b;
        var copy = ConfigStore.Clone(b);
        if (alt.Label != null) copy.Label = alt.Label;
        if (!string.IsNullOrEmpty(alt.Icon)) { copy.Icon = alt.Icon; copy.ImagePath = null; }
        if (!string.IsNullOrEmpty(alt.Color)) copy.Color = alt.Color;
        if (!string.IsNullOrEmpty(alt.TextColor)) copy.TextColor = alt.TextColor;
        if (alt.Actions is { Count: > 0 }) copy.Actions = alt.Actions.Select(ConfigStore.Clone).ToList();
        return copy;
    }
}

/// <summary>
/// États mémorisés des bascules sans source (<c>state.json</c>, à côté de <c>config.json</c>) : hors configuration et hors historique d'annulation,
/// un appui n'écrit jamais <c>config.json</c> ni ne déclenche de rechargement à chaud. Écriture atomique ; un fichier illisible repart de zéro.
/// </summary>
public sealed class ToggleStateStore
{
    /// <summary>Nom du fichier, dans le dossier de configuration.</summary>
    public const string FileName = "state.json";
    readonly string _path;
    readonly object _gate = new();
    Dictionary<string, bool> _states;

    /// <summary>Magasin du dossier donné (lu tout de suite).</summary>
    public ToggleStateStore(string directory)
    {
        _path = Path.Combine(directory, FileName);
        _states = Read(_path);
    }

    static Dictionary<string, bool> Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Bascules : {FileName} illisible, états remis à zéro ({ex.Message})");
            return new();
        }
    }

    /// <summary>État B mémorisé de cette bascule.</summary>
    public bool Get(string id) { lock (_gate) return _states.TryGetValue(id, out var on) && on; }

    /// <summary>Mémorise l'état (seuls les états B sont gardés : le fichier reste petit).</summary>
    public void Set(string id, bool alternate)
    {
        lock (_gate)
        {
            if (alternate) _states[id] = true; else if (!_states.Remove(id)) return;
            try
            {
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_states));
                File.Move(tmp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Bascules : {FileName} non écrit ({ex.Message}) ; l'état reste en mémoire");
            }
        }
    }
}
