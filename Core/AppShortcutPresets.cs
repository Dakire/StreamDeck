using System.Collections.Generic;

namespace StreamDak;

/// <summary>
/// Raccourcis prêts à l'emploi pour des applications sans API locale (réunions, création, bureautique, jeu) : StreamDak ramène la
/// fenêtre de l'application au premier plan, attend 150 ms puis envoie son raccourci. Aucun état n'est lisible dans ce mode.
/// Les raccourcis sont ceux par défaut de chaque application ; s'ils ont été changés, la combinaison se modifie dans l'éditeur.
/// </summary>
public static class AppShortcutPresets
{
    /// <summary>Catégorie du catalogue (nom affiché seulement : rien n'est enregistré avec, les favoris et récents gardent l'identifiant de l'action).</summary>
    public static string Category => Loc.T("Raccourcis par logiciel");
    /// <summary>Icône de la catégorie.</summary>
    public const string CategoryIcon = "Keyboard24";

    static string Note => Loc.T("Raccourci par défaut de l'application. S'il a été modifié chez toi, change la combinaison dans l'éditeur.");
    static string BlenderNote => Loc.T("Les raccourcis de Blender agissent sur la zone sous la souris : garde le pointeur au-dessus de la vue 3D.");

    static CatalogAction P(string id, string app, string name, string desc, string icon, string color, string window, string hotkey,
        string? note = null, string keywords = "")
    {
        var actions = new[]
        {
            new DeckAction { Type = ActionTypes.Focus, Value = window, Args = "" },
            new DeckAction { Type = ActionTypes.Delay, Value = "150" },
            new DeckAction { Type = ActionTypes.Hotkey, Value = hotkey },
        };
        return new CatalogAction(id, Category, Loc.F($"{app} : {name}"), desc, icon, color, actions, note ?? Note, false, $"{app} {keywords}", Loc.F($"{app} : {name}"));
    }

    // Raccourci global de l'application (Discord) : pas de mise au premier plan, la fenêtre peut rester cachée
    static CatalogAction G(string id, string app, string name, string desc, string icon, string color, string hotkey, string note, string keywords = "") =>
        new(id, Category, Loc.F($"{app} : {name}"), desc, icon, color, new[] { new DeckAction { Type = ActionTypes.Hotkey, Value = hotkey } }, note, false, $"{app} {keywords}", Loc.F($"{app} : {name}"));

    /// <summary>Toutes les entrées, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<CatalogAction> Entries { get; } = new[]
    {
        // --- Zoom (raccourcis par défaut de la fenêtre de réunion) ---
        P("preset.zoom.mute", "Zoom", Loc.T("micro"), Loc.T("Coupe ou rétablit le micro (Alt+A)."), "MicOff24", "#2563EB", "Zoom", "alt+a", null, Loc.T("réunion visio")),
        P("preset.zoom.video", "Zoom", Loc.T("caméra"), Loc.T("Démarre ou arrête la vidéo (Alt+V)."), "Video24", "#2563EB", "Zoom", "alt+v", null, Loc.T("réunion visio webcam")),
        P("preset.zoom.hand", "Zoom", Loc.T("lever la main"), Loc.T("Lève ou baisse la main (Alt+Y)."), "HandLeft24", "#2563EB", "Zoom", "alt+y", null, Loc.T("réunion visio")),
        P("preset.zoom.share", "Zoom", Loc.T("partager l'écran"), Loc.T("Démarre ou arrête le partage d'écran (Alt+Maj+S)."), "ShareScreenStart24", "#2563EB", "Zoom", "alt+shift+s", null, Loc.T("réunion visio")),
        P("preset.zoom.leave", "Zoom", Loc.T("quitter"), Loc.T("Quitte la réunion (Alt+Q)."), "CallEnd24", "#BE123C", "Zoom", "alt+q", null, Loc.T("réunion visio raccrocher")),

        // --- Microsoft Teams (nouvelle version) ---
        P("preset.teams.mute", "Teams", Loc.T("micro"), Loc.T("Coupe ou rétablit le micro (Ctrl+Maj+M)."), "MicOff24", "#6264A7", "Teams", "ctrl+shift+m", null, Loc.T("réunion visio")),
        P("preset.teams.video", "Teams", Loc.T("caméra"), Loc.T("Démarre ou arrête la caméra (Ctrl+Maj+O)."), "Video24", "#6264A7", "Teams", "ctrl+shift+o", null, Loc.T("réunion visio webcam")),
        P("preset.teams.hand", "Teams", Loc.T("lever la main"), Loc.T("Lève ou baisse la main (Ctrl+Maj+K)."), "HandLeft24", "#6264A7", "Teams", "ctrl+shift+k", null, Loc.T("réunion visio")),
        P("preset.teams.share", "Teams", Loc.T("partager"), Loc.T("Ouvre le partage de contenu (Ctrl+Maj+E)."), "ShareScreenStart24", "#6264A7", "Teams", "ctrl+shift+e", null, Loc.T("réunion visio écran")),
        P("preset.teams.leave", "Teams", Loc.T("raccrocher"), Loc.T("Quitte l'appel ou la réunion (Ctrl+Maj+H)."), "CallEnd24", "#BE123C", "Teams", "ctrl+shift+h", null, Loc.T("réunion visio quitter")),

        // --- Discord (raccourcis globaux : à déclarer dans Discord › Paramètres › Raccourcis clavier). Ctrl+Maj+M / D sont les raccourcis LOCAUX de Discord
        // (seulement quand sa fenêtre a le focus) et Ctrl+Maj+M coupe aussi le micro de Teams : les boutons prêts à l'emploi envoient une combinaison libre.
        // Sans dépendance au focus ni au clavier : l'intégration Discord (RPC local), catégorie « Discord » du catalogue.
        G("preset.discord.mute", "Discord", Loc.T("micro (raccourci)"), Loc.T("Coupe ou rétablit le micro (Ctrl+Alt+Maj+M, raccourci global à déclarer dans Discord)."), "MicOff24", "#4752C4", "ctrl+alt+shift+m",
            Loc.T("Déclare la même combinaison dans Discord : Paramètres › Raccourcis clavier › Ajouter un raccourci › action « Toggle Mute » (coupure du micro). Elle fonctionne alors même quand Discord est réduit, " +
            "sauf si l'application au premier plan est exécutée en administrateur (Windows bloque les touches). Sans raccourci : intégration Discord (catégorie Discord)."), Loc.T("vocal")),
        G("preset.discord.deafen", "Discord", Loc.T("sourdine (raccourci)"), Loc.T("Coupe ou rétablit le casque (Ctrl+Alt+Maj+D, raccourci global à déclarer dans Discord)."), "Headphones24", "#4752C4", "ctrl+alt+shift+d",
            Loc.T("Déclare la même combinaison dans Discord : Paramètres › Raccourcis clavier › Ajouter un raccourci › action « Toggle Deafen » (sourdine). Sans raccourci : intégration Discord (catégorie Discord)."), Loc.T("vocal casque")),

        // --- Adobe ---
        P("preset.premiere.play", "Premiere", Loc.T("lecture"), Loc.T("Lecture ou pause du moniteur (Espace)."), "Play24", "#5B4FC9", "Premiere Pro", "space", null, Loc.T("adobe montage vidéo")),
        P("preset.premiere.razor", "Premiere", Loc.T("lame"), Loc.T("Outil Lame (C)."), "Cut24", "#5B4FC9", "Premiere Pro", "c", null, Loc.T("adobe montage couper")),
        P("preset.premiere.select", "Premiere", Loc.T("sélection"), Loc.T("Outil Sélection (V)."), "CursorHover24", "#5B4FC9", "Premiere Pro", "v", null, Loc.T("adobe montage")),
        P("preset.premiere.cut", "Premiere", Loc.T("couper ici"), Loc.T("Coupe le clip à la tête de lecture (Ctrl+K)."), "Cut24", "#5B4FC9", "Premiere Pro", "ctrl+k", null, Loc.T("adobe montage couper")),
        P("preset.premiere.ripple", "Premiere", Loc.T("supprimer et combler"), Loc.T("Supprime la sélection et comble le vide (Maj+Suppr)."), "Delete24", "#BE123C", "Premiere Pro", "shift+delete", null, Loc.T("adobe montage ripple")),
        P("preset.photoshop.brush", "Photoshop", Loc.T("pinceau"), Loc.T("Outil Pinceau (B)."), "PaintBrush24", "#0B6BB8", "Photoshop", "b", null, Loc.T("adobe retouche")),
        P("preset.photoshop.eraser", "Photoshop", Loc.T("gomme"), Loc.T("Outil Gomme (E)."), "Eraser24", "#0B6BB8", "Photoshop", "e", null, Loc.T("adobe retouche")),
        P("preset.photoshop.move", "Photoshop", Loc.T("déplacement"), Loc.T("Outil Déplacement (V)."), "ArrowMove24", "#0B6BB8", "Photoshop", "v", null, Loc.T("adobe retouche")),
        P("preset.photoshop.stamp", "Photoshop", Loc.T("tamponner le visible"), Loc.T("Fusionne les calques visibles dans un nouveau calque (Ctrl+Alt+Maj+E)."), "Layer24", "#0B6BB8", "Photoshop", "ctrl+alt+shift+e", null, Loc.T("adobe retouche calque")),

        // --- DaVinci Resolve ---
        P("preset.davinci.play", "DaVinci", Loc.T("lecture"), Loc.T("Lecture ou pause (Espace)."), "Play24", "#C2410C", "DaVinci Resolve", "space", null, Loc.T("resolve montage vidéo étalonnage")),
        P("preset.davinci.blade", "DaVinci", Loc.T("lame"), Loc.T("Outil Lame (B)."), "Cut24", "#C2410C", "DaVinci Resolve", "b", null, Loc.T("resolve montage couper")),
        P("preset.davinci.select", "DaVinci", Loc.T("sélection"), Loc.T("Outil Sélection (A)."), "CursorHover24", "#C2410C", "DaVinci Resolve", "a", null, Loc.T("resolve montage")),
        P("preset.davinci.save", "DaVinci", Loc.T("enregistrer"), Loc.T("Enregistre le projet (Ctrl+S)."), "Save24", "#C2410C", "DaVinci Resolve", "ctrl+s", null, Loc.T("resolve projet")),

        // --- Blender (la souris doit rester au-dessus de la vue 3D) ---
        P("preset.blender.mode", "Blender", Loc.T("mode objet / édition"), Loc.T("Bascule entre le mode objet et le mode édition (Tab)."), "Cube24", "#B45309", "Blender", "tab", BlenderNote, Loc.T("3d modélisation")),
        P("preset.blender.grab", "Blender", Loc.T("déplacer"), Loc.T("Déplace la sélection (G)."), "ArrowMove24", "#B45309", "Blender", "g", BlenderNote, Loc.T("3d modélisation")),
        P("preset.blender.render", "Blender", Loc.T("rendu"), Loc.T("Lance le rendu de l'image (F12)."), "Image24", "#B45309", "Blender", "f12", null, "3d"),
        P("preset.blender.undo", "Blender", Loc.T("annuler"), Loc.T("Annule la dernière opération (Ctrl+Z)."), "ArrowUndo24", "#B45309", "Blender", "ctrl+z", null, "3d"),

        // --- Office ---
        P("preset.outlook.new", "Outlook", Loc.T("nouveau message"), Loc.T("Écrit un nouveau message (Ctrl+Maj+M)."), "Mail24", "#0F6CBD", "Outlook", "ctrl+shift+m", null, Loc.T("mail courriel office")),
        P("preset.outlook.reply", "Outlook", Loc.T("répondre"), Loc.T("Répond au message sélectionné (Ctrl+R)."), "ArrowReply24", "#0F6CBD", "Outlook", "ctrl+r", null, Loc.T("mail courriel office")),
        P("preset.outlook.replyall", "Outlook", Loc.T("répondre à tous"), Loc.T("Répond à tous (Ctrl+Maj+R)."), "ArrowReplyAll24", "#0F6CBD", "Outlook", "ctrl+shift+r", null, Loc.T("mail courriel office")),
        P("preset.word.save", "Word", Loc.T("enregistrer"), Loc.T("Enregistre le document (Ctrl+S)."), "Save24", "#185ABD", "Word", "ctrl+s", null, Loc.T("office document")),
        P("preset.excel.save", "Excel", Loc.T("enregistrer"), Loc.T("Enregistre le classeur (Ctrl+S)."), "Save24", "#107C41", "Excel", "ctrl+s", null, Loc.T("office tableur")),

        // --- Star Citizen : pas de raccourcis fixes, tout dépend des assignations de l'utilisateur ---
        P("preset.starcitizen.key", "Star Citizen", Loc.T("touche"), Loc.T("Envoie une touche à Star Citizen."), "Games24", "#0369A1", "Star Citizen", "",
            Loc.T("Saisis dans « Combinaison » la touche assignée dans le jeu. Certains anti-triche ignorent les touches simulées : à essayer en fenêtré."), Loc.T("jeu vaisseau")),
    };
}
