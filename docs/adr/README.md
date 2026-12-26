# Décisions d'architecture

Chaque fichier consigne une décision : son contexte, le choix fait et ses conséquences. Une décision remplacée n'est pas
effacée : elle passe au statut « Remplacée par … ».

| N° | Décision | Statut |
|---|---|---|
| [0001](0001-wpf-conserve.md) | Garder WPF plutôt que migrer vers Avalonia ou WinUI 3 | Acceptée |
| [0002](0002-document-unique.md) | Un seul document, modifié par des opérations annulables | Acceptée |
| [0003](0003-plateforme-abstraite.md) | Appels système derrière des interfaces, plateforme simulée | Acceptée |
| [0004](0004-format-json-versionne.md) | Configuration JSON versionnée, migration sans perte | Acceptée |
| [0005](0005-qualite-a-la-compilation.md) | Analyseurs, style et documentation vérifiés à la compilation | Acceptée |
| [0006](0006-journal-maison.md) | Journal maison plutôt qu'une bibliothèque de journalisation | Remplacée par 0008 |
| [0007](0007-injection-de-dependances.md) | Injection de dépendances par un conteneur seul, sans hôte générique | Acceptée |
| [0008](0008-journal-serilog.md) | Journal Serilog derrière une façade du Core | Acceptée |
| [0009](0009-trois-projets.md) | Trois projets (Core, plateforme Windows, application) aux frontières vérifiées | Acceptée |
| [0010](0010-gestionnaires-d-action.md) | Un gestionnaire par type d'action, enregistrés dans un registre | Acceptée |
| [0011](0011-cadre-d-integrations.md) | Cadre d'intégrations : un projet par connecteur, aucune nouvelle action | Acceptée |
| [0012](0012-plugins-et-api-locale.md) | Plugins locaux et API locale par canal nommé | Acceptée |
| [0013](0013-pile-pointeur-wpf.md) | Toucher du deck sans souris système | Acceptée |
| [0014](0014-creation-rapide.md) | Création rapide d'un bouton depuis le deck | Acceptée |
| [0015](0015-edition-integree-et-material-design-3.md) | Édition intégrée au deck et thème Material Design 3 | Acceptée |
| [0016](0016-edition-sans-fenetre.md) | Plus de fenêtre d'édition, dialogues dans le deck, action du toucher hors du message | Acceptée |
| [0017](0017-widgets.md) | Widgets : horloge, agenda Google, page web (WebView2 isolé) | Acceptée |
| [0018](0018-pages-web-widgets-systeme-et-renommage.md) | Pages web plein cadre, widgets Processeur et Mémoire, renommage en StreamDak | Acceptée |
| [0019](0019-widgets-de-donnees.md) | Widgets de données extensibles (`IWidget`) : disque, réseau, ping, services, météo, prochain événement, compteur | Acceptée |
| [0020](0020-badges-de-notifications.md) | Badges de notifications (Gmail, Google Chat, Discord, Teams, Slack, services configurables) | Acceptée |
| [0021](0021-mises-a-jour-github-releases.md) | Mises à jour par les releases GitHub (SHA-256, signature, sauvegarde et restauration) | Acceptée |
| [0022](0022-modes-de-badge-observateur-et-reglages-par-page.md) | Badges : modes par service, observateur de sélecteur, activité par favicon, réglages par page | Acceptée |
| [0023](0023-infobadge-et-pastille-de-la-barre-des-taches.md) | Badge d'onglet en InfoBadge, total de non lus et pastille de la barre des tâches | Acceptée |
| [0024](0024-sonar-audio-par-peripherique-et-controles-de-niveau.md) | SteelSeries Sonar, audio Windows par périphérique et contrôles de niveau tactiles (roue, curseurs) | Acceptée |
| [0025](0025-discord-rpc-pages-web-passives-et-melangeur.md) | Discord par RPC local, pages web passives, menus sans rechargement, mélangeur audio, nouveaux widgets | Acceptée |
| [0026](0026-disposition-style-stream-deck-et-palette-sobre.md) | Disposition du mode édition style Stream Deck (catalogue à droite, inspecteur en bas), palette sobre, curseur vertical, IAudioMixerProvider | Acceptée |
| [0027](0027-ecriture-de-configuration-hors-interface.md) | Écriture de config.json hors du thread d'interface (instantané, écrivain unique) | Acceptée |
| [0028](0028-liste-d-autorisation-des-plugins.md) | Liste d'autorisation des plugins par empreinte | Acceptée |
| [0029](0029-webview2-sans-pont-de-messages.md) | WebView2 : aucun pont page → application dans les cadres visibles, coût réduit autrement | Acceptée |
| [0030](0030-durcissement-import-web-http-et-plugins.md) | Durcissement : droits des pages web importées, import d'intégrations, images, redirections HTTP, empreintes des plugins | Acceptée |
| [0031](0031-accessibilite-lecteurs-d-ecran-et-contraste-eleve.md) | Accessibilité : annonces pour lecteurs d'écran, contraste élevé, erreurs persistantes | Acceptée |
| [0032](0032-activation-des-pages-web-au-toucher.md) | Activation des pages web au toucher : cadre désactivé au repos, liseré, fins d'interaction | Acceptée |
| [0033](0033-deplacement-de-boutons-par-appui-long.md) | Déplacer des boutons hors édition par appui long (soulèvement, corbeille, annulation) | Acceptée (geste activé par défaut) |
| [0034](0034-schema-de-config-propose-themes-et-gestes.md) | Schéma de `config.json` proposé : thèmes personnalisés, délai des pages web, déplacement au toucher | Acceptée |
| [0035](0035-palettes-en-couches-animations-et-poignees.md) | Palettes en couches, animations d'ouverture, changement de page au bord, poignées visibles | Acceptée |
| [0036](0036-icones-bornees-balayage-et-toucher-web-par-composition.md) | Icônes bornées et nettes, balayage des pages, toucher des pages web par composition | Acceptée (non vérifiée au doigt) |
| [0054](0054-accueil-du-premier-lancement.md) | Accueil du premier lancement : écran, thème, modèle de page, téléphone, dans le deck | Acceptée |
| [0055](0055-interface-en-aplat.md) | Interface en aplat : touches en couleur pleine, neutres chauds, dock flottant, aperçu en direct dans les paramètres | Acceptée |
| [0056](0056-un-seul-panneau-d-edition.md) | Un seul panneau d'édition à droite (Action, Apparence, Options), menu posé à côté de sa case | Acceptée |
| [0053](0053-media-en-cours-sans-projection-winrt.md) | Projection WinRT réduite à ce que WebView2 utilise, média en cours sans elle : 55 Mo de moins | Acceptée |
| [0052](0052-deck-au-repos-et-gestes-sans-fenetre.md) | Deck au repos quand personne ne le regarde, démarrage, changement de page, gestes reconnus sans fenêtre | Acceptée |
| [0051](0051-plugins-autorises-depuis-les-parametres.md) | Plugins autorisés depuis les paramètres, version vérifiée, manifeste facultatif | Acceptée |
| [0050](0050-secrets-de-la-configuration-chiffres.md) | Secrets des requêtes web chiffrés dans `config.json` (DPAPI), migration et retour arrière | Acceptée |
| [0049](0049-repetitions-et-conditions-des-etapes.md) | Répétitions et conditions des étapes : clés `Repeat`, `RepeatDelay`, `Condition`, liste fermée | Acceptée |
| [0047](0047-langues-de-l-interface.md) | Langues de l'interface : texte français comme clé, un fichier JSON par langue, clé `Language` | Acceptée |
| [0046](0046-parametres-en-lignes-de-reglage.md) | Paramètres en lignes de réglage, cartes claires, icônes que la bibliothèque ne sait pas dessiner | Acceptée |
| [0045](0045-telecommande-sur-le-reseau-local.md) | Télécommande du deck depuis un téléphone, sur le réseau local | Acceptée |
| [0044](0044-surfaces-mates.md) | Surfaces en aplat, coins nets, traits remplacés par le ton | Acceptée |
| [0043](0043-parametres-une-section-a-la-fois.md) | Paramètres : une section à la fois, intégrations repliées, ouverture directe sur une section | Acceptée |
| [0042](0042-bascule-a-deux-etats-et-apercu-de-restauration.md) | Bascule à deux états (clé `States`, `state.json`) et aperçu avant restauration | Acceptée |
| [0041](0041-pages-web-boites-programmes-identifiants.md) | Pages web : boîtes JavaScript et identifiants dans le deck, programmes externes en liste fermée, iframes filtrées | Acceptée |
| [0040](0040-selection-multiple.md) | Sélection multiple : mode « Sélectionner », Ctrl / Maj + clic, opérations groupées en une annulation | Acceptée |
| [0039](0039-parametres-dialogues-integres-et-niveau-du-journal.md) | Paramètres : navigation, dialogues dans la fenêtre, clé `LogLevel` ; choix de l'écran dans le deck | Acceptée |
| [0038](0038-retour-arriere-au-premier-demarrage.md) | Mise à jour : tâches non rejouées, retour arrière au premier démarrage raté, signature Azure préparée | Acceptée |

Modèle d'une nouvelle décision : contexte, décision, conséquences, statut et date.
