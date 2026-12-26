# Matrice de parité fonctionnelle

État au 26 décembre 2026 (2.2.0). **Fait** = implémenté et couvert par un test automatisé (sauf mention).
Les tests cités sont dans `tests/StreamDak.Tests`.

## P0 — Version opérationnelle

| Fonction | Référence Stream Deck | StreamDak | Écart / suite | Validation |
|---|---|---|---|---|
| Grille configurable | Fixée par l'appareil | **Fait** : par profil (3×2 … 8×4), réglage global ou automatique selon l'écran ; touches aux proportions bornées, grille centrée | — | `MainDeckWindowRendersProfileTilesAndImages` (1080p, 16:9, portrait) |
| Interface tactile | Matérielle | **Fait** : fenêtre sans focus (`WS_EX_NOACTIVATE`), cibles ≥ 48 px, appui instantané | Vérifier à la main avec un vrai écran tactile et le Bloc-notes | Manuel |
| Modes configuration / contrôle | Logiciel à part | **Fait** : mode édition intégré au deck (catalogue à droite, inspecteur en bas, ADR 0016 et 0026) | — | `UiTests` (mode édition) |
| Profils | Oui | **Fait** : créer, renommer, dupliquer, supprimer, actif | Réordonner : **fait** (menu du profil, `MoveProfile`, annulable) | `DeckDocumentTests` |
| Personnalisation | Titre, image, couleur | **Fait** : titre et position, icône Fluent / emoji / texte, image, couleurs | — | `UiTests`, `PackageAndThemeTests` |
| Actions de base | Raccourci, texte, ouvrir, site, multimédia | **Fait** : `hotkey`, `text`, `launch`, `url`, `script`, `media`, `focus` | — | `ActionEngineTests` |
| Plein écran sur l'écran secondaire | Sans objet | **Fait** : zone de travail de l'écran choisi, mémorisé par identifiant (`MonitorDevice`), retour sur l'écran principal au débranchement, retour automatique au rebranchement | Test réel multi-écran à faire à la main | `DisplayTests` |
| Persistance fiable | Oui | **Fait** : écriture atomique, sauvegardes (15), fichier invalide conservé, rechargement à chaud | — | `ConfigStoreTests` |

## P1 — Utilisation avancée

| Fonction | StreamDak | Écart / suite | Validation |
|---|---|---|---|
| Dossiers et pages | **Fait** : dossiers imbriqués (8 niveaux), pages masquées, sous-pages automatiques | — | `DeckDocumentTests` |
| Macros / séquences | **Fait** : étapes ordonnées, pause, arrêt à la première erreur (étape signalée), délai maximal par étape, annulation, répétitions et conditions par étape, arrêt d'un nouvel appui (ADR 0049) | Étapes du second état d'une bascule : éditables seulement dans `config.json` | `ActionEngineTests` |
| Retour d'exécution | **Fait** : anneau « en cours » après 250 ms, coche, alerte + message | — | `DeckTilesShowRunState…` |
| Contrôle audio | **Fait** : touches média, micro (couper / rétablir / bascule), volume précis (Core Audio), choix du périphérique (`AudioDeviceAction`) | — | `ActionEngineTests` (simulé) ; manuel sur Windows |
| Contrôle multimédia | **Fait** (touches média) | — | `ActionEngineTests` |
| Requêtes HTTP / webhooks | **Fait** : GET, POST, PUT, PATCH, DELETE (JSON / texte), en-têtes personnalisés, 10 s maximum, erreur HTTP signalée | — | `ActionEngineTests` (serveur factice) |
| Infos dynamiques | **Fait** : `{time}`, `{date}`, formats .NET, minuteur avec progression, valeurs d'intégration ; widgets processeur, mémoire, disque, réseau, ping, état de services | — | `LabelTemplateTests` |
| Profil automatique par application | **Fait** (nom du programme au premier plan, par événement `SetWinEventHook`) | — | Manuel |
| Raccourcis globaux (déclencher une touche depuis le clavier) | **Fait** : `GlobalHotkey` par bouton, `IHotkeyService` / `RegisterHotKey`, doublons et conflits signalés | Test réel à faire à la main (voir le bilan) | `AuditFixesTests` (plan, doublures) |
| Démarrage automatique | **Fait** (clé Run de l'utilisateur) | — | Manuel |
| Import / export | **Fait** : `.streamdak` (profil ou configuration complète), contrôles de sécurité, secrets des requêtes web masqués ; sauvegardes avec aperçu avant restauration | Import de profils Elgato : non (format non documenté) | `PackageTests` |

## P2 — Extensibilité

| Fonction | StreamDak | Approche envisagée |
|---|---|---|
| Plugins | **Fait** (locaux) : assemblies du dossier `Plugins`, liste d'autorisation et empreinte et accord dans les paramètres (ADR 0011, 0030, 0051) | Manifeste JSON d'actions `script` paramétrées : à faire |
| États multiples (bascule) | **Fait** : deux états, appui ou valeur d'intégration suivie (clé `States`, ADR 0042) | Plus de deux états : non |
| Sélection multiple (édition) | **Fait** : *Sélectionner* ou Ctrl / Maj + clic, actions groupées en une annulation (ADR 0040) | Glisser de groupe : non (décision) |
| Télécommande sur téléphone | **Fait** : page chiffrée sur le réseau local, appairage par QR code, éteinte par défaut (ADR 0045) | — |
| Linux | Préparé (voir `ARCHITECTURE.md`) | Front Avalonia sur `Core/`, adaptateurs X11 / Wayland. |
| Mode simulation | **Fait** : `--simulate` | — |

## Défauts corrigés pendant l'audit

| Constat | Cause | Correction |
|---|---|---|
| Bouton « Avec image » à bandes horizontales | L'image **générée par le test** contenait des bandes (vert = `i % 255` sur le tableau d'octets) ; le rendu était correct | Vraie illustration de test |
| Couleurs des photos avec profil ICC faussées | `BitmapCreateOptions.IgnoreColorProfile` au chargement | Option retirée |
| Images réduites crénelées | Filtrage par défaut de l'`ImageBrush` | `BitmapScalingMode.HighQuality` |
| Écran du deck perdu au rebranchement | Mémorisé par index, que Windows renumérote | `MonitorDevice` + repli sur l'index |
| Moteur d'actions non testable, sans délai maximal ni annulation | Appels Win32 statiques dans un `switch` | `ActionEngine` + interfaces de plateforme |
