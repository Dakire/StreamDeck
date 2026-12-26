using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace StreamDak.Remote;

/// <summary>Ce que le téléphone affiche : la page montrée par le deck. Aucune action, aucune adresse, aucun réglage n'y figure.</summary>
public sealed class RemoteView
{
    /// <summary>Couleurs du thème, par nom de variable CSS.</summary>
    public Dictionary<string, string> Theme { get; init; } = new();
    /// <summary>true pour un thème sombre.</summary>
    public bool Dark { get; init; }
    /// <summary>Profil affiché.</summary>
    public string Profile { get; init; } = "";
    /// <summary>Noms des profils.</summary>
    public IReadOnlyList<string> Profiles { get; init; } = Array.Empty<string>();
    /// <summary>Onglets des pages visibles.</summary>
    public IReadOnlyList<RemoteTab> Tabs { get; init; } = Array.Empty<RemoteTab>();
    /// <summary>Chemin des dossiers ouverts, vide à la racine d'une page.</summary>
    public string Path { get; init; } = "";
    /// <summary>true dans un dossier : le bouton « Retour » est proposé.</summary>
    public bool InFolder { get; init; }
    /// <summary>Sous-page affichée (à partir de 0).</summary>
    public int Sub { get; init; }
    /// <summary>Nombre de sous-pages.</summary>
    public int Subs { get; init; }
    /// <summary>Colonnes de la grille du deck.</summary>
    public int Columns { get; init; }
    /// <summary>Lignes de la grille du deck.</summary>
    public int Rows { get; init; }
    /// <summary>Raison pour laquelle les appuis sont suspendus (deck en cours de modification…), ou null.</summary>
    public string? Blocked { get; init; }
    /// <summary>Message de la barre d'état du deck, ou null.</summary>
    public string? Status { get; init; }
    /// <summary>true si ce message est une erreur.</summary>
    public bool StatusIsError { get; init; }
    /// <summary>Cases occupées, dans l'ordre de la grille.</summary>
    public IReadOnlyList<RemoteTile> Tiles { get; init; } = Array.Empty<RemoteTile>();

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    /// <summary>Forme envoyée au téléphone, sur une seule ligne (exigé par le flux d'événements).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Options);
}

/// <summary>Onglet d'une page.</summary>
/// <param name="Index">Rang de la page dans le profil.</param>
/// <param name="Text">Nom affiché.</param>
/// <param name="Active">true pour la page affichée.</param>
/// <param name="Badge">Badge de notifications, ou null.</param>
public sealed record RemoteTab(int Index, string Text, bool Active, string? Badge);

/// <summary>Case du deck vue par le téléphone.</summary>
public sealed class RemoteTile
{
    /// <summary>Identité du bouton pour cette exécution de StreamDak ; 0 pour un widget (affichage seul).</summary>
    public int Id { get; init; }
    /// <summary>Case d'ancrage.</summary>
    public int Cell { get; init; }
    /// <summary>Largeur en cases.</summary>
    public int Width { get; init; } = 1;
    /// <summary>Hauteur en cases.</summary>
    public int Height { get; init; } = 1;
    /// <summary>Nom lu par le lecteur d'écran.</summary>
    public string Name { get; init; } = "";
    /// <summary>Titre, ou null s'il est masqué.</summary>
    public string? Label { get; init; }
    /// <summary>"stack", "top", "middle" ou "bottom".</summary>
    public string? TitleMode { get; init; }
    /// <summary>Icône de la police Fluent.</summary>
    public string? Glyph { get; init; }
    /// <summary>Emoji ou texte court.</summary>
    public string? Emoji { get; init; }
    /// <summary>Nom de l'image du bouton.</summary>
    public string? Image { get; init; }
    /// <summary>true si l'image remplit la touche.</summary>
    public bool Cover { get; init; }
    /// <summary>Fond de la touche (couleur CSS).</summary>
    public string Fill { get; init; } = "";
    /// <summary>Pastille d'icône, ou null si l'icône est posée sur le fond.</summary>
    public string? Plate { get; init; }
    /// <summary>Couleur de l'icône.</summary>
    public string? Ink { get; init; }
    /// <summary>Couleur du titre.</summary>
    public string? Text { get; init; }
    /// <summary>Badge de notifications.</summary>
    public string? Badge { get; init; }
    /// <summary>Voyant : "on", "off" ou null.</summary>
    public string? State { get; init; }
    /// <summary>"running", "stoppable" (en cours, un appui l'arrête), "success", "error" ou null.</summary>
    public string? Run { get; init; }
    /// <summary>true pour un dossier.</summary>
    public bool Folder { get; init; }
    /// <summary>true si l'intégration visée est injoignable, ou si la touche n'a pas d'action.</summary>
    public bool Dimmed { get; init; }
    /// <summary>Avancement d'un minuteur ou d'une jauge (0 à 1).</summary>
    public double? Progress { get; init; }
    /// <summary>Widget : valeur en grand.</summary>
    public string? Value { get; init; }
    /// <summary>Widget : détail sous la valeur.</summary>
    public string? Detail { get; init; }
}

/// <summary>
/// Seules demandes qu'un téléphone peut faire. Il n'y a volontairement ni action libre, ni édition, ni ouverture de fenêtre :
/// un bouton est désigné par son identité et doit être affiché sur le deck.
/// </summary>
public enum RemoteCommandKind
{
    /// <summary>Appuyer sur un bouton affiché.</summary>
    Press,
    /// <summary>Afficher une page (rang).</summary>
    Page,
    /// <summary>Afficher un profil (nom).</summary>
    Profile,
    /// <summary>Afficher une sous-page (rang).</summary>
    Sub,
    /// <summary>Remonter d'un dossier.</summary>
    Back,
}

/// <summary>Demande d'un téléphone.</summary>
/// <param name="Kind">Nature.</param>
/// <param name="Number">Identité du bouton, rang de la page ou de la sous-page.</param>
/// <param name="Name">Nom du profil.</param>
public sealed record RemoteCommand(RemoteCommandKind Kind, int Number = 0, string? Name = null)
{
    /// <summary>Lit une demande ; null si elle n'est pas exactement l'une des formes attendues.</summary>
    public static RemoteCommand? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("do", out var what) || what.ValueKind != JsonValueKind.String) return null;
            int? number = root.TryGetProperty("n", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var value) ? value : null;
            string? name = root.TryGetProperty("name", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            return what.GetString() switch
            {
                "press" when number is > 0 and var id => new(RemoteCommandKind.Press, id),
                "page" when number is >= 0 and var page => new(RemoteCommandKind.Page, page),
                "sub" when number is >= 0 and var sub => new(RemoteCommandKind.Sub, sub),
                "profile" when !string.IsNullOrEmpty(name) => new(RemoteCommandKind.Profile, 0, name),
                "back" => new(RemoteCommandKind.Back),
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Le deck vu par le serveur de la télécommande. Les membres sont appelés depuis n'importe quel thread.</summary>
public interface IRemoteDeck
{
    /// <summary>Vue courante (<see cref="RemoteView.ToJson"/>).</summary>
    Task<string> SnapshotAsync();
    /// <summary>La vue a changé : nouvelle vue.</summary>
    event Action<string>? Changed;
    /// <summary>Exécute une demande ; false si elle ne vise rien d'affiché ou si le deck est en cours de modification.</summary>
    Task<bool> ExecuteAsync(RemoteCommand command);
    /// <summary>Au moins un téléphone regarde le deck (true), ou plus aucun.</summary>
    void SetWatched(bool watched);
    /// <summary>Image d'un bouton d'après son nom, ou null.</summary>
    byte[]? Image(string name);
    /// <summary>Police des icônes Fluent.</summary>
    byte[] IconFont { get; }
}
