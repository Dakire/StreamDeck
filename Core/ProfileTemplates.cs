using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>Un modèle de profil : des boutons prêts à l'emploi, construits à partir du catalogue d'actions.</summary>
/// <param name="Id">Identifiant stable.</param>
/// <param name="Name">Nom proposé au profil créé.</param>
/// <param name="Description">À quoi sert le modèle et ce qu'il demande (intégration à activer…).</param>
/// <param name="Icon">Icône Fluent du menu.</param>
/// <param name="Columns">Colonnes de la grille du profil créé.</param>
/// <param name="Rows">Lignes de la grille du profil créé.</param>
/// <param name="Slots">Boutons dans l'ordre de la grille : identifiant du catalogue et, au besoin, argument de la première action.</param>
public sealed record ProfileTemplate(string Id, string Name, string Description, string Icon, int Columns, int Rows, IReadOnlyList<TemplateSlot> Slots)
{
    /// <summary>Construit le profil. Un identifiant absent du catalogue (intégration retirée) laisse une case vide plutôt que d'échouer.</summary>
    public DeckProfile Build()
    {
        var buttons = new List<DeckButton>();
        foreach (var slot in Slots)
        {
            var entry = slot.CatalogId == null ? null : ActionCatalog.Find(slot.CatalogId);
            if (entry == null) { buttons.Add(new DeckButton { Blank = true }); continue; }
            var button = entry.CreateButton();
            if (slot.Label != null) button.Label = slot.Label;
            if (slot.Arg != null && button.Actions.Count > 0) button.Actions[^1].Args = slot.Arg;
            if (slot.Value != null && button.Actions.Count > 0) button.Actions[^1].Value = slot.Value;
            buttons.Add(button);
        }
        while (buttons.Count < Columns * Rows) buttons.Add(new DeckButton { Blank = true });
        return new DeckProfile
        {
            Name = Name, Columns = Columns, Rows = Rows,
            Pages = new List<DeckPage> { new() { Name = Loc.T("Accueil"), Buttons = buttons } },
        };
    }
}

/// <summary>
/// Modèles de page de l'accueil (ADR 0054). Bureautique et multimédia marchent tout de suite, sans intégration à activer ; « streaming » reprend le modèle de profil.
/// </summary>
public static class PageTemplates
{
    /// <summary>Identifiant du modèle sans bouton.</summary>
    public const string Blank = "blank";

    static TemplateSlot S(string id, string? label = null, string? value = null) => new(id, null, label, value);

    /// <summary>Tous les modèles, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<ProfileTemplate> All => new[]
    {
        new ProfileTemplate("office", Loc.T("Bureautique"), Loc.T("Copier, coller, capture, recherche, calculatrice, minuteur… Prêt tout de suite."), "Briefcase24", 4, 3, new[]
        {
            S("key.copy"), S("key.paste"), S("key.cut"), S("key.undo"),
            S("key.save"), S("sys.snip"), S("sys.search"), S("sys.explorer"),
            S("app.notepad"), S("app.calc"), S("auto.timer"), S("sys.lock"),
        }),
        new ProfileTemplate("media", Loc.T("Multimédia"), Loc.T("Lecture, volume, micro, YouTube et Spotify. Prêt tout de suite."), "Play24", 4, 3, new[]
        {
            S("media.prev"), S("media.playpause"), S("media.next"), S("media.stop"),
            S("audio.down"), S("audio.up"), S("audio.mute"), S("audio.mic"),
            S("audio.level"), S("sys.sound"), S("web.url", "YouTube", "https://www.youtube.com"), S("web.url", "Spotify", "https://open.spotify.com"),
        }),
        ProfileTemplates.Find("streaming")! with { Description = Loc.T("Scènes, micro, direct et enregistrement. Active ensuite OBS dans Paramètres › Intégrations.") },
        new ProfileTemplate(Blank, Loc.T("Page vide"), Loc.T("Aucun bouton : tu les ajoutes toi-même."), "Document24", 0, 0, Array.Empty<TemplateSlot>()),
    };

    /// <summary>Page du modèle, à son nom.</summary>
    public static DeckPage Build(ProfileTemplate template)
    {
        var page = template.Build().Pages[0];
        page.Name = template.Name;
        return page;
    }
}

/// <summary>Une case d'un modèle.</summary>
/// <param name="CatalogId">Identifiant de l'entrée du catalogue, ou null pour une case vide.</param>
/// <param name="Arg">Argument de la dernière action (nom de scène, de source…).</param>
/// <param name="Label">Titre à la place de celui du catalogue.</param>
/// <param name="Value">Valeur de la dernière action à la place de celle du catalogue.</param>
public sealed record TemplateSlot(string? CatalogId, string? Arg = null, string? Label = null, string? Value = null);

/// <summary>Modèles de profils livrés : réunions, streaming OBS, montage vidéo, simulation de vol, poste de travail.</summary>
public static class ProfileTemplates
{
    static TemplateSlot S(string id, string? arg = null, string? label = null, string? value = null) => new(id, arg, label, value);
    static readonly TemplateSlot Empty = new(null);

    /// <summary>Tous les modèles.</summary>
    public static IReadOnlyList<ProfileTemplate> All { get; } = new[]
    {
        new ProfileTemplate("meetings", Loc.T("Réunions"), Loc.T("Micro, caméra, main levée et raccrocher pour Zoom, Teams et Discord (raccourcis clavier, sans réglage)."),
            "People24", 4, 3, new[]
            {
                S("preset.zoom.mute"), S("preset.zoom.video"), S("preset.zoom.hand"), S("preset.zoom.leave"),
                S("preset.teams.mute"), S("preset.teams.video"), S("preset.teams.hand"), S("preset.teams.leave"),
                S("preset.discord.mute"), S("preset.discord.deafen"), S("audio.mute"), S("media.playpause"),
            }),
        new ProfileTemplate("streaming", Loc.T("Streaming OBS"), Loc.T("Scènes, micro, direct et enregistrement. Demande d'activer l'intégration OBS (Paramètres › Intégrations) et d'ajuster les noms de scènes."),
            "VideoClip24", 4, 3, new[]
            {
                S("obs.scene", Loc.T("Jeu"), Loc.T("Jeu")), S("obs.scene", Loc.T("Discussion"), Loc.T("Discussion")), S("obs.scene", Loc.T("Pause"), Loc.T("Pause")), S("obs.mute", Loc.T("Micro"), Loc.T("Micro")),
                S("obs.stream"), S("obs.record"), S("obs.virtualcam"), S("obs.replay"),
                S("media.playpause"), S("media.prev"), S("media.next"), S("audio.mute"),
            }),
        new ProfileTemplate("editing", Loc.T("Montage vidéo"), Loc.T("Outils de coupe de Premiere Pro et de DaVinci Resolve (raccourcis par défaut)."),
            "Cut24", 4, 3, new[]
            {
                S("preset.premiere.play"), S("preset.premiere.razor"), S("preset.premiere.select"), S("preset.premiere.cut"),
                S("preset.davinci.play"), S("preset.davinci.blade"), S("preset.davinci.select"), S("preset.davinci.save"),
                S("preset.premiere.ripple"), S("sys.snip"), S("media.playpause"), S("audio.mute"),
            }),
        new ProfileTemplate("desktop", Loc.T("Poste de travail"), Loc.T("Charge du PC, média en cours, volume et raccourcis Windows (intégration « Système Windows » pour les valeurs en direct)."),
            "Desktop24", 4, 3, new[]
            {
                S("sys.playpause", null, Loc.T("{sys.media.title:Média}")), S("sys.previous"), S("sys.next"), S("audio.mute"),
                S("audio.up"), S("audio.down"), S("sys.desktop"), S("sys.lock"),
                S("sys.snip"), S("sys.taskmgr", null, "CPU {sys.cpu} %"), S("sys.explorer"), S("sys.settings"),
            }),
    };

    /// <summary>Modèle d'après son identifiant, ou null.</summary>
    public static ProfileTemplate? Find(string? id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
}
