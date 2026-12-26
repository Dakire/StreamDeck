# StreamDak

Tableau de bord de raccourcis façon Stream Deck pour Windows, pensé pour un écran tactile secondaire.
Usage visé : perso, pro IT et gaming.

Chaque bouton lance une ou plusieurs actions : raccourci clavier, saisie de texte, touche média,
programme, script, URL, requête web (webhook), micro et volume, minuteur, changement de page ou de profil, délai,
mise au premier plan d'une fenêtre. Un bouton peut aussi afficher l'heure ou la date, ou basculer entre deux états
(micro actif / coupé), au doigt ou en suivant OBS, Discord ou Teams. Version actuelle : **2.4.0** ([nouveautés](CHANGELOG.md)).

![Le deck, thème sombre](docs/images/deck-dark.png)

| Thème clair | Mode édition (un seul panneau, à droite) | Curseurs verticaux Sonar (1 × 2) |
|---|---|---|
| ![Deck, thème clair](docs/images/deck-light.png) | ![Mode édition](docs/images/editeur-dark.png) | ![Curseurs verticaux](docs/images/curseurs-sonar.png) |

| Paramètres (sections et recherche) | Sélection multiple en mode édition |
|---|---|
| ![Paramètres](docs/images/parametres-dark.png) | ![Sélection multiple](docs/images/selection-dark.png) |

*Captures rendues hors écran par le harnais de tests, en mode simulation (d'où le badge « Simulation »).*

## Installer

Télécharge `StreamDak-<version>-self-contained-Setup.exe` (runtime .NET inclus) ou `…-framework-dependent-Setup.exe` (léger) dans les
[Releases](https://github.com/Dakire/StreamDeck/releases). Dossier au choix, raccourcis Bureau et menu Démarrer, lancement avec Windows en option, mise à jour sur place,
désinstallation propre ; **tes profils restent dans `%AppData%\StreamDak`**, jamais dans le dossier d'installation. Détails, choix d'Inno Setup, signature : [Installation](docs/INSTALLATION.md).
Paramètres › **Mises à jour** : *Rechercher des mises à jour*, notes de version, *Installer maintenant* / *Plus tard* / *Ignorer cette version*, canal bêta, vérification
automatique (une fois par jour, même si StreamDak reste ouvert ; désactivable). Rien ne s'installe sans ton accord ; le fichier téléchargé est vérifié (SHA-256 de `checksums.txt`, signature) avant d'être lancé.
Au premier lancement, un accueil en quatre étapes propose l'écran, le thème, une page prête à l'emploi et la télécommande du téléphone (éteinte par défaut). Tout peut être passé ;
Paramètres › À propos › *Revoir l'accueil* le ramène sans rien effacer.
Une mise à jour ne recoche ni le lancement avec Windows ni le raccourci du Bureau que tu as retirés. Si la nouvelle version n'affiche pas le deck dans les 90 s,
l'ancienne est remise en place et relancée, et cette version n'est plus proposée (seule la suivante le sera).

## Widgets de données et badges

- **Discord sans raccourci** (Paramètres › Intégrations › Discord) : micro, sourdine, volumes et « quitter le salon » par le **RPC local** de Discord, même quand Discord est
  réduit ou derrière un jeu en administrateur ; voyants en direct. Une application Discord à toi suffit (5 minutes, une fois) : [Discord](docs/integrations/discord.md).
- **Mélangeur audio** (catalogue › Widgets) : un **curseur précis par canal** (Sonar : jeu, discussion, média, aux, micro ; Discord ; périphériques Windows), avec la valeur exacte,
  *couper*, *revenir au niveau de réinitialisation* (↺) et une pastille de disponibilité. Chaque ligne dit ce qu'elle règle (mélangeur Sonar, volume Windows, volume Discord).
- **Niveau audio** (catalogue › Widgets) : une **roue** qu'on tourne au doigt (niveau au centre, toucher le centre coupe), ou un **curseur** vertical (1 × 2 : l'**icône du canal coupe** au toucher, le pourcentage et
  le nom restent visibles, grisé quand Sonar est indisponible) ou horizontal, lié à un canal **Sonar** (Principal, Jeu, Discussion, Média, Aux, Micro) ou à un
  **périphérique audio Windows** choisi par son nom (micro Focusrite, casque Arctis…, sans changer le périphérique par défaut). Choix du canal et de la forme dans les propriétés (mode édition).
  Le gain analogique d'une carte son ne se pilote pas (il se règle dans Sonar). [Sonar et audio par périphérique](docs/integrations/sonar.md), [tests manuels](docs/tests-manuels-sonar.md), [ADR 0024](docs/adr/0024-sonar-audio-par-peripherique-et-controles-de-niveau.md).
- **Widgets** (catalogue › Widgets) : horloge et date, processeur, mémoire, **disque**, **réseau**, **ping / latence** vers des hôtes, **état de services** (page web ou port TCP),
  **météo** (Open-Meteo, sans compte), **prochain événement** (Google Agenda), **compteur** lu dans une réponse JSON (tickets…), **batterie**, **durée de fonctionnement**,
  **périphériques audio actifs**, **lecture en cours** (Spotify, navigateur…), **flux d'actualités** (RSS / Atom). Tailles 1 × 1, 2 × 1, 2 × 2, intervalle réglable ;
  ils ne relèvent rien quand leur page n'est pas affichée ni quand le deck est masqué. Ajouter un widget : [ADR 0019](docs/adr/0019-widgets-de-donnees.md).
- **Badges de notifications** : un badge rouge (« 99+ ») sur les boutons « site web » de Gmail, Google Chat, Discord, Teams, Slack ou d'un service décrit dans `notifications.json`.
  Paramètres › Intégrations › Notifications ; session partagée avec les pages web du deck, aucun mot de passe enregistré : [Notifications](docs/integrations/notifications.md).
  - **Modes par service** (`auto`, `title`, `selector`, `off`) et services personnalisés dans `notifications.json` ; **Google Chat** lit le nombre de non lus dans les libellés d'accessibilité de la page (« 3 messages non lus », « 2 unread ») ; un compteur à 0 ou absent n'affiche **aucun** badge. Le point d'activité (icône de l'onglet) n'existe que sur demande (`"favicon": true` dans la section `badges`).
  - **Onglets** : badge `InfoBadge` (Fluent, thèmes clair et sombre, « 99+ »). **Barre des tâches** : pastille du total de non lus de toutes les pages web de tous les profils.
  - **Par page web** (mode édition › Options de la page) : *Afficher le badge* et *Exclure du total*.
  - Ajouter un service dans le code ou diagnostiquer un badge absent : [Notifications](docs/integrations/notifications.md) et [tests manuels](docs/tests-manuels-badges.md).

## Documentation

| Document | Contenu |
|---|---|
| [Installation](docs/INSTALLATION.md), [Publier une version](docs/RELEASING.md) | Installateurs, signature de code, mises à jour GitHub, workflow de release |
| [Sécurité](SECURITY.md) | Audit, secrets, lancement de scripts, import, réseau, dépendances, reste à traiter |
| [Architecture](docs/ARCHITECTURE.md) | Couches, exécution d'un bouton, mise à jour de la grille, choix de WPF (diagrammes) |
| [Format de configuration](docs/configuration.md) | `config.json` en détail, cycle de vie, migrations, exemple |
| [Développement](docs/DEVELOPMENT.md) | Prérequis, commandes, tests, vérifications manuelles, jetons de design |
| [Contribuer](CONTRIBUTING.md) | Conventions de code, branches, commits, tests |
| [Décisions d'architecture](docs/adr/README.md) | Pourquoi WPF, le document unique, la plateforme abstraite… |
| [Journal des modifications](CHANGELOG.md) | Ce qui a changé, version par version |
| [Parité avec Stream Deck](docs/FEATURE_PARITY.md), [rétro-ingénierie](docs/REVERSE_ENGINEERING.md) | Fonctions couvertes et écarts |
| [Audit 3 et bilan v2.0](docs/AUDIT-3.md), [bilan](docs/phase-audit3-report.md) | Constats, décisions et résultat de la mission « prêt pour la production » |
| [Étude des intégrations](docs/integrations-research.md) | Étude d'octobre 2026 (archive de décision) : faisabilité et ordre de réalisation |
| [Intégrations](docs/integrations/) | OBS, Elgato, Hue, Windows, Teams, Twitch, Notion, Discord, Google, Notifications, Sonar (et audio par périphérique), raccourcis d'applications |
| [Tests manuels Sonar](docs/tests-manuels-sonar.md) | À dérouler sur le PC avec SteelSeries GG : découverte, diagnostic, canaux, roue au doigt |
| [Discord](docs/integrations/discord.md), [tests manuels Discord, web, menus](docs/tests-manuels-discord-web-menus.md) | RPC local, raccourcis et leurs limites ; validation en arrière-plan, pages web passives, mélangeur, nouveaux widgets |
| [Plugins](docs/plugins.md), [API locale](docs/local-api.md) | Ajouter une intégration sans modifier StreamDak ; piloter le deck depuis un script |

## Fonctionnalités

**Le deck (écran tactile)**

- Grille de boutons adaptative (nombre de cases selon la résolution) ou format fixe par profil, avec sous-pages automatiques ;
  touches aux proportions bornées, grille centrée ; les emplacements libres n'apparaissent qu'en mode édition.
- Touches en couleur pleine (la couleur exacte du bouton), grande icône en haut à gauche et titre en bas ; anneau et couleur vive quand la commande est active, surface discrète
  quand elle est éteinte ; variantes dossier, affichage (heure ou minuteur en grand), image plein cadre ; badge du nombre d'étapes.
- Retour d'exécution sur la touche : anneau si l'action dure, coche si elle réussit, alerte et message si elle échoue (étape en cause).
- Barre du haut : profil actif (toucher pour en changer), badges *Mode édition* et *Simulation*. Dock du bas : pages, sous-pages, menu.
- **Balayer** la grille vers la gauche ou la droite passe à la page suivante ou précédente, de n'importe où (pas seulement du bord) ; dans un dossier, **balayer vers le bas** revient au dossier parent (pas en mode édition ni sur une page web : utilise alors les onglets du dock).
- Icônes d'applications et de sites nettes, dans une zone qui laisse toujours sa place au titre ; *Remplir* garde l'image en plein cadre (128 px au moins).
- Profils, pages en onglets, dossiers et sous-dossiers ; pages masquées accessibles par une action `page`.
- Fenêtre qui ne prend pas le focus : les raccourcis arrivent à l'application active.
- *Toujours au premier plan* désactivé, le deck se comporte comme une fenêtre ordinaire : une autre peut le recouvrir, et il repasse devant quand tu le touches, cliques dessus, le choisis dans la barre des tâches ou demandes *Afficher le deck* (icône de notification). Le toucher ou le clic ne lui donne pas le focus.
- Plein écran sur l'écran secondaire ou mode fenêtre, sans masquer la barre des tâches (le deck occupe la zone de travail) ; le deck suit le branchement et le débranchement de l'écran, et se cale exactement même entre écrans de densités différentes.
- Profil associé à une application : il s'affiche seul quand le programme est au premier plan.
- **Édition intégrée**, sans aucune fenêtre séparée (menu ⚙ › *Modifier le deck*, *Modifier l'action* dans le menu d'une touche, ou `StreamDak.exe --edit`) : un seul **panneau à droite** (ADR 0056) montre
  les **actions**, ou les **réglages** de la touche choisie ; sa largeur se règle en glissant son bord, la grille garde le même nombre de cases. Toucher une touche la sélectionne, toucher une action
  la pose dans la case choisie ; *Annuler* / *Rétablir* sont dans le dock, *Terminer* quitte le mode. La fenêtre n'est activable que pendant
  l'édition (saisie au clavier) ou la saisie dans le menu d'une case ; ensuite elle ne prend de nouveau jamais le focus et le rend à l'application précédente.
- Thème **Material Design 3** : palettes tonales (sombre, AMOLED, clair) générées depuis une couleur source, surfaces à élévation tonale, sans ombre portée.
- **Création rapide**, sans ouvrir l'éditeur : **clic droit** ou **appui long** (environ 0,55 s, doigt immobile) sur une **case vide**
  ouvre un menu à côté d'elle : une **recherche** (« chrome » ou « vol »), les **actions récentes** ou les plus courantes, *Toutes les actions*
  (catégories, au toucher), *Dossier* et *Coller*. Chaque création est une seule modification annulable, avec un bouton
  *Annuler* dans le bandeau d'état. Une page ou un dossier vide propose *Ajouter un bouton* sur sa première case.
- **Glisser-déposer** d'un fichier, d'un raccourci `.lnk`, d'un exécutable, d'un dossier, d'un raccourci Internet ou d'une adresse
  web sur une case vide : le bouton *Lancer* ou *Ouvrir* est créé sans dialogue, avec le bon titre et l'icône de l'application.
  Plusieurs éléments remplissent les cases libres suivantes (douze au plus), en une seule annulation.
- Sur un **bouton**, le même geste ouvre son menu : **titre** et **couleur** à changer sur place, *Copier*, *Couper*, *Dupliquer* (dans la prochaine case libre), *Supprimer*,
  puis *Modifier l'action*, *Changer l'icône*, *Déplacer* et *Remplacer par une autre action*. L'appui long n'exécute pas l'action ; un glissement du
  doigt l'annule ; le toucher ne déplace jamais le curseur. Un bouton qui échoue propose *Modifier* dans le bandeau d'état.

**Le mode édition** (il n'y a plus de fenêtre d'édition : tout se passe autour de la grille du deck)

- **Panneau à droite**. Sans touche choisie : les actions (recherche instantanée qui tolère une faute de frappe et classe les résultats par pertinence, actions récentes en tête, favoris,
  une tuile par catégorie, intégrations non activées regroupées en bas ; une action d'intégration non connectée ou désactivée est signalée). Une touche choisie : ses réglages.
  Dans une petite fenêtre, il se pose sur la grille et *Revenir à la grille* le referme. Les boîtes de dialogue (nom d'une page) s'affichent elles aussi dans le deck : plus de fenêtre qui s'ouvre
  derrière lui ou sur un autre écran. Supprimer un bouton, un dossier, une page ou un profil ne demande pas de confirmation : le bandeau propose *Annuler*.
- Icônes : recherche en français (« micro », « dossier », « jeu ») ou en anglais, emoji par mots-clés, image importée recadrable au carré.
- Dock en édition : annuler / rétablir (100 niveaux), *Sélectionner*, menu « … » (options de la page, *Tout annuler* : sort en annulant tout ce qui a été fait depuis l'ouverture, après confirmation) et *Terminer* (garde les modifications).
  Clic droit ou appui long sur un onglet : renommer, dupliquer, masquer, déplacer, supprimer la page.
- **Glisser une touche** (souris ou doigt) pour la déplacer : elle s'atténue, la case visée s'allume et une étiquette qui suit le pointeur dit ce que ferait le dépôt (déplacer, échanger, ranger dans le dossier).
  La pastille du profil ouvre ses options : changer de profil, format de la grille (3×2, 5×3, 6×3, 5×4, 8×4 ou automatique),
  renommer, dupliquer, exporter / importer (`.streamdak`), associer à une application, nouveau profil depuis un modèle, supprimer.
- Réglages d'une touche : aperçu et titre en haut, puis trois onglets. **Action** : les étapes en cartes (ajout, ordre, suppression, validation en direct), une seule ouverte à la fois. **Apparence** : douze couleurs,
  icônes courantes ou toutes les icônes, emoji, image importée ; position du titre et couleurs exactes dans *Plus de réglages*. **Options** : titre affiché, bascule à deux états, raccourci global.
  L'aperçu suit chaque caractère ; la modification est gardée, en une seule étape annulable, quand tu quittes le champ. Échap abandonne la saisie en cours.
- ***Tester*** exécute la touche sans quitter l'édition, dans l'application qui avait le clavier ; un second appui arrête une longue macro.
- **Conditions** d'une étape : répète une étape, ou exécute-la seulement si une condition est remplie. Pour arrêter une longue macro, appuie de nouveau sur sa touche quand le
  carré « arrêt » apparaît (après une seconde environ).
- Paramètres (fenêtre séparée, menu ⚙ › *Paramètres*) : thème, animations, icônes, fond, plein écran, premier plan, grille, écran du
  deck, lancement avec Windows, sauvegardes (export, import, restauration), raccourcis, niveau du journal. La liste de gauche ouvre une section à la fois ;
  la recherche (Ctrl + F ; « journal », « écran », sans accent) montre toutes celles qui correspondent ; les confirmations s'affichent dans la fenêtre, plus dans une boîte séparée.
- **Bascule à deux états** (onglet *Options* › *Bascule à deux états*) : second titre, icône et couleur ; chaque appui bascule, ou l'état suit une valeur
  d'intégration (« discord.mute »). Exemple : micro actif / coupé.
- **Restaurer une sauvegarde** (Paramètres › Sauvegardes) : un aperçu montre d'abord ce qui change (profils, pages, boutons) et la première page de la sauvegarde.
- **Sélection multiple** (mode édition) : *Sélectionner* dans le dock, puis chaque toucher ajoute ou retire un bouton (ou Ctrl / Maj + clic).
  La barre du dock propose *Déplacer vers…* (autre page, dossier, dossier parent), *Couleur*, *Copier*, *Dupliquer* et *Supprimer* ;
  chaque action s'annule en une fois (« Annuler : Supprimer 3 boutons »).
- Au premier lancement avec plusieurs écrans, ou si l'écran enregistré n'est plus branché alors qu'un autre l'est, le deck demande sur quel écran
  s'afficher (menu dans le deck).

Toucher un bouton en mode édition ne l'exécute jamais ; seul *Tester* le fait.

**Fenêtre (Windows 11)** : survoler le bouton plein écran de la barre du haut affiche les dispositions d'accrochage ; la fenêtre s'accroche en la glissant vers un
bord ou le haut d'un écran (plein écran), ou avec Win + flèches, et se redimensionne à la souris. Au doigt : glisser la barre pour déplacer, double-toucher pour le
plein écran, comme avant. Le deck ne prend jamais le focus.

**Widgets** (catalogue › *Widgets*, ou clic droit › *Toutes les actions*) : des cases qui affichent une information au lieu de lancer une action,
sur plusieurs cases (de 1 × 1 à 5 × 3, réglable dans les propriétés ; les cases voisines doivent être vides).

- **Horloge** : l'heure en grand, la date, secondes et 12 heures en option.
- **Agenda** : les prochains événements de ton agenda Google (nombre et période réglables), mis à jour toutes les 5 minutes. Demande de connecter
  Google Workspace (Paramètres › Intégrations, voir `docs/integrations/google.md`) ; sans cela, la tuile dit quoi faire.
- **Google Chat, Google Agenda (page web) et Gmail** : trois pages prêtes à l'emploi (catalogue › *Widgets*), à connecter une fois à ton compte dans le cadre.
- **Processeur** et **Mémoire** : la charge du processeur (%) et la mémoire utilisée (Go sur le total) avec une jauge qui passe au rouge
  à partir de 85 %, rafraîchies chaque seconde. Ils activent d'eux-mêmes le connecteur *Système Windows* (aucun compte, aucun réglage).
- **Page web** : un site dans un cadre isolé (WebView2) : chat, tableau de bord, météo. Adresse `https://…` saisie dans les propriétés.
  La page ne peut rien faire sur StreamDak (pas de téléchargement ni de fenêtre). Un menu ou une boîte de dialogue
  masque temporairement la page ; la page n'est **pas rechargée** quand tu changes de page du deck (le cadre est gardé, 6 au plus) ; **zoom** avec − / + / « 100 % » dans la barre, au pincement
du doigt ou à Ctrl + molette, mémorisé. **Notifications, micro et caméra** sont autorisés aux pages `https` du même site que l'adresse saisie (rappels de
Google Agenda, Meet) ; tout autre droit est refusé, et Windows doit aussi autoriser micro et caméra aux applications de bureau.
Les boîtes d'une page (`alert`, `confirm`, `prompt`) et une demande d'identifiant (authentification HTTP) s'affichent dans le dialogue du deck,
jamais dans une fenêtre (trois boîtes par minute au plus ; l'identifiant n'est jamais enregistré). Un lien vers Teams, Zoom, Slack, Discord ou Spotify
depuis le site saisi (en https) est proposé après confirmation, une fois par session ; tout autre lien vers un programme est refusé.
**Interaction avec la souris et le doigt** (propriétés du widget, ou *Page* › *Interaction avec la page*) : *Toucher direct* (défaut : la page réagit **dès le premier toucher**, ADR 0037),
*Toucher pour activer* (la page s'affiche sans rien capter ; un premier toucher ou un clic l'active, avec un **liseré d'accent** ; elle redevient inactive par un toucher hors de la tuile,
au changement de page ou de dossier, ou après 30 s sans geste, ADR 0032 ; utile pour protéger la page d'un défilement accidentel) ou *Passive* (affichage seul ; bouton *Interagir* pour s'en servir).
Hors interaction, appui long et clic droit sur la page ouvrent le menu de la case ; en mode édition, menu ou dialogue ouvert, la page ne capte jamais rien.
Au doigt, la page se comporte comme dans Chrome (défilement, appui, pincement, appui long) : elle est rendue par composition et le deck lui transmet le
toucher, sans souris synthétique ni `SetCursorPos` (ADR 0036). Le balayage des pages ne part jamais d'une page web : change de page par les onglets du dock ; la bande de commandes du cadre reste toujours touchable.
La page ne prend jamais le clavier d'un simple clic, et un **verrouillage du pointeur** demandé par la page (jeux, visionneuses) est relâché aussitôt (ADR 0037).
La saisie au clavier démarre toute seule quand un champ de texte de la page reçoit le focus **juste après un toucher ou un clic dans la page** (un champ `autofocus` ne prend pas le clavier)
et rend le focus en le quittant ; le bouton *Saisie au clavier* de la tuile la force. Le bouton *Retour* de la barre du cadre revient à
  la page précédente (ou à la page de départ) ; un lien « nouvel onglet » vers un autre site (un document reçu dans Chat) s'ouvre dans le navigateur
  par défaut. Le bouton *Ouvrir dans le navigateur* de la barre du cadre ouvre l'adresse dans le navigateur par défaut ; si Google refuse la connexion dans un cadre intégré, la tuile le dit.

**Page web en plein cadre** : une page entière peut afficher un site à la place de la grille de boutons. En mode édition, bouton *Page* du dock ›
*Afficher une page web…* (« calendar.google.com » est complété en `https://…`), puis *Adresse de la page web…* pour la changer ou *Afficher une
grille de boutons* pour revenir (les boutons de la page sont conservés). Les règles du cadre sont celles du widget Page web.

**Intégrations** (Paramètres › Intégrations, chacune activée à la demande)

- Connecteurs livrés : **OBS Studio**, **lampes Elgato**, **Philips Hue**, **Système Windows** (processeur, mémoire, média en cours,
  donc Spotify sans compte), **Microsoft Teams**, **Twitch**, **Notion**, **SteelSeries Sonar** (volume et coupure des canaux du mélangeur ; API vérifiée en mode classic, [Sonar](docs/integrations/sonar.md)). 35 boutons de
  raccourcis prêts à l'emploi pour Zoom, Teams, Discord, Premiere, Photoshop, DaVinci, Blender, Outlook, Word, Excel et Star Citizen. **Discord** par son RPC local
  ([Discord](docs/integrations/discord.md)). Outils d'administration (Services, Observateur d'événements, Gestion des disques, Connexions réseau, panneau Son…),
  terminal dans un dossier, SSH, projet dans VS Code, **chronomètre**.
- Les commandes sont des actions du catalogue (une catégorie par intégration). L'état s'affiche sur les touches : voyant plein / vide
  (micro coupé, direct en cours…) et valeurs dans les titres, par exemple `Scène : {obs.scene}`, `CPU {sys.cpu} %`.
- Une intégration en panne ne gêne jamais le deck : reconnexion automatique (2, 4, 8… 60 s), état lisible dans les paramètres.
- Mots de passe et jetons chiffrés pour ton compte Windows (`secrets.dat`), jamais dans `config.json` ni dans le journal.
- Modèles de profils (réunions, streaming OBS, montage, simulation de vol, poste de travail), API locale par canal nommé, plugins
  posés dans `plugins\`, instance unique et icône de la zone de notification.

### Télécommande sur téléphone

Paramètres › Téléphone : active la télécommande, accepte la demande du pare-feu de Windows pour les réseaux privés, puis *Associer un téléphone* et scanne le QR code.
Si le téléphone n'atteint pas le PC, la même page indique si le pare-feu bloque et quoi faire.
Le téléphone (iPhone ou Android, sur le même réseau) affiche la page du deck, en direct, dans son navigateur ; la page peut être ajoutée à l'écran d'accueil.

- Il peut appuyer sur les boutons affichés et changer de page, de profil ou de dossier. Il ne peut ni modifier le deck, ni lancer autre chose. Les widgets sont en lecture seule.
- Au premier accès, le navigateur avertit que le certificat est inconnu : c'est celui de ton PC. Pour ne plus le voir, touche *Supprimer l'avertissement du navigateur* sur la page du téléphone et installe le certificat (une seule fois).
- Si l'adresse du PC change, associe de nouveau le téléphone ; réserver l'adresse du PC dans la box l'évite.
- À éviter sur un Wi-Fi public. Détails : [ADR 0045](docs/adr/0045-telecommande-sur-le-reseau-local.md).

### Raccourcis de l'éditeur

| Raccourci | Effet |
|---|---|
| `Ctrl+Z`, `Ctrl+Y` / `Ctrl+Maj+Z` | Annuler, rétablir |
| `Ctrl+C`, `Ctrl+X`, `Ctrl+V`, `Ctrl+D` | Copier, couper, coller, dupliquer la case sélectionnée |
| `Suppr` | Supprimer le bouton |
| `F2` | Modifier le titre |
| `Entrée` | Ouvrir le dossier / configurer le bouton |
| `Retour arrière` | Remonter d'un dossier |
| Flèches | Sélectionner la case voisine (le clavier sur la grille) |
| `Alt+flèches` | Déplacer le bouton (échange avec la voisine) |
| `Ctrl+F` | Chercher dans le catalogue |
| `Maj+F10`, touche Menu | Menu contextuel |
| `Ctrl` / `Maj` + clic | Ajouter un bouton à la sélection multiple ou l'en retirer |
| `Échap` | Fermer un menu, annuler un glisser-déposer, quitter la sélection multiple ; sinon terminer l'édition (modifications gardées) |

Ces raccourcis ne s'appliquent jamais pendant la saisie dans un champ de texte.

## Prérequis

- Windows 10 ou 11 (Windows 11 recommandé : effet Mica dans les paramètres ; le deck a son propre fond, opaque)
- Runtime Desktop .NET 10 pour exécuter
- Pour les curseurs et actions **Sonar** : [SteelSeries GG](https://steelseries.com/gg) installé et lancé, avec le module **Sonar** activé (mode classic ; le mode streamer
  est pris en charge pour la lecture, son écriture n'est pas vérifiée). StreamDak lit `%ProgramData%\SteelSeries\SteelSeries Engine 3\coreProps.json`, n'envoie rien en dehors de ce PC,
  et grise les curseurs tant que GG ou Sonar est absent (il se reconnecte seul). Paramètres › Intégrations › SteelSeries Sonar, puis [Sonar](docs/integrations/sonar.md).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) pour compiler, runtime Desktop pour exécuter

## Compiler, lancer, tester

Prérequis : Windows 10 ou 11, le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) (version épinglée par `global.json`) et Git. Rien d'autre pour compiler ;
le runtime WebView2 (inclus dans Windows 11) est nécessaire pour les pages web et les badges.

```powershell
git clone git@github.com:Dakire/StreamDeck.git
cd StreamDeck
dotnet build -c Release              # compilation : aucun avertissement toléré (analyseurs, sécurité, style, documentation XML)
dotnet run -c Release                # lance le deck
dotnet run -c Release -- --simulate  # essai sans risque : les actions sont affichées, rien n'est envoyé au système
dotnet run -c Release -- --edit      # démarre en mode édition
dotnet test tests/StreamDak.Tests    # tests automatisés (≈ 1 000, 10 minutes ; l'interface est rendue hors écran, aucune fenêtre ne s'affiche)
```

Pour essayer sans toucher à ta configuration : `$env:STREAMDAK_DATA_DIR = "$env:TEMP\streamdak-essai"`.
Fermer l'application avant de recompiler (ses fichiers sont verrouillés tant qu'elle tourne). Une seule série de tests à la fois, par exemple
`dotnet test tests/StreamDak.Tests --filter "FullyQualifiedName~Notification"`. `STREAMDAK_SHOTS=<dossier>` garde les captures PNG rendues par les tests d'interface.

## Générer les installateurs

Prérequis supplémentaire : [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). Tout passe par `build.ps1`, à la racine :

```powershell
./build.ps1                                       # tests, puis les deux installateurs + checksums.txt dans artifacts/installer
./build.ps1 -SkipTests                            # sans relancer les tests
./build.ps1 -Flavor self-contained                # une seule variante (self-contained ou framework-dependent)
./build.ps1 -Version 2.0.1                        # version imposée (sinon <Version> de Directory.Build.props)
./build.ps1 -Sign                                 # avec signature de code (certificat par variables d'environnement, voir installer/sign.ps1)
./build.ps1 -Iscc "D:\Outils\Inno Setup 6\ISCC.exe" # si Inno Setup n'est pas à un emplacement habituel
./build.ps1 -NoWebView2Redist                     # hors ligne : n'embarque pas le programme d'installation WebView2
```

Résultat dans `artifacts/installer` (ignoré par git) :

| Fichier | Contenu |
|---|---|
| `StreamDak-<version>-self-contained-Setup.exe` | runtime .NET embarqué (≈ 56 Mo) : variante par défaut |
| `StreamDak-<version>-framework-dependent-Setup.exe` | léger (≈ 10 Mo), demande le runtime « .NET Desktop 10 » |
| `checksums.txt` | sommes SHA-256 de ces fichiers (exigées par la mise à jour automatique) |

Publication seule, sans installateur : `dotnet publish StreamDak.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish`.
Publier une version sur GitHub (tag `vX.Y.Z`, le workflow construit et publie) : [Publier une version](docs/RELEASING.md). Détails des installateurs : [Installation](docs/INSTALLATION.md).

## Configuration

Dossier : `%APPDATA%\StreamDak` (ou le dossier de la variable d'environnement `STREAMDAK_DATA_DIR`).

| Élément | Rôle |
|---|---|
| `config.json` | Configuration, créée au premier lancement. Surveillée : toute modification enregistrée est appliquée sans redémarrer. |
| `Icons\` | Images des boutons (PNG, nommées d'après leur contenu). |
| `Backups\` | Sauvegardes automatiques (15 conservées). |
| `state.json` | État des bascules à deux états (hors `config.json` et hors historique d'annulation). |
| `config.v1.backup.json` | Copie intacte de l'ancien fichier, faite une seule fois lors du passage aux profils. |
| `streamdak.log` | Journal : démarrage (avec le temps de chaque étape et le délai jusqu'au premier affichage du deck), erreurs, actions en échec, changements d'écran. 1 Mo par fichier, 3 fichiers conservés (`streamdak.log`, `streamdak_001.log`…). |
| `crashes\` | Rapports de plantage (5 au plus), sans secret, jamais envoyés : le démarrage suivant les signale une fois. |

L'éditeur enregistre à chaque modification validée (écriture atomique : un arrêt en cours d'écriture ne corrompt pas le fichier). Si `config.json` ne peut pas
être écrit (lecture seule, disque plein), les modifications restent en mémoire, un seul message le signale et l'écriture est retentée de plus en plus
rarement (30 s au plus) jusqu'à ce qu'elle réussisse. Un dossier `Icons\` supprimé est recréé au besoin ; les boutons sans leur image prennent l'icône de leur action.
Un fichier `config.json` invalide n'est jamais écrasé sans copie : il est conservé sous `config.invalide-<date>.json`.
S'il est seulement tenu par un autre programme au démarrage, StreamDak l'attend quelques secondes ; s'il reste illisible, il est copié avant tout enregistrement.
Un `config.json` renommé ou supprimé pendant que StreamDak tourne est réécrit avec la configuration en cours.

Le format complet (modèle, cycle de vie, migrations, exemple) est décrit dans [docs/configuration.md](docs/configuration.md).
Les tableaux ci-dessous en donnent l'essentiel.

### Clés de `config.json`

| Clé | Rôle | Défaut |
|---|---|---|
| `Version` | Version du format (`2`) | `2` |
| `Monitor` | Index de l'écran, `-1` = premier écran secondaire | `-1` |
| `MonitorDevice` | Identifiant Windows de l'écran choisi (`\\.\DISPLAY2`), prioritaire sur `Monitor` dont l'index change au rebranchement ; facultatif | absent |
| `Language` | Langue de l'interface : `fr`, `en`, `de`, `es` ou `it` ; absente = langue de Windows (anglais si elle n'est pas proposée). S'applique au prochain démarrage ; facultatif | absent |
| `LogLevel` | Niveau du journal : `debug` (détaillé) ou `warning` (court) ; absent = normal. La variable `STREAMDAK_LOG_LEVEL` reste prioritaire ; facultatif | absent |
| `Fullscreen` | Plein écran sur l'écran cible | `true` |
| `AlwaysOnTop` | Reste au-dessus des autres fenêtres | `false` |
| `Columns` / `Rows` | Taille de la grille pour les profils en format automatique, `0` = selon l'écran | `0` |
| `Spacing` | Espacement entre boutons (DIP) | `14` |
| `Background` | Couleur de fond ; la valeur par défaut affiche le fond nuancé du thème | `#0E1015` |
| `Theme` | `system` (suit Windows), `dark` ou `light` | `dark` à la création, sinon inchangé |
| `IconStyle` | `fluent` : emojis connus affichés en icônes Fluent ; `emoji` : tels quels | `fluent` |
| `StartWithWindows` | Reflet du lancement à l'ouverture de session (le registre fait foi) | |
| `ReduceMotion` | Supprime les animations | `false` |
| `EconomyMode` | Mode économie : animations coupées, relevés ralentis, pages web en mémoire basse ; facultatif | absent |
| `BackupLimit` | Nombre de sauvegardes automatiques conservées (1 à 100) ; facultatif | absent (15) |
| `ThemeOverrides` | Couleurs personnalisées `{ "accent": "#RRGGBB", "background", "surface", "text", "success", "danger" }` ; facultatif | absent |
| `WebIdleExitSeconds` | Délai (5 à 300 s) avant qu'une page web activée redevienne passive ; facultatif | absent (30) |
| `LiftDragDisabled` | `true` coupe le déplacement de boutons par appui long hors édition ; facultatif | absent (activé) |
| `LiftDelayMs` | Durée de l'appui long qui soulève un bouton (300 à 1500 ms) ; facultatif | absent (500) |
| `SwipePagesDisabled` | `true` coupe le changement de page par balayage horizontal de la grille ; facultatif | absent (activé) |
| `CatalogWidth` | Largeur du panneau du mode édition (DIP), choisie en glissant sa poignée ; facultatif | absent |
| `InspectorHeight`, `CatalogCollapsed`, `InspectorCollapsed` | Réglages d'avant la 2.4.0 : relus et conservés, sans effet | absents |
| `SettingsWidth`, `SettingsHeight` | Taille de la fenêtre des paramètres à la dernière fermeture ; facultatifs | absents |
| `RemoteEnabled` | `true` allume la télécommande du téléphone sur le réseau local ; facultatif, jamais repris d'un import | absent (éteinte) |
| `RemotePort` | Port de la télécommande (1024 à 65535) ; facultatif | absent (47800) |
| `ActiveProfile` | Profil affiché sur le deck | premier profil |
| `Favorites`, `Recents` | Identifiants d'actions du catalogue | `[]` |
| `Profiles` | Liste de profils : `Name`, `Columns`, `Rows`, `AppMatch`, `Pages` | |
| `Integrations` | Par identifiant d'intégration : `Enabled` et `Values` (adresse, port…). Les secrets n'y sont jamais : `secrets.dat` | absent |

Un profil contient des `Pages` ; une page, des `Buttons` dans l'ordre de la grille. Un bouton :

| Clé | Rôle |
|---|---|
| `Label`, `Icon`, `Color`, `Actions` | Titre, icône (nom Fluent, emoji ou texte), couleur, étapes |
| `HideTitle`, `TitlePosition` | Masquer le titre ; `top` / `middle` / `bottom` (absent : sous l'icône) |
| `TextColor` | Couleur du texte et de l'icône |
| `ImagePath`, `ImageFit` | Image (nom dans `Icons\`) ; `contain` : en icône au-dessus du titre (défaut d'une image importée, d'une icône d'application ou de site), `cover` ou absent : plein cadre si l'image fait au moins 128 px |
| `IsFolder`, `Children` | Dossier et son contenu |
| `Blank` | Case vide qui garde la position de ses voisines |
| `GlobalHotkey` | Raccourci clavier global qui déclenche le bouton depuis n'importe quelle application (`ctrl+alt+f1`, `f13`) ; un modificateur obligatoire sauf F13 à F24 ; facultatif |
| `States` | Bascule à deux états ; facultatif. `Id` (créé s'il manque), `Alternate` (état B : `Label`, `Icon`, `Color`, `TextColor`, `Actions`, chacun facultatif : absent = celui du bouton), `Source` (valeur d'intégration suivie, `discord.mute`) et `OnValue` (valeur de l'état B, `true` par défaut). Sans `Source`, chaque appui réussi bascule ; l'état est gardé dans `state.json`, jamais dans `config.json` |

**Ancien format** : un `config.json` sans `Version`, avec `Pages` à la racine, se charge tel quel. Il est converti en un profil
« Principal » et réécrit au nouveau format, après copie dans `config.v1.backup.json`. Aucune clé n'est supprimée ni renommée,
sauf `Pages` qui descend dans `Profiles[].Pages`. Les nouvelles clés sont facultatives.

### Types d'actions

| `Type` | `Value` | `Args` |
|---|---|---|
| `hotkey` | Combinaison, ex. `ctrl+shift+esc` | |
| `text` | Texte à saisir | |
| `media` | `playpause`, `prev`, `next`, `stop`, `mute`, `voldown`, `volup` | |
| `launch` | Programme à lancer | Arguments |
| `script` | Fichier `.ps1`, `.bat`, `.cmd` ou commande PowerShell | Arguments |
| `url` | Adresse à ouvrir (`javascript:`, `vbscript:`, `data:` et `file:` sont refusés) | |
| `page` | Nom de page, `home` ou `back` | |
| `profile` | Nom du profil à afficher | |
| `delay` | Durée en millisecondes | |
| `focus` | Titre ou processus de la fenêtre | Programme à lancer si absente ; sa fenêtre est attendue environ 7 s, puis la séquence s'arrête |
| `http` | Adresse `http://` ou `https://` (requête GET) | Corps facultatif : requête POST, en JSON s'il commence par `{` ou `[`. Clés facultatives de l'étape : `Method` (GET, POST, PUT, PATCH, DELETE) et `Headers` (un `Nom: valeur` par ligne) |
| `audio` | `mic-toggle`, `mic-mute`, `mic-unmute`, `out-toggle`, `volume` | Niveau 0 à 100 pour `volume` |
| `audiodevice` | `toggle`, `mute`, `unmute`, `volume`, `list` | Périphérique audio par son nom : `capture:Focusrite`, `render:Arctis=50`, `Focusrite=+5` (le défaut de Windows n'est jamais changé) |
| `sonar` | `volume`, `mute`, `unmute`, `togglemute`, `diagnose` | Canal Sonar : `game=60`, `chatRender=+5`, `micro` (SteelSeries GG requis) |
| `timer` | Durée en secondes ; toucher à nouveau arrête le minuteur | |

Chaque étape a un délai maximal (5 s pour le clavier, 10 s pour `http` et `focus`, 15 s pour lancer un programme ;
aucun pour `delay` et `timer`). La première étape en échec arrête la séquence, et la touche affiche une alerte.

**Titres dynamiques** : `{time}` (heure), `{date}` (date), `{time:HH:mm:ss}`, `{date:dddd d MMMM}` (formats .NET, dans la langue de l'interface) et
`{timer}` (temps restant du minuteur du bouton). Le titre enregistré ne change pas ; seul l'affichage est calculé.
Un bouton sans action dont le titre contient `{time}` ou `{date}` sert d'horloge.

## Import et export

- **Profil** : éditeur › menu du profil › *Exporter…* / *Importer…*.
- **Configuration complète** : Paramètres › Sauvegardes.

Le format `.streamdak` est une archive zip (`profile.json` ou `config.json`, `icons/*.png`). L'import vérifie la taille,
le nombre d'éléments, les types d'actions et les noms d'images, ne lit jamais de chemin libre dans l'archive, demande
confirmation (en signalant les actions qui lancent des programmes ou des scripts), fait une sauvegarde puis peut être annulé.

## Structure du dépôt

| Dossier / fichier | Contenu |
|---|---|
| `Core/` (projet `StreamDak.Core`, `net10.0`) | Logique sans WPF ni Windows : `Models`, `DeckDocument` (opérations, historique), `ConfigStore`, `ConfigNormalizer` (migration), `ActionTypes` (clés du format), `ActionCatalog`, `QuickCreate` (modèles, suggestions), `DroppedItem` (éléments déposés), `ActionValidator`, `HotkeySyntax`, `Displays`, `LabelTemplate`, `Countdowns`, `Log` (façade) |
| `Core/Actions/` | Moteur d'actions (`ActionEngine`, `ActionRegistry`), un gestionnaire par type dans `Handlers/`, interfaces de plateforme, plateforme simulée |
| `Platform/Windows/` (projet `StreamDak.Platform.Windows`) | Implémentation Windows des interfaces de plateforme : `SendInput`, fenêtres Win32, Core Audio, registre. Seul `WindowsPlatform` est public |
| `Core/Integrations/`, `Core/Api/`, `Core/Plugins/` | Cadre d'intégrations (`IIntegration`, `IntegrationManager`, bases HTTP et REST), API locale, chargeur de plugins |
| `Integrations/<Nom>/` | Un projet par connecteur : Obs, ElgatoLight, Hue, WindowsSystem, Teams, Twitch, Notion, Sonar, Discord, Google, Notifications |
| `samples/HelloPlugin` | Exemple de plugin |
| `Services/` | `AppHost` (racine de composition, journal Serilog), `ConfigPersistence` (sauvegarde auto, rechargement à chaud), `AppearanceService`, `AppWindows`, `DisplayService`, `IconStore`, `DropPayload` (lecture d'un glisser-déposer), `ProfilePackage`, `TransferService`, `Notifier`, `Motion` |
| `ViewModels/` | `MainViewModel` (deck ; menu des cases, glisser-déposer et mode édition en classes partielles), `EditorViewModel`, `PropertiesViewModel`, `CatalogViewModel`, `DeckDialogViewModel`, `SettingsViewModel`, `MenuSpec`, `CatalogMenu` |
| `Controls/` | `TileFace` (rendu d'un bouton), `ContextMenuFactory`, `PropertiesPanel` et `CatalogPanel` (panneaux d'édition du deck) |
| `MainWindow.xaml(.cs)` | Deck ; code-behind limité à Win32 et au placement multi-écran |
| `SettingsWindow.xaml(.cs)` | Paramètres (dialogues, focus, clavier) |
| `Theme.cs`, `Core/MaterialColor.cs`, `IconCatalog.cs`, `App.xaml` | Palettes Material Design 3 générées depuis une couleur source (contrastes vérifiés), icônes, styles |
| `docs/` | Architecture, configuration, développement, décisions (`adr/`), parité fonctionnelle, intégrations, bilans |
| `tests/StreamDak.Tests` | Tests xUnit : logique, migration, import, contrastes, navigation du deck, robustesse, composition (conteneur), architecture (frontières entre projets), rendu hors écran des fenêtres, mesures de performance (facultatives) |
| `Directory.Build.props`, `.editorconfig` | Analyseurs, style vérifié à la compilation, avertissements bloquants, documentation XML obligatoire |

**Thèmes** (Paramètres › Apparence) : Suivre Windows, Sombre, Clair, AMOLED et **TIXIA** (orange, fonds bruns chauds), avec aperçu ; six couleurs modifiables (accent, fond, surface, texte, succès, erreur), **Réinitialiser** par couleur ou pour toutes,
aperçu en direct et avertissement si le contraste est insuffisant (clé `ThemeOverrides`, ADR 0034).

**Toucher** (Paramètres › Toucher) : délai de fin d'activation des pages web réglées sur *Toucher pour activer* (`WebIdleExitSeconds`, 30 s par défaut) ; **balayer pour changer de page** (activé par défaut,
`SwipePagesDisabled` pour le couper, ADR 0036) ; **déplacement de boutons par appui long** hors édition (activé par défaut, `LiftDragDisabled` pour le couper, durée `LiftDelayMs`) :
la touche se soulève, puis se dépose sur une case, un dossier, un onglet de page ou la corbeille ; tenue près d'un bord de la fenêtre, elle change de page ; Échap annule (ADR 0033 et 0035).
La barre du haut est la poignée de déplacement de la fenêtre ; en mode édition, le panneau se redimensionne depuis n'importe quel point de son arête.

## Accessibilité

Contraste des textes et des anneaux de focus vérifié par tests (WCAG 2.2 AA) en thèmes clair, sombre et AMOLED ; un test exige un nom accessible pour chaque contrôle interactif du deck, de l'éditeur, des paramètres et du panneau rapide ; focus clavier visible ;
état jamais porté par la couleur seule (icône + texte pour les erreurs, coche sur les couleurs, bordure + anneau pour la sélection) ;
noms accessibles et annonces polies (`LiveSetting`) pour les notifications et erreurs ; cibles de 48 px minimum ;
animations coupées par le réglage StreamDak ou celui de Windows.

## Limites connues

- Pas de périphérique matériel : StreamDak n'est pas un pilote de Stream Deck Elgato. Le « périphérique » est l'écran du deck.
- Plugins : seulement du code local posé par l'utilisateur dans `plugins\` (jamais téléchargé), exécuté avec ses droits (voir `docs/plugins.md`), et seulement après ton accord dans Paramètres › Plugins.
- Langues : français, anglais, allemand, espagnol et italien (Paramètres › Apparence › Langue). Le journal et les rapports de plantage restent en français.
- Les profils par application se basent sur le nom du programme au premier plan, signalé par un événement Windows (un relevé de contrôle toutes les 5 s).
- Le glisser-déposer tactile dépend de la prise en charge de Windows ; le presse-papiers interne et `Alt+flèches` / le menu *Déplacer* offrent des alternatives.
- La touche Menu (ou Maj+F10) n'ouvre pas le menu d'une case : le deck ne prend jamais le focus clavier. Clic droit ou appui long.
- Discord : le RPC n'est accordé qu'à une application dont tu es propriétaire (ou testeur) ; rejoindre un salon précis, la caméra et le partage d'écran ne sont pas pilotés.
- Audio : le périphérique par défaut de Windows ne se change pas depuis StreamDak (pas d'API publique) : le bouton *Son : périphériques* ouvre le panneau de Windows. Le volume par
  application et le gain matériel d'une carte son ne sont pas pilotés.
- La recherche d'une action demande un clavier ou le clavier tactile de Windows ; les actions récentes et *Toutes les actions* se font sans clavier.
- Les images importées ne sont jamais supprimées automatiquement (les sauvegardes peuvent encore les référencer).

## FAQ

**Un raccourci n'arrive pas dans l'application.**
- Vérifie d'abord que l'application au premier plan n'est pas lancée en administrateur. Windows refuse la saisie simulée vers une
  application élevée depuis une application qui ne l'est pas ; la touche passe en erreur avec ce message, et le journal le signale.
- Discord : utilise l'intégration Discord (aucune touche simulée) ; un raccourci Ctrl+Maj+M n'est qu'un raccourci *local* de Discord.
- Sinon, place une étape « Fenêtre au premier plan » avant le raccourci, suivie d'une pause d'environ 150 ms.

**Le toucher agit sur le mauvais écran.**
Le câble HDMI ne transporte que l'image. Associe le toucher au bon écran dans Paramètres Windows › Affichage ›
« Étalonner l'écran pour la saisie tactile ».

**StreamDak dit que ma configuration est invalide.**
Le fichier fautif est conservé sous `config.invalide-<date>.json` et StreamDak reprend la dernière sauvegarde valide (à défaut, une configuration par défaut).
Corrige le JSON, ou restaure une sauvegarde depuis Paramètres › Sauvegardes.

**Comment repartir de zéro ?**
Quitte StreamDak et renomme `%APPDATA%\StreamDak\config.json`. Une configuration par défaut est créée au lancement
suivant.

**Où trouver le journal ?**
Dans `%APPDATA%\StreamDak\streamdak.log`. Le bouton Paramètres › Sauvegardes › « Ouvrir le dossier de configuration » y mène directement.
Variables de diagnostic : `STREAMDAK_LOG_LEVEL=warning` ou `debug` (prioritaire sur Paramètres › Diagnostic › *Niveau du journal* ; `info` par défaut), `STREAMDAK_TOUCHLOG=1` (détail du toucher : position du doigt et du curseur à chaque appui, souris fabriquée par Windows depuis le doigt). Les étapes lentes
sont consignées d'elles-mêmes : fermeture des paramètres (durée par étape), menu de case de plus de 50 ms, touches refusées par Windows.

**Comment essayer sans risque ?**
Lance `StreamDak.exe --simulate` : les actions s'affichent au lieu d'être exécutées. Ajoute `STREAMDAK_DATA_DIR` pour
utiliser un dossier de configuration jetable.

## Sécurité

Les actions `script` et `launch` exécutent du code avec tes droits. N'importe que des fichiers de confiance : l'import liste ces actions et demande confirmation.
Les arguments d'un script ne sont jamais assemblés en ligne de commande, les secrets, requêtes web comprises, sont chiffrés (DPAPI) et masqués dans le journal, aucune télémétrie.
L'audit complet, ses résultats et ce qui reste à traiter sont dans [SECURITY.md](SECURITY.md).

## Licence

Logiciel propriétaire, **tous droits réservés** : tu peux installer et utiliser StreamDak gratuitement, mais pas copier, modifier ni redistribuer son code ou
l'application sans accord écrit. Texte complet : [LICENSE.txt](LICENSE.txt). Composants tiers et leurs licences : [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
