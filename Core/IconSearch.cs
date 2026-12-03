using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamDak;

/// <summary>
/// Recherche d'icônes en français (AUDIT-3 2.3). Les icônes Fluent ont des noms anglais (« Speaker2 », « MicOff ») : un mot français est traduit en
/// fragments de noms anglais. Les emoji courants ont leurs propres mots-clés. Logique pure, sans WPF : l'interface filtre ses listes avec.
/// </summary>
public static class IconSearch
{
    /// <summary>Mot français (replié, sans accents) → fragments de noms d'icônes Fluent (en minuscules).</summary>
    static readonly Dictionary<string, string[]> French = new(StringComparer.Ordinal)
    {
        ["son"] = new[] { "speaker", "volume" }, ["volume"] = new[] { "speaker" }, ["haut-parleur"] = new[] { "speaker" }, ["enceinte"] = new[] { "speaker" },
        ["micro"] = new[] { "mic" }, ["muet"] = new[] { "mute", "speakeroff", "micoff" }, ["couper"] = new[] { "mute", "cut" },
        ["camera"] = new[] { "camera", "video" }, ["webcam"] = new[] { "camera", "video" }, ["video"] = new[] { "video" }, ["film"] = new[] { "movie", "filmstrip" },
        ["ecran"] = new[] { "desktop", "screen", "display" }, ["bureau"] = new[] { "desktop" }, ["fenetre"] = new[] { "window" }, ["plein ecran"] = new[] { "fullscreen" },
        ["dossier"] = new[] { "folder" }, ["fichier"] = new[] { "document" }, ["document"] = new[] { "document" },
        ["maison"] = new[] { "home" }, ["accueil"] = new[] { "home" }, ["reglages"] = new[] { "settings" }, ["parametres"] = new[] { "settings" },
        ["clavier"] = new[] { "keyboard" }, ["souris"] = new[] { "cursor" }, ["lumiere"] = new[] { "lightbulb", "brightness" }, ["lampe"] = new[] { "lightbulb" },
        ["luminosite"] = new[] { "brightness" }, ["jeu"] = new[] { "games", "xbox" }, ["manette"] = new[] { "xbox", "games" },
        ["musique"] = new[] { "music" }, ["lecture"] = new[] { "play" }, ["pause"] = new[] { "pause" }, ["suivant"] = new[] { "next" }, ["precedent"] = new[] { "previous" },
        ["stop"] = new[] { "stop" }, ["arret"] = new[] { "stop", "power" }, ["enregistrer"] = new[] { "record", "save" }, ["sauvegarder"] = new[] { "save" },
        ["direct"] = new[] { "live", "broadcast" }, ["diffusion"] = new[] { "broadcast", "live" }, ["stream"] = new[] { "live", "broadcast" },
        ["discussion"] = new[] { "chat" }, ["message"] = new[] { "chat", "mail" }, ["courriel"] = new[] { "mail" }, ["mail"] = new[] { "mail" },
        ["calendrier"] = new[] { "calendar" }, ["agenda"] = new[] { "calendar" }, ["horloge"] = new[] { "clock" }, ["heure"] = new[] { "clock" },
        ["minuteur"] = new[] { "timer" }, ["chrono"] = new[] { "timer" }, ["alarme"] = new[] { "alert" }, ["notification"] = new[] { "alert" },
        ["etoile"] = new[] { "star" }, ["favori"] = new[] { "star" }, ["coeur"] = new[] { "heart" }, ["personne"] = new[] { "person" }, ["utilisateur"] = new[] { "person" },
        ["equipe"] = new[] { "people" }, ["telephone"] = new[] { "phone" }, ["appel"] = new[] { "call" }, ["lien"] = new[] { "link" },
        ["web"] = new[] { "globe" }, ["site"] = new[] { "globe" }, ["internet"] = new[] { "globe" }, ["recherche"] = new[] { "search" }, ["chercher"] = new[] { "search" },
        ["verrou"] = new[] { "lock" }, ["verrouiller"] = new[] { "lock" }, ["cle"] = new[] { "key" }, ["mot de passe"] = new[] { "password", "key" },
        ["capture"] = new[] { "screenshot", "camera" }, ["copier"] = new[] { "copy" }, ["coller"] = new[] { "clipboard" }, ["annuler"] = new[] { "arrowundo" },
        ["retablir"] = new[] { "arrowredo" }, ["poubelle"] = new[] { "delete" }, ["supprimer"] = new[] { "delete" }, ["ajouter"] = new[] { "add" }, ["plus"] = new[] { "add" },
        ["moins"] = new[] { "subtract" }, ["fleche"] = new[] { "arrow" }, ["haut"] = new[] { "arrowup" }, ["bas"] = new[] { "arrowdown" },
        ["gauche"] = new[] { "arrowleft" }, ["droite"] = new[] { "arrowright" }, ["retour"] = new[] { "arrowleft", "arrowundo" },
        ["batterie"] = new[] { "battery" }, ["reseau"] = new[] { "wifi", "network" }, ["wifi"] = new[] { "wifi" }, ["imprimante"] = new[] { "print" }, ["imprimer"] = new[] { "print" },
        ["code"] = new[] { "code" }, ["programmation"] = new[] { "code" }, ["terminal"] = new[] { "codeblock", "window" }, ["outils"] = new[] { "wrench", "toolbox" }, ["outil"] = new[] { "wrench" },
        ["meteo"] = new[] { "weather" }, ["soleil"] = new[] { "weathersunny" }, ["lune"] = new[] { "weathermoon" }, ["nuit"] = new[] { "weathermoon" },
        ["carte"] = new[] { "map" }, ["voiture"] = new[] { "vehicle" }, ["panier"] = new[] { "cart" }, ["achat"] = new[] { "cart" }, ["argent"] = new[] { "money" },
        ["image"] = new[] { "image" }, ["photo"] = new[] { "image", "camera" }, ["casque"] = new[] { "headphones", "headset" }, ["eclair"] = new[] { "flash" },
        ["fusee"] = new[] { "rocket" }, ["drapeau"] = new[] { "flag" }, ["epingle"] = new[] { "pin" }, ["partager"] = new[] { "share" },
        ["telecharger"] = new[] { "arrowdownload" }, ["envoyer"] = new[] { "send" }, ["eteindre"] = new[] { "power" }, ["alimentation"] = new[] { "power" },
        ["redemarrer"] = new[] { "arrowsync", "arrowclockwise" }, ["actualiser"] = new[] { "arrowsync" }, ["zoom"] = new[] { "zoom" }, ["livre"] = new[] { "book" },
        ["note"] = new[] { "note" }, ["tache"] = new[] { "task" }, ["liste"] = new[] { "list" }, ["graphique"] = new[] { "chart", "databar" },
        ["cadeau"] = new[] { "gift" }, ["cloche"] = new[] { "alert" }, ["pouce"] = new[] { "thumblike" }, ["sourire"] = new[] { "emoji" }, ["animal"] = new[] { "animal" },
    };

    /// <summary>Emoji proposés, avec leurs mots-clés français (repliés, sans accents).</summary>
    public static readonly IReadOnlyList<(string Emoji, string Keywords)> Emoji = new (string, string)[]
    {
        ("🎮", "jeu manette console"), ("🎧", "casque musique son"), ("🎤", "micro chant voix"), ("🔇", "muet couper son"), ("🔊", "son volume haut-parleur"),
        ("🎵", "musique note"), ("▶️", "lecture play"), ("⏸️", "pause"), ("⏭️", "suivant"), ("⏮️", "precedent"), ("⏹️", "stop arret"), ("⏺️", "enregistrer enregistrement"),
        ("📷", "photo camera capture"), ("🎥", "video camera film"), ("📺", "television ecran"), ("💻", "ordinateur portable pc"), ("🖥️", "ecran bureau pc"),
        ("⌨️", "clavier"), ("🖱️", "souris"), ("🖨️", "imprimante imprimer"), ("📁", "dossier"), ("📄", "document fichier"), ("📝", "note ecrire"),
        ("📅", "calendrier agenda date"), ("⏰", "alarme reveil heure"), ("⏱️", "chrono minuteur"), ("🔔", "notification cloche alerte"), ("💬", "discussion message chat"),
        ("📧", "mail courriel"), ("📞", "telephone appel"), ("🌐", "web internet site"), ("🔍", "recherche chercher loupe"), ("🔒", "verrou verrouiller"),
        ("🔑", "cle mot de passe"), ("⚙️", "reglages parametres"), ("🛠️", "outils"), ("💡", "lumiere lampe idee"), ("🔋", "batterie"), ("📶", "reseau wifi"),
        ("🏠", "maison accueil"), ("⭐", "etoile favori"), ("❤️", "coeur amour"), ("👍", "pouce ok"), ("✅", "valider ok fait"), ("❌", "annuler non fermer"),
        ("⚠️", "attention alerte"), ("🔥", "feu"), ("⚡", "eclair rapide"), ("🚀", "fusee lancer"), ("🎯", "cible objectif"), ("🏆", "trophee victoire"),
        ("☕", "cafe pause"), ("🍕", "pizza manger"), ("🌙", "lune nuit"), ("☀️", "soleil jour meteo"), ("🌧️", "pluie meteo"), ("📈", "graphique hausse"),
        ("💰", "argent"), ("🛒", "panier achat"), ("🚗", "voiture"), ("✈️", "avion voyage"), ("🎁", "cadeau"), ("😀", "sourire content"), ("😎", "cool lunettes"),
        ("🐱", "chat animal"), ("🐶", "chien animal"), ("📌", "epingle"), ("🔗", "lien"), ("🗑️", "poubelle supprimer"), ("➕", "ajouter plus"), ("🔄", "actualiser redemarrer"),
    };

    /// <summary>
    /// Fragments à chercher dans les noms d'icônes Fluent pour <paramref name="query"/> : la requête elle-même (en anglais, « mail ») et les traductions des mots
    /// français dont elle est le début (« mic » trouve « micro », donc « mic »). Vide si la requête est vide.
    /// </summary>
    public static IReadOnlyList<string> Fragments(string? query)
    {
        var q = ActionCatalog.Fold(query ?? "").Trim();
        if (q.Length == 0) return Array.Empty<string>();
        var result = new List<string> { q.Replace(" ", "", StringComparison.Ordinal) };
        foreach (var (word, english) in French)
            if (word.StartsWith(q, StringComparison.Ordinal) || (q.Length >= 4 && word.Length >= 4 && q.StartsWith(word, StringComparison.Ordinal)))
                result.AddRange(english);
        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>true si le nom d'icône Fluent (« Speaker224 ») correspond à l'un des fragments.</summary>
    public static bool Matches(string symbolName, IReadOnlyList<string> fragments)
    {
        foreach (var f in fragments)
            if (symbolName.Contains(f, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Emoji dont un mot-clé commence par un mot de la requête ; tous sans requête.</summary>
    public static IEnumerable<string> FindEmoji(string? query)
    {
        var words = ActionCatalog.Fold(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Emoji.Select(e => e.Emoji);
        return Emoji.Where(e => words.All(w => e.Keywords.Split(' ').Any(k => k.StartsWith(w, StringComparison.Ordinal)))).Select(e => e.Emoji);
    }
}
