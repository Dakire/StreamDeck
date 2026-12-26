# Format de configuration

StreamDak enregistre tout dans un seul fichier JSON, `config.json`. Il est lisible et modifiable à la main : toute
modification enregistrée est appliquée sans redémarrer (rechargement à chaud).

- **Dossier** : `%APPDATA%\StreamDak`, ou celui de la variable d'environnement `STREAMDAK_DATA_DIR` (essais). Un ancien dossier
  `%APPDATA%\TouchDeck` est déplacé vers le nouveau au premier lancement (ADR 0018) ; l'ancienne variable `TOUCHDECK_DATA_DIR` reste acceptée.
- **Version du format** : `2` (`ConfigNormalizer.CurrentVersion`).
- **Code** :
  - modèle : `Models.cs` ;
  - lecture et écriture : `Core/ConfigStore.cs` ;
  - migration et réparation : `Core/ConfigNormalizer.cs`.

## Fichiers du dossier

| Élément | Rôle |
|---|---|
| `config.json` | Configuration. Créée au premier lancement (`ConfigStore.DefaultConfig`). |
| `Icons\` | Images importées, en PNG, nommées par le hachage de leur contenu (`IconStore`). Aucun autre nom n'est jamais lu. |
| `Backups\config-<date>-<n>.json` | Sauvegardes : au démarrage, avant un import ou une restauration, et à la demande (Paramètres). Une sauvegarde identique à la précédente n'est pas recréée. Les 15 dernières sont conservées. |
| `config.v1.backup.json` | Copie intacte d'un fichier de l'ancien format, faite une seule fois avant la migration. |
| `config.invalide-<date>.json` | Copie d'un `config.json` illisible au démarrage, conservée avant toute réécriture. |
| `config.avant-chiffrement.json` | Copie en clair faite avant le premier chiffrement des requêtes web, supprimée au démarrage suivant si tout se relit (ADR 0050). |
| `state.json` | État des bascules à deux états sans valeur suivie (`{ "identifiant": true }`), hors de `config.json` et de l'historique d'annulation (ADR 0042). |
| `crashes\` | Rapports de plantage locaux, sans secret (5 au plus) ; rien n'est envoyé. |
| `streamdak.log` | Journal de diagnostic (Serilog) : démarrage, erreurs, actions en échec, changements d'écran. Au-delà de 1 Mo, un nouveau fichier est ouvert (`streamdak_001.log`…) ; les 3 derniers sont conservés. |

## Structure

```mermaid
classDiagram
    direction LR
    class DeckConfig {
        int Version
        int Monitor
        string? MonitorDevice
        string? LogLevel
        string? Language
        bool Fullscreen
        bool AlwaysOnTop
        int Columns
        int Rows
        double Spacing
        string Background
        string Theme
        string IconStyle
        bool StartWithWindows
        bool ReduceMotion
        string? ActiveProfile
        List~string~ Favorites
        List~string~ Recents
    }
    class DeckProfile {
        string Name
        int Columns
        int Rows
        string? AppMatch
    }
    class DeckPage {
        string Name
        bool Hidden
    }
    class DeckButton {
        string Label
        string Icon
        string Color
        bool Blank
        bool HideTitle
        string? TitlePosition
        string? TextColor
        string? ImagePath
        string? ImageFit
        bool IsFolder
    }
    class DeckButtonStates {
        string Id
        DeckButtonState Alternate
        string? Source
        string? OnValue
    }
    class DeckAction {
        string Type
        string Value
        string? Args
        string? Method
        string? Headers
        int Repeat
        int RepeatDelay
    }
    class DeckCondition {
        string Type
        string? Value
        string? Expected
        bool Not
    }
    DeckConfig "1" *-- "1..*" DeckProfile : Profiles
    DeckProfile "1" *-- "1..*" DeckPage : Pages
    DeckPage "1" *-- "*" DeckButton : Buttons
    DeckButton "1" *-- "*" DeckAction : Actions
    DeckAction "1" *-- "0..1" DeckCondition : Condition
    DeckButton "1" *-- "*" DeckButton : Children (dossier)
    DeckButton "1" *-- "0..1" DeckButtonStates : States (bascule)
```

### Racine (`DeckConfig`)

| Clé | Type | Défaut | Rôle |
|---|---|---|---|
| `Version` | entier | `2` | Version du format. Absente ou `1` : ancien format, migré au chargement. |
| `Monitor` | entier | `-1` | Index de l'écran du deck ; `-1` = premier écran secondaire, sinon l'écran principal. |
| `MonitorDevice` | texte | absent | Identifiant Windows de l'écran (`\\.\DISPLAY2`). Il prime sur `Monitor`, dont l'index change quand on rebranche un écran. |
| `Language` | texte | absent | Langue de l'interface (`fr`, `en`), lue au démarrage ; absente ou inconnue = langue de Windows. La variable `STREAMDAK_LANGUAGE` reste prioritaire (ADR 0047). |
| `LogLevel` | texte | absent | Niveau du journal : `debug` (détaillé) ou `warning` (court) ; absent = information. Toute autre valeur est ramenée à « absent ». La variable `STREAMDAK_LOG_LEVEL` reste prioritaire (ADR 0039). |
| `Fullscreen` | booléen | `true` | Plein écran sur la zone de travail de l'écran cible (la barre des tâches reste visible). |
| `AlwaysOnTop` | booléen | `false` | Le deck reste au-dessus des autres fenêtres. |
| `Columns`, `Rows` | entiers | `0` | Grille des profils en format automatique ; `0` = selon la résolution. Bornés de 0 à 20. |
| `Spacing` | nombre | `14` | Espacement entre les touches, en DIP. Borné de 0 à 80. |
| `Background` | couleur | `#0E1015` | Fond du deck. La valeur par défaut affiche le fond nuancé du thème ; une autre couleur donne un fond uni. |
| `Theme` | texte | `system` | `system` (suit Windows), `dark`, `amoled` (sombre à fond noir) ou `light`. Une nouvelle configuration est créée en `dark`. |
| `IconStyle` | texte | `fluent` | `fluent` : les emojis connus s'affichent en icônes Fluent ; `emoji` : tels quels. |
| `StartWithWindows` | booléen | | Reflet du lancement à l'ouverture de session. C'est la clé Run du registre qui fait foi. |
| `ReduceMotion` | booléen | `false` | Supprime les animations, en plus du réglage de Windows. |
| `EconomyMode` | booléen | absent | Mode économie : animations coupées, relevés des intégrations et des widgets ralentis, pages web en mémoire basse. |
| `BackupLimit` | entier 1 à 100 | absent (= 15) | Nombre de sauvegardes automatiques conservées ; les plus anciennes sont supprimées à la sauvegarde suivante. |
| `CatalogWidth` | nombre | absent | Largeur du panneau du mode édition (DIP), 200 à 1000 ; hors de cet intervalle la clé est ignorée (`ConfigNormalizer`). |
| `InspectorHeight` | nombre | absent | Avant la 2.4.0, hauteur de l'inspecteur (160 à 900) ; conservée, sans effet. |
| `CatalogCollapsed`, `InspectorCollapsed` | booléen | absent | Avant la 2.4.0, panneaux repliés ; conservés, sans effet. |
| `SettingsWidth`, `SettingsHeight` | nombre | absent | Taille de la fenêtre des paramètres (DIP), 560 à 4000 sur la largeur, 520 à 4000 sur la hauteur. |
| `RemoteEnabled` | booléen | absent | Télécommande du téléphone allumée (ADR 0045). Un import ou une restauration garde la valeur du PC. |
| `RemotePort` | entier | absent (= 47800) | Port de la télécommande, 1024 à 65535 ; hors de cet intervalle la clé est ignorée. |
| `ActiveProfile` | texte | premier profil | Profil affiché sur le deck. |
| `Favorites`, `Recents` | listes | `[]` | Identifiants d'actions du catalogue. Les récents sont limités à 12. |
| `Profiles` | liste | | Profils, au moins un après normalisation. |
| `IntegrationOrder` | liste de textes | absent | Ordre des intégrations (identifiants) dans les paramètres et le catalogue ; les absentes suivent dans leur ordre d'origine, un identifiant inconnu est ignoré. |
| `Integrations` | dictionnaire | absent | Réglages **non secrets** par identifiant d'intégration : `{ "Enabled": bool, "Values": { clé: texte } }`. Les secrets sont dans `secrets.dat` (DPAPI), jamais ici. |

### Profil (`DeckProfile`)

| Clé | Défaut | Rôle |
|---|---|---|
| `Name` | `Profil` | Nom unique, sans distinction de casse ; visé par les actions `profile`. |
| `Columns`, `Rows` | absents (`0`) | Format de grille du profil ; `0` = réglage global. |
| `AppMatch` | absent | Nom d'un programme (`chrome`). Le profil s'affiche quand ce programme est au premier plan. Un programme ne déclenche qu'un seul profil. |
| `Pages` | | Pages, au moins une. |

### Page (`DeckPage`)

| Clé | Défaut | Rôle |
|---|---|---|
| `Name` | `Page` | Nom unique dans le profil ; visé par les actions `page`. |
| `Hidden` | `false` | Page absente des onglets du deck, mais accessible par une action `page`. |
| `Buttons` | `[]` | Cases dans l'ordre de la grille, de gauche à droite puis de haut en bas. |
| `Kind` | absent | `web` : la page affiche `Url` sur tout l'espace central, sans grille (les `Buttons` sont conservés, masqués). Absent ou inconnu : grille de boutons. |
| `Url` | absent | Adresse `http` ou `https` d'une page `web`. Ignorée pour une grille. |
| `Zoom` | absent (`100 %`) | Zoom d'une page `web`, en % (25 à 500). Absent à 100 %. |
| `WebInput` | absent (`interactive`) | Interaction d'une page `web` avec la souris et le doigt : `interactive` (toucher direct : la page reçoit le premier toucher ; défaut, non écrit, ADR 0037), `touch` (toucher pour activer, écrit), `passive` (affichage seul). Jusqu'à la 1.4.1, l'absence valait `touch`. |
| `BadgeEnabled` | `true` | Affiche le badge de notifications de la page ; seul `false` est écrit (ADR 0022). |
| `BadgeExcludeFromTotal` | absent | Exclut le badge de cette page du total de la pastille de la barre des tâches. |

### Bouton (`DeckButton`)

| Clé | Défaut | Rôle |
|---|---|---|
| `Label` | `""` | Titre. Peut contenir des modèles : `{time}`, `{date}`, `{time:HH:mm:ss}`, `{date:dddd d MMMM}`, `{timer}`. |
| `Icon` | `""` | Nom d'icône Fluent (`Play24`), emoji ou texte court. |
| `Color` | `#334155` | Couleur du bouton : pastille pleine et corps teinté de la touche. |
| `Actions` | `[]` | Étapes exécutées dans l'ordre. Un bouton sans action dont le titre contient `{time}` ou `{date}` sert d'horloge. |
| `Blank` | absent | Case vide qui garde la position de ses voisines. |
| `HideTitle` | absent | Masque le titre. |
| `TitlePosition` | absent | `top`, `middle` ou `bottom` : titre superposé. Absent : titre sous l'icône. |
| `TextColor` | absent | Couleur du texte et de l'icône (défaut : blanc). |
| `ImagePath` | absent | Nom d'une image du dossier `Icons\` (hachage + `.png`). |
| `ImageFit` | absent | `cover` (remplit la touche, défaut) ou `contain` (image entière). |
| `IsFolder`, `Children` | absents | Dossier et son contenu, sur 8 niveaux au maximum. |
| `Widget` | absent | `clock`, `agenda`, `web`, `cpu` ou `ram` : le bouton est un widget (affichage, pas d'action). Identifiant inconnu : ignoré. |
| `WidgetOptions` | absent | Réglages du widget : `seconds`, `hour12`, `date` (horloge), `count`, `days` (agenda), `url` (page web, http ou https), `zoom` (page web, 25 à 500), `source` (niveau audio : `sonar:game`, `windows:capture:Focusrite`, `discord:input`, `discord:output`), `shape` (niveau audio : `vertical` ou `horizontal`, absent = roue), `input` (page web : `touch` pour « toucher pour activer », `passive` ; absent ou `interactive` = toucher direct, ADR 0037), `sources` (mélangeur : cibles séparées par une virgule, absent = cinq canaux Sonar), `reset` (niveau audio et mélangeur : niveau de réinitialisation 0 à 100), et les réglages des widgets de données (`url`, `count`…). |
| `ColSpan`, `RowSpan` | absents (une case) | Largeur et hauteur d'un widget en cases (1 à 8). Les cases recouvertes doivent être vides. |
| `GlobalHotkey` | absent | Raccourci clavier global qui déclenche le bouton depuis n'importe quelle application (un modificateur obligatoire, sauf F13 à F24). |
| `States` | absent | Bascule à deux états (ADR 0042) : `Id` (créé s'il manque, renouvelé pour une copie), `Alternate` (état B : `Label`, `Icon`, `Color`, `TextColor`, `Actions`, chacun facultatif ; absent = celui du bouton), `Source` (valeur d'intégration suivie, « `discord.mute` ») et `OnValue` (valeur de l'état B ; absente : `true`, `1` ou `on`). Retirée d'un dossier ou d'un widget. Sans `Source`, chaque appui réussi bascule et l'état est gardé dans `state.json`. |

Les clés marquées « absent » ne sont écrites que si elles ont une valeur (`JsonIgnore(WhenWritingDefault/Null)`) : le
fichier reste léger et lisible.

### Étape (`DeckAction`)

`Type` est une clé stable : l'une des valeurs de `ActionTypes` (`Core/ActionTypes.cs`). Le tableau des types, avec le
sens de `Value` et `Args`, est dans le [README](../README.md#types-dactions). Clés facultatives des requêtes web : `Method` (`GET`, `POST`, `PUT`, `PATCH`, `DELETE`) et `Headers` (un `Nom: valeur` par ligne, 20 au plus ; `Host`, `Content-Length` et consorts refusés).

Répétition et condition (ADR 0049), pour tous les types, réglables dans « Options de l'étape » de l'inspecteur :

| Clé | Défaut | Rôle |
|---|---|---|
| `Repeat` | absent (une fois) | Nombre d'exécutions, 2 à 100. Sans effet sur `launch`, `script`, `url`, `focus`, `page`, `profile` et `timer`. |
| `RepeatDelay` | absent (`50`) | Pause entre deux exécutions, en ms (10 000 au plus). Retirée si l'étape n'est pas répétée. |
| `Condition` | absent (toujours) | `{ "Type", "Value", "Expected", "Not" }`. `Type` : `foreground` ou `running` (programme dans `Value`), `data` (donnée d'intégration, comparée à `Expected`, absente : `true`, `1` ou `on`), `toggle` (identifiant `States.Id` ; absent : la touche elle-même ; vraie dans l'état B). `Not` : `true` inverse. |

```json
{ "Type": "discord", "Value": "mute", "Condition": { "Type": "data", "Value": "discord.mute", "Not": true } }
```

Une condition inconnue ou incomplète fait échouer l'étape ; une donnée inconnue la fait sauter, même avec `Not`. Une version antérieure à la 2.2.0 ignore ces trois clés :
elle exécute l'étape une fois, **sans condition**, et ne les réécrit pas.

**Secrets des requêtes web** (ADR 0050) : dans une étape `http`, `Value`, `Headers` et `Args` sont chiffrés pour le compte Windows courant quand ils peuvent contenir un secret ;
ils commencent alors par `$protected$1$`. Pour en changer un à la main, remplacer toute la valeur par le texte en clair : il est accepté, puis chiffré environ 2 s après le
rechargement (un éditeur de texte resté ouvert signale que le fichier a changé). Sur un autre PC ou un autre compte, ces valeurs sont illisibles : elles sont conservées,
l'étape est en erreur et il faut les ressaisir. L'inspecteur montre alors des champs vides « à ressaisir » ; un champ laissé vide garde sa valeur chiffrée.

À l'export (`.streamdak`), les URL de webhook Discord, Slack et Teams, les en-têtes `Authorization`, `X-Api-Key`, `Cookie` et les paramètres d'URL `token`, `key`,
`secret`, `password`, `sig` ainsi que les jetons reconnus dans le corps sont remplacés par `A_RESSAISIR` ; une étape qui le contient est signalée en erreur et ne part pas tant qu'il n'est pas ressaisi.

## Cycle de vie

```mermaid
flowchart TD
    A[Démarrage] --> B{config.json existe ?}
    B -- non --> C[DefaultConfig, écrit sur disque]
    B -- oui --> D[Lecture JSON]
    D -- JSON invalide --> E[Copie config.invalide-date.json<br/>configuration par défaut<br/>message au démarrage]
    D -- ancien format --> F[Copie config.v1.backup.json<br/>migration vers Profiles<br/>réécriture]
    D -- format 2 --> G[Normalisation : listes nulles,<br/>noms vides ou en double, bornes]
    F --> G
    C --> H[DeckDocument]
    E --> H
    G --> H
    H --> I[Sauvegarde dans Backups]
    H -- modification --> J[Sauvegarde automatique 300 ms<br/>fichier temporaire + File.Replace]
    K[Modification externe de config.json] --> L{Écriture de StreamDak ?<br/>hachage identique}
    L -- oui --> M[Ignorée]
    L -- non --> N[Rechargement à chaud<br/>refusé sans perte si invalide]
    N --> H
```

- **Écriture atomique** : le JSON est écrit dans `config.json.tmp`, puis substitué par `File.Replace`. Un arrêt pendant
  l'écriture laisse l'ancien fichier intact.
- **Nos propres écritures** sont reconnues par le hachage du contenu : le surveillant de fichier ne recharge pas ce que
  StreamDak vient d'écrire.
- **Un fichier invalide n'est jamais écrasé** sans en garder une copie.

## Migrations

| De | Vers | Ce qui change |
|---|---|---|
| `2`, avant la 2.2.0 | `2` | Les secrets des requêtes web sont chiffrés sur place. Copie intacte dans `config.avant-chiffrement.json` jusqu'au démarrage suivant (ADR 0050). |
| Sans `Version` ou `1` (`Pages` à la racine) | `2` | `Pages` devient le profil « Principal » dans `Profiles`. Aucune autre clé n'est renommée ni supprimée. Copie intacte dans `config.v1.backup.json`. |

Réparations faites à chaque chargement, sans rien supprimer de valide :
- les listes nulles deviennent vides ;
- un profil ou une page sans nom reçoit « Profil n » ou « Page n » ;
- les noms en double sont rendus uniques ;
- les grilles et l'espacement sont bornés ;
- un thème inconnu devient `system` ;
- les répétitions d'une étape et leur pause sont bornées ;
- le profil actif est rattaché à un profil existant ;
- une position de titre ou un ajustement d'image inconnu est retiré ;
- un dossier plus profond que 8 niveaux est vidé dans le dernier dossier autorisé.

Les noms rendus uniques et les dossiers ignorés produisent un avertissement ; le premier est affiché au démarrage.
Les autres réparations sont silencieuses.

> **Dossiers trop profonds** : au-delà du 8ᵉ niveau d'imbrication, le contenu est remonté à la fin du dernier dossier
> autorisé (les boutons existants gardent leur position, les dossiers excédentaires sont vidés), avec un avertissement.
> Aucun bouton n'est supprimé. L'éditeur ne permet pas de créer une telle profondeur ; le cas ne concerne qu'un fichier
> modifié à la main.

## Faire évoluer le format

Règles du dépôt (voir `AGENTS.md`) :

1. Toute nouvelle clé a une valeur par défaut et `JsonIgnore(WhenWritingDefault/Null)` : un ancien fichier reste lisible
   et un nouveau fichier ne s'alourdit pas.
2. Aucune clé n'est renommée ni supprimée sans migration dans `ConfigNormalizer` et sans test dans `ConfigStoreTests`.
3. Un changement de format est validé avec le mainteneur avant d'être codé. On incrémente alors `CurrentVersion` et on
   ajoute une ligne au tableau des migrations ci-dessus.
4. Les valeurs de `ActionTypes`, `PageTargets` et `AudioCommands` sont figées par `FormatKeysTests`.

## Exemple minimal

```json
{
  "Version": 2,
  "Theme": "dark",
  "ActiveProfile": "Principal",
  "Profiles": [
    {
      "Name": "Principal",
      "Columns": 5,
      "Rows": 3,
      "Pages": [
        {
          "Name": "Accueil",
          "Buttons": [
            { "Label": "Copier", "Icon": "Copy24", "Color": "#334155",
              "Actions": [ { "Type": "hotkey", "Value": "ctrl+c" } ] },
            { "Label": "{time}", "Icon": "Clock24", "Color": "#334155", "Actions": [] },
            { "Blank": true },
            { "Label": "Réunion", "Icon": "Video24", "Color": "#7C3AED",
              "Actions": [
                { "Type": "focus", "Value": "Teams", "Args": "ms-teams.exe" },
                { "Type": "delay", "Value": "150" },
                { "Type": "hotkey", "Value": "ctrl+shift+m" }
              ] }
          ]
        }
      ]
    }
  ]
}
```

Les clés absentes prennent leur valeur par défaut. Les clés inconnues sont ignorées à la lecture.
