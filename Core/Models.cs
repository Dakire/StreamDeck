using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StreamDak;

/// <summary>Contenu de config.json (format <see cref="ConfigNormalizer.CurrentVersion"/>) : réglages globaux et profils.</summary>
public class DeckConfig
{
    /// <summary>Version du format. 1 (ou absente) : ancien format avec <c>Pages</c> à la racine ; 2 : <c>Profiles</c>.</summary>
    public int Version { get; set; } = 1;
    /// <summary>Index de l'écran (0 = premier). -1 = auto : premier écran secondaire s'il existe.</summary>
    public int Monitor { get; set; } = -1;
    /// <summary>Identifiant Windows de l'écran choisi (\\.\DISPLAY2) : prioritaire sur <see cref="Monitor"/>, dont l'index change quand on rebranche un écran.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MonitorDevice { get; set; }
    /// <summary>
    /// Niveau du journal choisi dans Paramètres › Diagnostic : <c>debug</c>, <c>warning</c> ; absent = information. La variable d'environnement
    /// <c>STREAMDAK_LOG_LEVEL</c> reste prioritaire (AUDIT-3, lot 7).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogLevel { get; set; }
    /// <summary>Langue de l'interface (« fr », « en »…) ; absente = langue de Windows (ADR 0047). Lue au démarrage.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; set; }
    /// <summary>true = plein écran sur l'écran cible ; false = fenêtre (utile pour tester).</summary>
    public bool Fullscreen { get; set; } = true;
    /// <summary>true = reste au-dessus des autres fenêtres. Par défaut non.</summary>
    public bool AlwaysOnTop { get; set; }
    /// <summary>Colonnes / lignes de la grille. 0 = automatique selon la résolution (≈ 20 cases en FHD).</summary>
    public int Columns { get; set; }
    /// <summary>Lignes de la grille ; 0 = automatique selon la résolution.</summary>
    public int Rows { get; set; }
    /// <summary>Espacement entre les touches, en unités indépendantes de la résolution (DIP).</summary>
    public double Spacing { get; set; } = 14;
    /// <summary>Fond du deck ; la valeur par défaut (<see cref="ConfigNormalizer.DefaultBackground"/>) affiche le fond nuancé du thème.</summary>
    public string Background { get; set; } = "#0E1015";
    /// <summary>Thème : "system" (suit Windows), "dark", "light" ou "amoled" (sombre à fond noir).</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Couleurs choisies par l'utilisateur par-dessus le thème (clés de <see cref="ThemeOverrideKeys"/>, valeurs #RRGGBB) ; absent = couleurs du thème (ADR 0034).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? ThemeOverrides { get; set; }
    /// <summary>Délai (s) sans geste avant qu'une page web activée redevienne passive, de 5 à 300 ; 0 ou absent = 30 s.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int WebIdleExitSeconds { get; set; }
    /// <summary>true = le déplacement de boutons par appui long hors édition est désactivé (activé par défaut).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LiftDragDisabled { get; set; }
    /// <summary>Durée de l'appui long qui soulève un bouton (ms), de 300 à 1500 ; 0 ou absent = 500.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int LiftDelayMs { get; set; }
    /// <summary>true = le balayage horizontal de la grille ne change pas de page (activé par défaut, ADR 0036).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SwipePagesDisabled { get; set; }
    /// <summary>"fluent" : les emojis connus sont affichés avec l'icône Fluent équivalente ; "emoji" : tels quels.</summary>
    public string IconStyle { get; set; } = "fluent";
    /// <summary>Lance StreamDak à l'ouverture de session Windows (clé Run de l'utilisateur).</summary>
    public bool StartWithWindows { get; set; }
    /// <summary>Supprime les animations (en plus du réglage Windows « Effets d'animation »).</summary>
    public bool ReduceMotion { get; set; }
    /// <summary>
    /// Mode économie : animations coupées, relevés des intégrations et des widgets ralentis, WebView2 en mémoire basse. Facultatif : absent = désactivé.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EconomyMode { get; set; }
    /// <summary>Nombre maximal de sauvegardes automatiques conservées (1 à 100) ; absent = 15. Voir <see cref="ConfigStore.LimitOf"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BackupLimit { get; set; }
    /// <summary>Largeur du panneau du mode édition (DIP) choisie en le tirant ; absent = largeur proportionnelle à la fenêtre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CatalogWidth { get; set; }
    /// <summary>Hauteur de l'ancien inspecteur du mode édition ; plus utilisée depuis le panneau unique (ADR 0056), gardée pour relire les fichiers existants.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? InspectorHeight { get; set; }
    /// <summary>Ancien catalogue replié ; plus utilisé (ADR 0056), gardé pour relire les fichiers existants.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CatalogCollapsed { get; set; }
    /// <summary>Ancien inspecteur replié ; plus utilisé (ADR 0056), gardé pour relire les fichiers existants.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InspectorCollapsed { get; set; }
    /// <summary>Taille de la fenêtre des paramètres (DIP) à la dernière fermeture ; absent = taille par défaut.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SettingsWidth { get; set; }
    /// <summary>Hauteur de la fenêtre des paramètres (DIP) à la dernière fermeture.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SettingsHeight { get; set; }
    /// <summary>true = télécommande du téléphone activée (réseau local, chiffrée, téléphones appairés seulement ; ADR 0045). Désactivée par défaut.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RemoteEnabled { get; set; }
    /// <summary>Port de la télécommande, de 1024 à 65535 ; 0 ou absent = 47800.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RemotePort { get; set; }
    /// <summary>Nom du profil affiché sur le deck.</summary>
    public string? ActiveProfile { get; set; }
    /// <summary>Identifiants du catalogue d'actions mis en favoris.</summary>
    public List<string> Favorites { get; set; } = new();
    /// <summary>
    /// Ordre choisi des intégrations (identifiants), dans les paramètres et le catalogue. Absent tant qu'on n'a pas réordonné ; les intégrations qui n'y figurent pas
    /// viennent ensuite, dans leur ordre d'origine, et un identifiant inconnu est ignoré.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? IntegrationOrder { get; set; }
    /// <summary>Identifiants du catalogue d'actions récemment ajoutés (le plus récent en premier).</summary>
    public List<string> Recents { get; set; } = new();
    /// <summary>Profils, dans l'ordre de l'éditeur ; au moins un après normalisation.</summary>
    public List<DeckProfile> Profiles { get; set; } = new();
    /// <summary>
    /// Réglages des intégrations (OBS, Hue…) par identifiant. Absent tant qu'aucune n'est configurée. Les secrets (mots de
    /// passe, jetons) n'y figurent jamais : ils sont dans le magasin chiffré de l'utilisateur.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, IntegrationConfig>? Integrations { get; set; }

    /// <summary>Ancien format (version 1). Lu pour migration vers <see cref="Profiles"/>, jamais réécrit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DeckPage>? Pages { get; set; }
}

/// <summary>Réglages non secrets d'une intégration.</summary>
public class IntegrationConfig
{
    /// <summary>true : StreamDak se connecte au démarrage et se reconnecte si la connexion se perd.</summary>
    public bool Enabled { get; set; }
    /// <summary>Valeurs des champs de l'intégration (adresse, port…), par clé de champ.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Values { get; set; }
}

/// <summary>Un profil : ses pages, son format de grille et l'application qui l'affiche automatiquement.</summary>
public class DeckProfile
{
    /// <summary>Nom unique (sans distinction de casse), visé par les actions « profile ».</summary>
    public string Name { get; set; } = Loc.T("Profil");
    /// <summary>Colonnes / lignes de ce profil (format de l'appareil). 0 = réglage global de la configuration.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Columns { get; set; }
    /// <summary>Lignes de la grille de ce profil ; 0 = réglage global.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Rows { get; set; }
    /// <summary>Nom du programme (ex. « chrome ») : le profil s'affiche automatiquement quand cette application est au premier plan.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppMatch { get; set; }
    /// <summary>Pages du profil, au moins une après normalisation.</summary>
    public List<DeckPage> Pages { get; set; } = new();
}

/// <summary>Une page : une grille de boutons, affichée en onglet sauf si elle est masquée.</summary>
public class DeckPage
{
    /// <summary>Nom unique dans le profil, visé par les actions « page ».</summary>
    public string Name { get; set; } = Loc.T("Page");
    /// <summary>Page non listée dans la barre d'onglets (accessible via une action "page").</summary>
    public bool Hidden { get; set; }
    /// <summary>Cases dans l'ordre de la grille. Une case <see cref="DeckButton.Blank"/> est un emplacement vide.</summary>
    public List<DeckButton> Buttons { get; set; } = new();

    /// <summary>Type de page : absent = grille de boutons ; <see cref="PageKinds.Web"/> = une page web qui remplit tout l'espace central.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
    /// <summary>Adresse (http ou https) affichée par une page <see cref="PageKinds.Web"/>. Les boutons de la page sont conservés, masqués.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; set; }

    /// <summary>Zoom d'une page web en pourcentage (25 à 500) ; 0 (absent) = 100 %.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Zoom { get; set; }

    /// <summary>Interaction d'une page web avec la souris et le doigt (<see cref="WebInputModes"/>) ; absent = toucher direct (ADR 0037), « touch » = toucher pour activer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WebInput { get; set; }

    /// <summary>
    /// Valeur écrite de <see cref="BadgeEnabled"/> : absente (null) quand le badge est affiché, comme le défaut ; seul « false » est écrit. Un défaut vrai ne peut pas
    /// s'omettre avec <c>WhenWritingDefault</c> (le défaut du type est faux), d'où ce champ à trois états, sous la clé <c>BadgeEnabled</c> du fichier.
    /// </summary>
    [JsonPropertyName("BadgeEnabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? BadgeEnabledStored { get; set; }

    /// <summary>
    /// Le badge de notifications de cette page web est affiché (défaut : oui). Sans effet sur une page de boutons. Pour modifier avec annulation :
    /// <see cref="DeckDocument.SetPageBadgeEnabled"/>.
    /// </summary>
    [JsonIgnore]
    public bool BadgeEnabled { get => BadgeEnabledStored ?? true; set => BadgeEnabledStored = value ? null : false; }

    /// <summary>true : le nombre de cette page n'entre pas dans le total des notifications (défaut : non).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BadgeExcludeFromTotal { get; set; }

    /// <summary>true pour une page web (<see cref="Kind"/> = <see cref="PageKinds.Web"/>).</summary>
    [JsonIgnore]
    public bool IsWeb => string.Equals(Kind, PageKinds.Web, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Types de page (<see cref="DeckPage.Kind"/>).</summary>
public static class PageKinds
{
    /// <summary>Page web en plein cadre (WebView2 isolé, comme le widget web : ADR 0017 et 0018).</summary>
    public const string Web = "web";

    /// <summary>Type connu (en minuscules) ou null pour une grille de boutons (absent ou inconnu).</summary>
    public static string? Normalize(string? kind) => string.Equals(kind?.Trim(), Web, StringComparison.OrdinalIgnoreCase) ? Web : null;
}

/// <summary>Un bouton du deck : apparence, étapes, ou contenu s'il s'agit d'un dossier.</summary>
public class DeckButton
{
    /// <summary>Titre ; peut contenir des modèles dynamiques ({time}, {date}, {timer}).</summary>
    public string Label { get; set; } = "";
    /// <summary>Nom d'icône Fluent (« Play24 »), emoji ou court texte affiché au-dessus du libellé.</summary>
    public string Icon { get; set; } = "";
    /// <summary>Couleur du bouton (#RRGGBB) : pastille pleine et corps teinté de la touche.</summary>
    public string Color { get; set; } = "#334155";
    /// <summary>Étapes exécutées dans l'ordre ; vide pour une horloge ou un dossier.</summary>
    public List<DeckAction> Actions { get; set; } = new();

    /// <summary>Emplacement vide (conserve les positions des cases voisines).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Blank { get; set; }

    /// <summary>
    /// Raccourci clavier global qui déclenche ce bouton depuis n'importe quelle application (« ctrl+alt+f1 », « f13 »). Absent = aucun. Exige un modificateur,
    /// sauf pour F13 à F24 ; voir <see cref="StreamDak.Hotkeys.GlobalHotkeyPlan"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GlobalHotkey { get; set; }
    /// <summary>Masque le titre sur le bouton.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideTitle { get; set; }
    /// <summary>Absent : titre sous l'icône. "top", "middle" ou "bottom" : titre superposé à cette hauteur.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TitlePosition { get; set; }
    /// <summary>Couleur du texte et de l'icône (défaut : blanc).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TextColor { get; set; }
    /// <summary>Nom d'une image importée (dossier Icons de la configuration) affichée à la place de l'icône.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImagePath { get; set; }
    /// <summary>"cover" (défaut, remplit le bouton) ou "contain" (image entière).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImageFit { get; set; }
    /// <summary>Dossier : ce bouton ouvre une grille de sous-boutons au lieu de lancer des actions.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFolder { get; set; }
    /// <summary>Contenu du dossier (dans l'ordre de la grille), si <see cref="IsFolder"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DeckButton>? Children { get; set; }
    /// <summary>Widget affiché à la place d'un bouton : « clock », « agenda » ou « web » (voir <see cref="WidgetTypes"/>). Absent pour un bouton ordinaire.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Widget { get; set; }
    /// <summary>Réglages du widget, par clé (voir <see cref="WidgetOptionKeys"/>) : format de l'heure, nombre d'événements, adresse de la page…</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? WidgetOptions { get; set; }
    /// <summary>Largeur d'un widget en cases (0 ou 1 : une case). Les cases recouvertes à droite doivent être vides.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ColSpan { get; set; }
    /// <summary>Hauteur d'un widget en cases (0 ou 1 : une case). Les cases recouvertes en dessous doivent être vides.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RowSpan { get; set; }
    /// <summary>Bascule à deux états (micro coupé / actif…) : second aspect, actions, et éventuellement la valeur d'intégration suivie. Absent : bouton ordinaire.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeckButtonStates? States { get; set; }
}

/// <summary>
/// Bascule à deux états (AUDIT-3 lot 9, clé facultative validée le 2 décembre 2026, ADR 0042). L'état A est le bouton lui-même ; l'état B
/// (<see cref="Alternate"/>) remplace ce qu'il renseigne. Sans <see cref="Source"/>, chaque appui réussi fait passer à l'autre état, mémorisé hors de
/// <c>config.json</c> (<c>state.json</c>) ; avec une source, l'état suit la valeur d'une intégration (« discord.mute »).
/// </summary>
public class DeckButtonStates
{
    /// <summary>Identifiant stable de la bascule (clé de <c>state.json</c>) ; créé par <c>ConfigNormalizer</c> s'il manque.</summary>
    public string Id { get; set; } = "";
    /// <summary>Aspect et actions de l'état B ; un champ absent reprend celui du bouton.</summary>
    public DeckButtonState Alternate { get; set; } = new();
    /// <summary>Valeur d'intégration suivie (« intégration.clé », comme dans un titre) : l'état B est affiché quand elle vaut <see cref="OnValue"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }
    /// <summary>Valeur de la source qui donne l'état B (absente : « true », « 1 » ou « on »).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OnValue { get; set; }
}

/// <summary>Ce que l'état B d'une bascule change : chaque champ absent reprend celui du bouton.</summary>
public class DeckButtonState
{
    /// <summary>Titre de l'état B.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; set; }
    /// <summary>Icône de l'état B (nom Fluent, emoji ou texte).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; set; }
    /// <summary>Couleur de fond de l'état B.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; set; }
    /// <summary>Couleur du texte de l'état B.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TextColor { get; set; }
    /// <summary>Actions lancées par un appui dans l'état B (absent : les mêmes que l'état A, cas d'un raccourci qui bascule déjà tout seul).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DeckAction>? Actions { get; set; }
}

/// <summary>Une étape d'un bouton. <see cref="Type"/> est l'un des identifiants de <see cref="ActionTypes"/>.</summary>
public class DeckAction
{
    /// <summary>hotkey | text | media | launch | script | url | page | profile | delay | focus (Value = programme ou titre ; Args = programme à lancer si absent)</summary>
    public string Type { get; set; } = "";
    /// <summary>Paramètre principal (combinaison, programme, adresse, nom de page…) ; son sens dépend du type.</summary>
    public string Value { get; set; } = "";
    /// <summary>Paramètre secondaire facultatif (arguments, corps de requête, niveau de volume…).</summary>
    public string? Args { get; set; }
    /// <summary>Requête web : en-têtes personnalisés, un « Nom: valeur » par ligne (voir <see cref="StreamDak.Actions.HttpHeaderSpec"/>). Absent = aucun.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Headers { get; set; }
    /// <summary>Requête web : méthode (GET, POST, PUT, PATCH, DELETE). Absent = GET sans corps, POST avec un corps.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Method { get; set; }
    /// <summary>Nombre d'exécutions de l'étape, de 2 à 100 ; 0 ou absent = une fois (ADR 0049, <see cref="StreamDak.Actions.StepRepeat"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Repeat { get; set; }
    /// <summary>Pause entre deux exécutions (ms), jusqu'à 10 000 ; 0 ou absent = 50 ms. Sans effet si l'étape n'est pas répétée.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RepeatDelay { get; set; }
    /// <summary>Condition d'exécution, évaluée quand vient le tour de l'étape ; absente = toujours exécutée.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeckCondition? Condition { get; set; }
}

/// <summary>Condition d'une étape (ADR 0049) : une seule, dans la liste fermée <see cref="StreamDak.Actions.ConditionTypes"/>. Aucune expression, aucun code.</summary>
public class DeckCondition
{
    /// <summary>foreground | running | data | toggle</summary>
    public string Type { get; set; } = "";
    /// <summary>Programme, donnée d'intégration (« discord.mute ») ou identifiant de bascule ; vide pour la bascule de la touche elle-même.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; set; }
    /// <summary>Valeur attendue d'une donnée (absente : « true », « 1 » ou « on »).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Expected { get; set; }
    /// <summary>true : l'étape s'exécute quand la condition n'est pas remplie.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Not { get; set; }
}
